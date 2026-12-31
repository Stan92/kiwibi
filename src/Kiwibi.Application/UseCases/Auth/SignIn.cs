using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Auth;

/// <summary>
/// Connecté (des jetons), à confirmer par un second code (un ticket de quelques minutes), ou, pour une inscription, à
/// confirmer par le lien envoyé à l'adresse donnée.
/// </summary>
public sealed record SignInOutcome(SessionTokens? Tokens, string? TwoFactorTicket, bool AddressToConfirm = false)
{
    public static readonly SignInOutcome Pending = new(null, null, true);
}

/// <summary>Qui peut s'inscrire ? Sur une installation neuve, le premier utilisateur le peut toujours.</summary>
public sealed record IsRegistrationOpen;

public sealed class IsRegistrationOpenHandler(KiwibiDbContext db, IConfiguration configuration)
    : IQueryHandler<IsRegistrationOpen, bool>
{
    public async Task<bool> HandleAsync(IsRegistrationOpen query, CancellationToken stop) =>
        configuration.GetValue<bool>("Kiwibi:OpenRegistration") || !await db.Users.AnyAsync(stop);
}

/// <summary>
/// Crée un utilisateur et son compte, dont il est le super administrateur. Si l'installation envoie des e-mails,
/// l'adresse est à confirmer dans l'heure, sinon tout est effacé ; sans e-mails, l'utilisateur est connecté aussitôt.
/// </summary>
/// <param name="Form">Le ticket donné avec le formulaire (<see cref="SignUpForms"/>).</param>
/// <param name="Trap">Un champ caché aux personnes : seul un robot le remplit.</param>
/// <param name="Invitation">
/// Le lien d'une invitation de l'équipe Kiwibi : il vaut même quand les inscriptions sont fermées, impose son adresse,
/// et la confirme. L'utilisateur est alors connecté aussitôt.
/// </param>
[Anonymous]
public sealed record Register(
    string? DisplayName, string? AccountName, string? Email, string? Password, Visitor Visitor, string? Form = null, string? Trap = null,
    string? Invitation = null);

public sealed class RegisterHandler(
    KiwibiDbContext db, UserManager<AppUser> users, IPasswordHasher<AppUser> hasher, SessionService sessions,
    IQueryHandler<IsRegistrationOpen, bool> registration, SignUpForms forms, SignUpTickets tickets, TimeProvider clock,
    AccountMails? mails = null) : ICommandHandler<Register, SignInOutcome>
{
    private static readonly Error Expired = Error.Invalid(T("Ce formulaire a expiré. Rechargez la page, puis recommencez."));

    public async Task<Result<SignInOutcome>> HandleAsync(Register command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        SignUpInvitation? invitation = null;
        if (!string.IsNullOrEmpty(command.Invitation))
        {
            invitation = await SignUpInvitationTokens.FindAsync(db, command.Invitation, now, stop);
            if (invitation is null) return SignUpInvitationTokens.TooLate;
        }
        else if (!await registration.HandleAsync(new IsRegistrationOpen(), stop))
            return new Error(ErrorKind.Forbidden, T("Les inscriptions sont fermées."));
        // Un robot croit avoir réussi : rien ne lui dit ce qui l'a trahi.
        if (!string.IsNullOrEmpty(command.Trap)) return SignInOutcome.Pending;
        if (!forms.Check(command.Form)) return Expired;
        if (Names.Clean(command.DisplayName) is not { } displayName) return Names.Bad;
        if (Names.Clean(command.AccountName) is not { } accountName) return Names.Bad;
        if (invitation is not null) return await AcceptAsync(invitation, displayName, accountName, command, now, stop);
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;

        var user = new AppUser { DisplayName = displayName, UserName = email, Email = email, CreatedAt = now, EmailConfirmed = mails is null };
        if (mails is not null && await users.FindByEmailAsync(email) is { } owner)
        {
            // Même réponse et même durée qu'une inscription : l'écran ne dit pas qui a déjà un compte. Son
            // propriétaire, lui, l'apprend.
            hasher.HashPassword(user, command.Password ?? "");
            // Une inscription pas encore confirmée reçoit de nouveau son lien ; un invité garde son invitation.
            if (owner.PasswordHash is null) return SignInOutcome.Pending;
            if (owner.EmailConfirmed) mails.SignUpWithTakenAddress(owner);
            else if (owner.CreatedAt + SignUpTickets.Lifetime - now is var left && left > TimeSpan.Zero)
                mails.ConfirmSignUp(owner, tickets.Create(owner, owner.CreatedAt + SignUpTickets.Lifetime), left);
            return SignInOutcome.Pending;
        }

        // L'utilisateur et son compte sont créés ensemble, ou pas du tout.
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var result = await users.CreateAsync(user, command.Password ?? "");
        if (!result.Succeeded) return result.ToError();

        var account = new Account { Name = accountName, CreatedAt = now };
        db.Accounts.Add(account);
        db.Memberships.Add(new Membership { AccountId = account.Id, UserId = user.Id, Role = MemberRole.SuperAdministrator, CreatedAt = now });
        if (mails is null)
        {
            var tokens = await sessions.OpenAsync(user, command.Visitor, stop);
            await transaction.CommitAsync(stop);
            return new SignInOutcome(tokens, null);
        }
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        mails.ConfirmSignUp(user, tickets.Create(user, now + SignUpTickets.Lifetime), SignUpTickets.Lifetime);
        return SignInOutcome.Pending;
    }

    /// <summary>
    /// Le lien est arrivé à cette adresse : elle est confirmée, et la personne entre aussitôt. Si l'adresse a déjà un
    /// compte, rien n'est créé : l'invitation attend, et l'écran propose de se connecter.
    /// </summary>
    private async Task<Result<SignInOutcome>> AcceptAsync(
        SignUpInvitation invitation, string displayName, string accountName, Register command, DateTimeOffset now, CancellationToken stop)
    {
        if (await users.FindByEmailAsync(invitation.Email) is not null) return SignUpInvitationTokens.Taken;
        var user = new AppUser
        {
            DisplayName = displayName, UserName = invitation.Email, Email = invitation.Email, CreatedAt = now,
            EmailConfirmed = true, Language = invitation.Language,
        };
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var result = await users.CreateAsync(user, command.Password ?? "");
        if (!result.Succeeded) return result.ToError();

        var account = new Account { Name = accountName, CreatedAt = now };
        db.Accounts.Add(account);
        db.Memberships.Add(new Membership { AccountId = account.Id, UserId = user.Id, Role = MemberRole.SuperAdministrator, CreatedAt = now });
        (invitation.AcceptedAt, invitation.AccountId) = (now, account.Id);
        await db.SaveChangesAsync(stop);
        var tokens = await sessions.OpenAsync(user, command.Visitor, stop);
        // L'administration prévient l'auteur de l'invitation, une fois tout enregistré.
        await DatabaseSignals.SendAsync(db.Database, SignUpInvitationSignals.Changed, [invitation.Id.ToString()], stop);
        await transaction.CommitAsync(stop);
        return new SignInOutcome(tokens, null);
    }
}

