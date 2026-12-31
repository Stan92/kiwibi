using Kiwibi.Application.Trash;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Kiwibi.Application.Infrastructure.Security;

public sealed record SessionTokens(
    string AccessToken, DateTimeOffset AccessExpiresAt, string RefreshToken, DateTimeOffset RefreshExpiresAt);

/// <summary>
/// Les deux jetons d'une session. Le jeton d'accès (JWT) est court et n'est pas enregistré. Celui de
/// renouvellement ne sert qu'une fois : s'il resurgit, il a sans doute été volé, et la session est coupée.
/// </summary>
public sealed class SessionService(
    KiwibiDbContext db, JwtSettings settings, AppSettings apps, TimeProvider clock, ILogger<SessionService> logger, IIpLocator? places = null,
    AccountMails? mails = null)
{
    public const string SessionClaim = "sid";

    /// <summary>Deux onglets peuvent renouveler au même instant avec le même jeton : ce n'est pas un vol.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    /// <summary>
    /// La session, et sa ligne au journal des connexions. Si elle ne ressemble à aucune connexion précédente, son
    /// propriétaire en est prévenu par e-mail.
    /// </summary>
    /// <param name="passkey">Ouverte avec une clé d'accès plutôt qu'avec le mot de passe : c'est noté au journal.</param>
    public async Task<SessionTokens> OpenAsync(AppUser user, Visitor visitor, CancellationToken stop, bool passkey = false)
    {
        var now = clock.GetUtcNow();
        var session = new Session
        {
            UserId = user.Id, Browser = visitor.Browser,
            CreatedAt = now, LastUsedAt = now, ExpiresAt = now + settings.SessionLifetime,
        };
        db.Sessions.Add(session);
        user.FirstSignInAt ??= now;
        user.LastSignInAt = now;
        var signIn = Note(user.Id, visitor, SignInKind.Success, now);
        signIn.Passkey = passkey;
        if (mails is not null) await WarnIfNewAsync(mails, user, signIn, stop);
        return await IssueAsync(session, now, stop);
    }

    /// <summary>La session d'une application extérieure. Ses jetons ne servent qu'à lire, et jamais à ouvrir un écran.</summary>
    public Task<SessionTokens> OpenForAppAsync(Guid userId, string app, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var session = new Session { UserId = userId, App = app, CreatedAt = now, LastUsedAt = now, ExpiresAt = now + settings.SessionLifetime };
        db.Sessions.Add(session);
        return IssueAsync(session, now, stop);
    }

    private async Task WarnIfNewAsync(AccountMails mails, AppUser user, SignIn signIn, CancellationToken stop)
    {
        var earlier = await db.SignIns.Where(s => s.UserId == user.Id && s.Kind == SignInKind.Success)
            .Select(s => new Origin(s.Browser, s.Place)).Distinct().ToListAsync(stop);
        if (!Origins.IsNew(new Origin(signIn.Browser, signIn.Place), earlier)) return;
        mails.NewSignIn(
            user, await LocalTimes.ForUserAsync(db, user.Id, signIn.At, stop),
            Origins.BrowserName(signIn.Browser), signIn.Address, signIn.Place);
    }

    /// <summary>
    /// La session d'un écran mural ou d'un accès de passage, au nom de son propre utilisateur. Elle ne compte pas dans le journal des connexions :
    /// ce n'est pas une personne.
    /// </summary>
    public Task<SessionTokens> OpenForWallAsync(Guid wallUserId, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var session = new Session { UserId = wallUserId, CreatedAt = now, LastUsedAt = now, ExpiresAt = now + settings.SessionLifetime };
        db.Sessions.Add(session);
        return IssueAsync(session, now, stop);
    }

    /// <summary>
    /// La session d'un collaborateur en assistance : elle s'arrête au plus tard avec l'accès, et ne compte pas dans le
    /// journal des connexions du client.
    /// </summary>
    public Task<SessionTokens> OpenForAssistanceAsync(Guid userId, SupportGrant grant, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var session = new Session
        {
            UserId = userId, GrantId = grant.Id, CreatedAt = now, LastUsedAt = now,
            ExpiresAt = Min(now + settings.SessionLifetime, grant.EndsAt),
        };
        db.Sessions.Add(session);
        return IssueAsync(session, now, stop);
    }

    /// <summary>
    /// La session du visiteur d'un espace du bac à sable, venu par le bouton « Ouvrir Kiwibi » : elle finit au plus
    /// tard avec l'espace, et ne compte pas dans le journal des connexions (il n'a pas de mot de passe).
    /// </summary>
    public Task<SessionTokens> OpenForSandboxAsync(Guid userId, DateTimeOffset spaceEnd, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var session = new Session
        {
            UserId = userId, CreatedAt = now, LastUsedAt = now, ExpiresAt = Min(now + settings.SessionLifetime, spaceEnd),
        };
        db.Sessions.Add(session);
        return IssueAsync(session, now, stop);
    }

    /// <summary>Un essai refusé reste au journal : c'est ce que cherche celui qui s'inquiète d'une intrusion.</summary>
    public async Task RefuseAsync(Guid userId, Visitor visitor, SignInKind kind, CancellationToken stop)
    {
        Note(userId, visitor, kind, clock.GetUtcNow());
        await db.SaveChangesAsync(stop);
    }

    private SignIn Note(Guid userId, Visitor visitor, SignInKind kind, DateTimeOffset now)
    {
        var signIn = new SignIn
        {
            At = now, UserId = userId, Kind = kind, Address = visitor.Address, Place = places?.Locate(visitor.Address), Browser = visitor.Browser,
        };
        db.SignIns.Add(signIn);
        return signIn;
    }

    /// <summary>Null s'il faut se reconnecter.</summary>
    /// <param name="app">L'application qui le demande. Null : un navigateur. Le jeton de l'un ne vaut rien pour l'autre.</param>
    public async Task<SessionTokens?> RenewAsync(string? refreshToken, string? app, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(refreshToken)) return null;
        var (hash, now) = (Hash(refreshToken), clock.GetUtcNow());
        var token = await db.RefreshTokens.Include(t => t.Session).SingleOrDefaultAsync(t => t.Hash == hash, stop);
        if (token?.Session is not { RevokedAt: null } session || session.App != app || session.ExpiresAt <= now) return null;

        if (token.UsedAt is { } used && now - used > Grace)
        {
            logger.LogWarning("Jeton de renouvellement réutilisé : session {Session} révoquée", session.Id);
            session.RevokedAt = now;
            await db.SaveChangesAsync(stop);
            return null;
        }
        token.UsedAt ??= now;
        var until = now + settings.SessionLifetime;
        if (session.GrantId is { } grantId)
        {
            // Une session d'assistance ne survit pas à son accès.
            var grant = await db.SupportGrants.IgnoreQueryFilters().SingleAsync(g => g.Id == grantId, stop);
            if (!grant.IsOpenAt(now)) return null;
            until = Min(until, grant.EndsAt);
        }
        (session.LastUsedAt, session.ExpiresAt) = (now, until);
        return await IssueAsync(session, now, stop);
    }

    /// <summary>Se déconnecter : coupe la session à laquelle appartient ce jeton.</summary>
    public async Task CloseAsync(string? refreshToken, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var (hash, now) = (Hash(refreshToken), clock.GetUtcNow());
        await db.Sessions
            .Where(s => s.RevokedAt == null && db.RefreshTokens.Any(t => t.Hash == hash && t.SessionId == s.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
    }

    private async Task<SessionTokens> IssueAsync(Session session, DateTimeOffset now, CancellationToken stop)
    {
        var refresh = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        db.RefreshTokens.Add(new RefreshToken { Hash = Hash(refresh), SessionId = session.Id, CreatedAt = now });
        await db.SaveChangesAsync(stop);

        var expires = now + settings.AccessLifetime;
        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = JwtSettings.Issuer, Audience = session.App is null ? JwtSettings.Issuer : apps.Address,
            IssuedAt = now.UtcDateTime, NotBefore = now.UtcDateTime, Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, session.UserId.ToString()),
                new Claim(SessionClaim, session.Id.ToString()),
            ]),
            SigningCredentials = new SigningCredentials(settings.Key, SecurityAlgorithms.HmacSha256),
        });
        return new SessionTokens(access, expires, refresh, session.ExpiresAt);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>
