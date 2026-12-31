using Kiwibi.Application.History;
using Kiwibi.Core.History;
using System.Security.Cryptography;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Kiwibi.Application.Apps;

public sealed record LinkedApp(Guid Id, string Name, DateTimeOffset LinkedAt, DateTimeOffset LastUsedAt);

/// <param name="Address">À recopier dans l'application. Null : ce serveur n'a pas d'adresse publique, rien ne peut être relié.</param>
/// <param name="Allowed">Le super administrateur l'a ouvert pour ce compte.</param>
public sealed record AppsView(string? Address, bool Allowed, List<LinkedApp> Apps);

public sealed record GetApps;

/// <summary>Chacun ne voit que les applications qu'il a lui-même reliées.</summary>
public sealed class GetAppsHandler(KiwibiDbContext db, CurrentAccount current, AppSettings settings, TimeProvider clock) : IQueryHandler<GetApps, AppsView>
{
    public async Task<AppsView> HandleAsync(GetApps query, CancellationToken stop)
    {
        if (settings.Site is null) return new AppsView(null, false, []);
        var now = clock.GetUtcNow();
        var mine = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == current.UserId && s.App != null && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastUsedAt).ToListAsync(stop);
        return new AppsView(
            settings.Address, await db.Accounts.Where(a => a.Id == current.Id).Select(a => a.AppsAllowed).SingleAsync(stop),
            [.. mine.Select(s => new LinkedApp(s.Id, settings.NameOf(s.App!), s.CreatedAt, s.LastUsedAt))]);
    }
}

/// <summary>Ouvre ou ferme les applications extérieures à tout le compte. Fermer coupe aussitôt celles qui sont reliées.</summary>
[AllowedFor(MemberRole.SuperAdministrator)]
[NotInSandbox]
public sealed record AllowApps(bool Allowed);

public sealed class AllowAppsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock, SettingTrail trail) : ICommandHandler<AllowApps, Done>
{
    public async Task<Result<Done>> HandleAsync(AllowApps command, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == current.Id, stop);
        await db.Accounts.Where(a => a.Id == current.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.AppsAllowed, command.Allowed), stop);
        await trail.NoteAsync(db, account, ChangeAction.Updated, stop,
            new Dictionary<string, object?> { [nameof(Account.AppsAllowed)] = command.Allowed });
        if (!command.Allowed)
        {
            // Rouvrir plus tard ne doit pas faire revenir d'anciennes liaisons oubliées.
            var now = clock.GetUtcNow();
            await db.Sessions.Where(s => s.App != null && s.RevokedAt == null
                    && db.Memberships.Any(m => m.AccountId == current.Id && m.UserId == s.UserId))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
            // Ni un accord donné juste avant, pas encore échangé.
            await db.AppCodes.Where(c => db.Memberships.Any(m => m.AccountId == current.Id && m.UserId == c.UserId)).ExecuteDeleteAsync(stop);
        }
        await transaction.CommitAsync(stop);
        return new Done();
    }
}

/// <summary>Ce qu'une application demande en envoyant la personne sur Kiwibi, tel que l'adresse de la page le porte.</summary>
public sealed record AppRequest(
    string? ClientId, string? RedirectUri, string? ResponseType, string? CodeChallenge, string? CodeChallengeMethod, string? Resource, string? State)
{
    public static readonly Error Unknown = Error.Invalid(T(
        "Cette demande ne vient pas d'une application que Kiwibi connaît, ou elle est incomplète. Recommencez depuis votre application."));

    internal KnownApp? Check(AppSettings settings) =>
        settings.Site is not null && ResponseType == "code" && CodeChallengeMethod == "S256" && AppLinks.IsChallenge(CodeChallenge)
        && State is null or { Length: <= 2000 } && (Resource is null || Resource.TrimEnd('/') == settings.Address)
            ? settings.Find(ClientId, RedirectUri) : null;
}

/// <param name="Host">Le site vers lequel la personne sera renvoyée.</param>
public sealed record AppRequestView(string Name, string Host, bool Allowed);

public sealed record ReadAppRequest(AppRequest Request);