/// <summary>Le lien de l'e-mail d'inscription : l'adresse est confirmée, et l'utilisateur connecté.</summary>
[Anonymous]
public sealed record ConfirmSignUp(string? Token, Visitor Visitor);

public sealed class ConfirmSignUpHandler(UserManager<AppUser> users, SignUpTickets tickets, SessionService sessions, TimeProvider clock)
    : ICommandHandler<ConfirmSignUp, SignInOutcome>
{
    internal static readonly Error TooLate = Error.Invalid(T(
        "Ce lien a expiré ou a déjà servi. Une inscription non confirmée dans l'heure est effacée : inscrivez-vous de nouveau."));

    public async Task<Result<SignInOutcome>> HandleAsync(ConfirmSignUp command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Token) is not var (user, _) || user.EmailConfirmed
            || user.CreatedAt + SignUpTickets.Lifetime <= clock.GetUtcNow()) return TooLate;
        user.EmailConfirmed = true;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded) return result.ToError();
        return new SignInOutcome(await sessions.OpenAsync(user, command.Visitor, stop), null);
    }
}

[Anonymous]
public sealed record LogIn(string? Email, string? Password, Visitor Visitor);

public sealed class LogInHandler(
    UserManager<AppUser> users, IPasswordHasher<AppUser> hasher, SessionService sessions, TwoFactorTickets tickets,
    SignUpTickets signUps, TimeProvider clock, AccountMails? mails = null)
    : ICommandHandler<LogIn, SignInOutcome>
{
    internal static readonly Error Locked = TwoFactorCodes.Locked;
    private static readonly Error Wrong = Error.Invalid(T("Adresse e-mail ou mot de passe incorrect."));
    private static readonly AppUser Nobody = new() { DisplayName = "" };
    private static string? _nobodyHash;

    public async Task<Result<SignInOutcome>> HandleAsync(LogIn command, CancellationToken stop)
    {
        var password = command.Password ?? "";
        if (await users.FindByEmailAsync(command.Email?.Trim() ?? "") is not { PasswordHash: not null } user)
        {
            // Adresse inconnue, ou invitation pas encore acceptée. Même durée que pour un vrai compte : le temps
            // de réponse ne dit pas si l'adresse existe.
            hasher.VerifyHashedPassword(Nobody, _nobodyHash ??= hasher.HashPassword(Nobody, "x"), password);
            return Wrong;
        }
        if (await users.IsLockedOutAsync(user))
        {
            await sessions.RefuseAsync(user.Id, command.Visitor, SignInKind.Locked, stop);
            return Locked;
        }
        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            await sessions.RefuseAsync(user.Id, command.Visitor, SignInKind.WrongPassword, stop);
            return Wrong;
        }
        if (!user.EmailConfirmed && mails is not null) return Unconfirmed(user);
        // Avec la double authentification, le compteur d'essais n'est remis à zéro qu'après le second code.
        if (user.TwoFactorEnabled) return new SignInOutcome(null, tickets.Create(user));
        await users.ResetAccessFailedCountAsync(user);
        return new SignInOutcome(await sessions.OpenAsync(user, command.Visitor, stop), null);
    }

    /// <summary>
    /// Une inscription pas encore confirmée : le mot de passe est bon, le lien est renvoyé. Il ne vaut que jusqu'à la
    /// fin de l'heure qui suit l'inscription.
    /// </summary>
    private Error Unconfirmed(AppUser user)
    {
        var until = user.CreatedAt + SignUpTickets.Lifetime;
        var left = until - clock.GetUtcNow();
        if (left <= TimeSpan.Zero) return ConfirmSignUpHandler.TooLate;
        mails!.ConfirmSignUp(user, signUps.Create(user, until), left);
        return new Error(ErrorKind.Forbidden,
            T("Votre adresse e-mail n'est pas encore confirmée. Nous venons de vous renvoyer le lien : ouvrez-le pour terminer votre inscription."));
    }
}

