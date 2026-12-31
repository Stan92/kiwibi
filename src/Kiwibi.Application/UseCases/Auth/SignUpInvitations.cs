using System.Security.Cryptography;
using System.Text;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Auth;

/// <summary>Les signaux des invitations à créer un compte, entre l'administration et Kiwibi.</summary>
public static class SignUpInvitationSignals
{
    /// <summary>L'administration prévient Kiwibi qu'une invitation attend son envoi (identifiant de l'invitation).</summary>
    public const string Asked = "kiwibi_sign_up_invitations";
    /// <summary>Kiwibi prévient l'administration qu'une invitation est partie, n'a pas pu partir, ou a servi (identifiant).</summary>
    public const string Changed = "kiwibi_sign_up_changed";
}

/// <summary>Le lien d'une invitation : seule son empreinte est gardée, le lien lui-même ne part que dans l'e-mail.</summary>
public static class SignUpInvitationTokens
{
    public static string New() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>L'invitation d'un lien encore valable : ni annulée, ni utilisée, ni expirée.</summary>
    public static async Task<SignUpInvitation?> FindAsync(KiwibiDbContext db, string? token, DateTimeOffset now, CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return null;
        var hash = Hash(token.Trim());
        return await db.SignUpInvitations.SingleOrDefaultAsync(
            i => i.TokenHash == hash && i.CancelledAt == null && i.AcceptedAt == null && i.ExpiresAt > now, stop);
    }

    public static readonly Error TooLate =
        Error.Invalid(T("Ce lien d'invitation a expiré, a déjà servi ou a été annulé. Demandez-en un nouveau à la personne qui vous a invité."));

    public static readonly Error Taken = new(ErrorKind.Conflict, T("Cette adresse a déjà un compte Kiwibi : connectez-vous."));
}

/// <summary>Ce que la page d'inscription montre d'une invitation. <c>Taken</c> : l'adresse a déjà un compte.</summary>
public sealed record SignUpInvitationView(string Email, string? AccountName, string Language, bool Taken);

[Anonymous]
public sealed record ReadSignUpInvitation(string? Token);

public sealed class ReadSignUpInvitationHandler(KiwibiDbContext db, UserManager<AppUser> users, TimeProvider clock)
    : IQueryHandler<ReadSignUpInvitation, SignUpInvitationView?>
{
    public async Task<SignUpInvitationView?> HandleAsync(ReadSignUpInvitation query, CancellationToken stop) =>
        await SignUpInvitationTokens.FindAsync(db, query.Token, clock.GetUtcNow(), stop) is { } invitation
            ? new SignUpInvitationView(invitation.Email, invitation.AccountName, invitation.Language,
                await users.FindByEmailAsync(invitation.Email) is not null)
            : null;
}

/// <summary>
/// Envoie les invitations déposées par l'administration, et les renvois qu'elle demande. Un renvoi crée un nouveau lien
/// pour 7 jours : l'ancien ne vaut plus. Appelé sur son signal, et au démarrage pour ce qui attendait.
/// </summary>
public sealed class SignUpInvitationDesk(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SignUpInvitationDesk> logger)
{
    private readonly SemaphoreSlim _running = new(1, 1);

    public async Task RunAsync(CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try { await SendPendingAsync(stop); }
        finally { _running.Release(); }
    }

    private async Task SendPendingAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<KiwibiDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var mails = services.GetService<AccountMails>();
        var pending = await db.SignUpInvitations
            .Where(i => i.CancelledAt == null && i.AcceptedAt == null && (i.TriedAt == null || i.ResendAt > i.TriedAt))
            .OrderBy(i => i.At).ToListAsync(stop);
        foreach (var invitation in pending)
        {
            var now = clock.GetUtcNow();
            (invitation.TriedAt, invitation.Error) = (now, null);
            if (mails is null) invitation.Error = "Cette installation de Kiwibi n'envoie pas d'e-mails.";
            else if (await users.FindByEmailAsync(invitation.Email) is not null) invitation.Error = "Cette adresse a déjà un compte Kiwibi.";
            else
            {
                var token = SignUpInvitationTokens.New();
                (invitation.TokenHash, invitation.SentAt, invitation.ExpiresAt) = (SignUpInvitationTokens.Hash(token), now, now + SignUpInvitation.Lifetime);
                // Enregistré avant l'envoi : un lien parti vaut toujours quelque chose.
                await db.SaveChangesAsync(stop);
                if (!await mails.InviteToSignUpAsync(invitation, token, stop))
                    invitation.Error = "L'e-mail n'est pas parti. Renvoyez l'invitation dans un moment.";
            }
            await db.SaveChangesAsync(stop);
            // L'administration montre aussitôt le résultat.
            await DatabaseSignals.SendAsync(db.Database, SignUpInvitationSignals.Changed, [invitation.Id.ToString()], stop);
            logger.LogInformation("Invitation à créer un compte : {Outcome}", invitation.Error is null ? "envoyée" : "pas envoyée");
        }
    }
}

public sealed class SignUpInvitationListener(DatabaseConnection connection, SignUpInvitationDesk desk, ILogger<SignUpInvitationListener> logger)
    : DatabaseListener(connection, SignUpInvitationSignals.Asked, logger)
{
    protected override Task OnSignalAsync(string payload, CancellationToken stop) => desk.RunAsync(stop);

    protected override Task CatchUpAsync(CancellationToken stop) => desk.RunAsync(stop);
}