/// <summary>Null si la demande n'est pas acceptable : il ne faut alors renvoyer la personne nulle part.</summary>
public sealed class ReadAppRequestHandler(KiwibiDbContext db, CurrentAccount current, AppSettings settings) : IQueryHandler<ReadAppRequest, AppRequestView?>
{
    public async Task<AppRequestView?> HandleAsync(ReadAppRequest query, CancellationToken stop) =>
        query.Request.Check(settings) is { } app
            ? new AppRequestView(app.Name, new Uri(query.Request.RedirectUri!).Host,
                await db.Accounts.Where(a => a.Id == current.Id).Select(a => a.AppsAllowed).SingleAsync(stop))
            : null;
}

/// <summary>La réponse de la personne. L'application reçoit un code, qui ne sert qu'une fois et pendant une minute.</summary>
[AllowedFor(MemberRole.User)]
public sealed record AnswerApp(AppRequest Request, bool Accepted);

/// <summary>L'adresse de l'application, où renvoyer la personne.</summary>
public sealed record AppReturn(string Url);

public sealed class AnswerAppHandler(KiwibiDbContext db, CurrentAccount current, AppSettings settings, TimeProvider clock) : ICommandHandler<AnswerApp, AppReturn>
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    public async Task<Result<AppReturn>> HandleAsync(AnswerApp command, CancellationToken stop)
    {
        var request = command.Request;
        if (request.Check(settings) is not { } app) return AppRequest.Unknown;
        if (!command.Accepted) return Back(request, "error", "access_denied");
        if (!await db.Accounts.AnyAsync(a => a.Id == current.Id && a.AppsAllowed, stop)) return Error.Forbidden;

        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        db.AppCodes.Add(new AppCode
        {
            Hash = SessionService.Hash(code), UserId = current.UserId, App = app.Code,
            RedirectUri = request.RedirectUri!, Challenge = request.CodeChallenge!, ExpiresAt = clock.GetUtcNow() + Lifetime,
        });
        await db.SaveChangesAsync(stop);
        return Back(request, "code", code);
    }

    /// <summary>« iss » dit à l'application qui lui répond : un autre serveur ne peut pas se faire passer pour Kiwibi.</summary>
    private AppReturn Back(AppRequest request, string name, string value) => new(
        $"{request.RedirectUri}?{name}={value}&iss={Uri.EscapeDataString(settings.Issuer)}"
        + (request.State is { } state ? $"&state={Uri.EscapeDataString(state)}" : ""));
}

/// <summary>L'application échange son code contre ses jetons. Null : code inconnu, déjà servi, trop vieux ou pas à elle.</summary>
[Anonymous]
public sealed record LinkApp(string? ClientId, string? Code, string? RedirectUri, string? Verifier);

public sealed class LinkAppHandler(
    KiwibiDbContext db, AppSettings settings, SessionService sessions, TimeProvider clock, AccountMails? mails = null)
    : ICommandHandler<LinkApp, SessionTokens?>
{
    private static readonly Result<SessionTokens?> Refused = new(null, null);

    public async Task<Result<SessionTokens?>> HandleAsync(LinkApp command, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(command.Code)) return Refused;
        var hash = SessionService.Hash(command.Code);
        var code = await db.AppCodes.AsNoTracking().SingleOrDefaultAsync(c => c.Hash == hash, stop);
        // Effacé même si la suite échoue : un code n'a droit qu'à un essai, et un seul de deux échanges simultanés passe.
        if (code is null || await db.AppCodes.Where(c => c.Hash == hash).ExecuteDeleteAsync(stop) == 0) return Refused;
        if (code.ExpiresAt <= clock.GetUtcNow() || code.RedirectUri != command.RedirectUri
            || settings.Find(command.ClientId, command.RedirectUri)?.Code != code.App || !AppLinks.Answers(code.Challenge, command.Verifier)) return Refused;

        var user = await db.Users.SingleAsync(u => u.Id == code.UserId, stop);
        var tokens = await sessions.OpenForAppAsync(user.Id, code.App, stop);
        if (mails is not null)
            mails.NewApp(user, settings.NameOf(code.App), await LocalTimes.ForUserAsync(db, user.Id, clock.GetUtcNow(), stop));
        return new Result<SessionTokens?>(tokens, null);
    }
}