/// <summary>Le second code : celui de l'application du téléphone, ou un code de secours.</summary>
[Anonymous]
public sealed record ConfirmTwoFactor(string? Ticket, string? Code, Visitor Visitor);

public sealed class ConfirmTwoFactorHandler(UserManager<AppUser> users, SessionService sessions, TwoFactorTickets tickets)
    : ICommandHandler<ConfirmTwoFactor, SignInOutcome>
{
    private static readonly Error TooLate = new(ErrorKind.Unauthorized, T("Ce délai est dépassé. Reconnectez-vous."));

    public async Task<Result<SignInOutcome>> HandleAsync(ConfirmTwoFactor command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Ticket) is not var (user, _)) return TooLate;
        if (await TwoFactorCodes.CheckAsync(users, user, command.Code) is { } refused)
        {
            await sessions.RefuseAsync(
                user.Id, command.Visitor, refused == LogInHandler.Locked ? SignInKind.Locked : SignInKind.WrongCode, stop);
            return refused;
        }
        await users.ResetAccessFailedCountAsync(user);
        return new SignInOutcome(await sessions.OpenAsync(user, command.Visitor, stop), null);
    }
}

/// <summary>Redemander son mot de passe à quelqu'un de déjà connecté, avant un changement important.</summary>
public static class Passwords
{
    private static readonly Error Wrong = Error.Invalid(T("Le mot de passe actuel n'est pas le bon."));

    /// <summary>Null s'il est bon. Les essais comptent avec ceux de la connexion.</summary>
    public static async Task<Error?> CheckAsync<TUser>(UserManager<TUser> users, TUser user, string? password) where TUser : class
    {
        if (await users.IsLockedOutAsync(user)) return TwoFactorCodes.Locked;
        if (await users.CheckPasswordAsync(user, password ?? "")) return null;
        await users.AccessFailedAsync(user);
        return Wrong;
    }
}

public static class TwoFactorCodes
{
    public static readonly Error Wrong = Error.Invalid(T("Ce code n'est pas le bon."));
    public static readonly Error Locked = new(ErrorKind.TooManyAttempts, T("Trop d'essais. Réessayez dans quelques minutes."));

    /// <summary>Null si le code est bon. Les essais comptent avec ceux de la connexion.</summary>
    public static async Task<Error?> CheckAsync<TUser>(UserManager<TUser> users, TUser user, string? code) where TUser : class
    {
        if (await users.IsLockedOutAsync(user)) return Locked;
        if (await IsValidAsync(users, user, code)) return null;
        await users.AccessFailedAsync(user);
        return Wrong;
    }

    /// <summary>Un code de secours ne sert qu'une fois.</summary>
    private static async Task<bool> IsValidAsync<TUser>(UserManager<TUser> users, TUser user, string? code) where TUser : class
    {
        code = code?.Replace(" ", "") ?? "";
        if (code.Length == 0) return false;
        return await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code)
               || (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded;
    }
}

public static class IdentityResults
{
    /// <summary>Ce qui ne va pas, en une phrase. Une même remarque n'est dite qu'une fois.</summary>
    public static Error ToError(this IdentityResult result) =>
        Error.Invalid(Ready(string.Join(" ", result.Errors.Select(e => e.Description).Distinct())));
}