/// Efface chaque heure les sessions et les jetons qui ne servent plus depuis une semaine, et les photos plus vieilles
/// que la durée choisie dans les réglages. Les événements partent par mois entiers, avec pg_partman.
/// </summary>
public sealed class Cleaner(
    IServiceScopeFactory scopes, TimeProvider clock, IConfiguration configuration, ILogger<Cleaner> logger)
    : PeriodicService(TimeSpan.FromHours(1), "Nettoyage remis à plus tard", logger)
{
    protected override Task RunOnceAsync(CancellationToken stop) => CleanAsync(stop);

    public async Task CleanAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var old = clock.GetUtcNow().AddDays(-7);
        await db.Sessions.Where(s => s.ExpiresAt < old || s.RevokedAt < old).ExecuteDeleteAsync(stop);
        await db.RefreshTokens.Where(t => t.UsedAt < old).ExecuteDeleteAsync(stop);
        await db.AppCodes.Where(c => c.ExpiresAt < old).ExecuteDeleteAsync(stop);
        // Un ticket d'assistance ne vit que deux minutes : passé, il ne sert à rien de le garder.
        await db.SupportTickets.Where(t => t.ExpiresAt < old).ExecuteDeleteAsync(stop);
        // Une photo ne survit pas à son événement : elle part au plus tard quand pg_partman efface son mois.
        if (PhotoLimit(clock.GetUtcNow(), configuration.GetValue<int?>("Kiwibi:PhotoRetentionDays"),
                configuration.GetValue<int?>("Kiwibi:EventRetentionMonths")) is { } photoLimit)
            await db.Photos.IgnoreQueryFilters().Where(p => p.At < photoLimit).ExecuteDeleteAsync(stop);
        // Un fichier de Kiwa se télécharge pendant un jour ; la ligne reste, pour que la réponse dise qu'il a existé.
        var expired = clock.GetUtcNow() - Kiwibi.Application.Ai.AiFileSafe.Lifetime;
        await db.AiOutputs.IgnoreQueryFilters().Where(o => o.File != null && o.CreatedAt < expired)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.File, (byte[]?)null), stop);
        // Ceux de l'administration aussi : sa table est ici, et elle n'a pas le droit de les changer.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "OperatorAiOutputs" SET "File" = NULL WHERE "File" IS NOT NULL AND "CreatedAt" < {expired}""", stop);
        // Leurs messages partent par mois entiers, avec pg_partman ; ceci retire les conversations devenues vides.
        if (configuration.GetValue<int?>("Kiwibi:Ai:ConversationRetentionMonths") is > 0 and var kept)
        {
            var limit = clock.GetUtcNow().AddMonths(-kept);
            await db.AiConversations.IgnoreQueryFilters().Where(c => c.LastAt < limit).ExecuteDeleteAsync(stop);
        }
        // Une demande d'aide fermée est gardée un an, pour retrouver un problème qui revient.
        var help = clock.GetUtcNow().AddMonths(-(configuration.GetValue<int?>("Kiwibi:HelpRetentionMonths") ?? 12));
        await db.HelpThreads.IgnoreQueryFilters().Where(t => t.ClosedAt < help).ExecuteDeleteAsync(stop);
        // Un accès de passage terminé garde un temps son utilisateur : le journal des commandes dit encore qui les a données.
        var passes = clock.GetUtcNow().AddMonths(-Kiwibi.Core.Passes.PassRules.KeptMonths);
        await db.Users.Where(u => db.Passes.IgnoreQueryFilters().Any(p => p.UserId == u.Id && (p.EndedAt ?? p.EndsAt) < passes)).ExecuteDeleteAsync(stop);
        var trash = scope.ServiceProvider.GetRequiredService<TrashBin>();
        await trash.EraseExpiredAsync(stop);
        await trash.WarnAsync(stop);
    }

    /// <summary>La date avant laquelle une photo est effacée : la plus récente des deux durées réglées, ou aucune.</summary>
    public static DateTimeOffset? PhotoLimit(DateTimeOffset now, int? photoDays, int? eventMonths)
    {
        DateTimeOffset? photos = photoDays is > 0 ? now.AddDays(-photoDays.Value) : null;
        DateTimeOffset? events = eventMonths is > 0 ? now.AddMonths(-eventMonths.Value) : null;
        return photos > events || events is null ? photos : events;
    }
}
