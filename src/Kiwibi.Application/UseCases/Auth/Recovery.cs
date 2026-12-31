using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Auth;

/// <summary>Demande un lien par e-mail. La réponse est la même que l'adresse soit connue ou non.</summary>
[Anonymous]
public sealed record ForgetPassword(string? Email);

public sealed class ForgetPasswordHandler(UserManager<AppUser> users, PasswordTickets tickets, AccountMails? mails = null)
    : ICommandHandler<ForgetPassword, Done>
{
    internal static readonly Error NoMail = new(ErrorKind.Conflict, T("Cette installation n'envoie pas d'e-mails. Adressez-vous à votre administrateur."));

    public async Task<Result<Done>> HandleAsync(ForgetPassword command, CancellationToken stop)
    {
        if (mails is null) return NoMail;
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;
        // Un invité n'a pas encore de mot de passe : il garde son lien d'invitation.
        if (await users.FindByEmailAsync(email) is { PasswordHash: not null } user)
            mails.ResetPassword(user, tickets.Create(user));
        return new Done();
    }
}

/// <summary>
/// Choisit un nouveau mot de passe. Tous les navigateurs sont déconnectés, et il faut ensuite se connecter : le
/// second code reste donc demandé.
/// </summary>
[Anonymous]
public sealed record ResetPassword(string? Token, string? Password);

public sealed class ResetPasswordHandler(
    KiwibiDbContext db, UserManager<AppUser> users, PasswordTickets tickets, TimeProvider clock) : ICommandHandler<ResetPassword, Done>
{
    internal static readonly Error TooLate = Error.Invalid(T("Ce lien est périmé ou a déjà servi. Demandez-en un nouveau."));

    public async Task<Result<Done>> HandleAsync(ResetPassword command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Token) is not var (user, _)) return TooLate;
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        await users.RemovePasswordAsync(user);
        var result = await users.AddPasswordAsync(user, command.Password ?? "");
        if (!result.Succeeded) return result.ToError();   // sans enregistrement : l'ancien mot de passe reste
        // Trop d'essais avec l'ancien mot de passe ne doivent pas bloquer le nouveau.
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        var now = clock.GetUtcNow();
        await db.Sessions.Where(s => s.UserId == user.Id && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
        await transaction.CommitAsync(stop);
        return new Done();
    }
}

/// <summary>Demande à changer d'adresse. Rien ne change avant que la nouvelle soit confirmée.</summary>
[AllowedFor(MemberRole.User)]
[NotInSandbox]
public sealed record ChangeAddress(string? Email, string? Password);

public sealed class ChangeAddressHandler(
    UserManager<AppUser> users, CurrentAccount current, AddressTickets tickets, AccountMails? mails = null)
    : ICommandHandler<ChangeAddress, Done>
{
    public async Task<Result<Done>> HandleAsync(ChangeAddress command, CancellationToken stop)
    {
        if (mails is null) return ForgetPasswordHandler.NoMail;
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        if (await users.FindByEmailAsync(email) is { } owner)
            return owner.Id == user.Id ? Error.Invalid(T("C'est déjà votre adresse.")) : Emails.Taken;
        if (!await mails.ConfirmAddressAsync(user, email, tickets.Create(user, email), stop))
            throw new ServiceUnavailableException(T("L'e-mail n'a pas pu être envoyé."));
        return new Done();
    }
}

/// <summary>Sans connexion : le lien peut être ouvert sur un autre appareil.</summary>
[Anonymous]
public sealed record ConfirmAddress(string? Token);

public sealed class ConfirmAddressHandler(
    KiwibiDbContext db, UserManager<AppUser> users, AddressTickets tickets, AccountMails? mails = null)
    : ICommandHandler<ConfirmAddress, Done>
{
    public async Task<Result<Done>> HandleAsync(ConfirmAddress command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Token) is not var (user, email)) return ResetPasswordHandler.TooLate;
        // Prise par quelqu'un d'autre depuis la demande.
        if (await users.FindByEmailAsync(email) is not null) return Emails.Taken;
        var old = user.Email!;
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        user.Email = email;
        user.EmailConfirmed = true;
        var result = await users.SetUserNameAsync(user, email);   // enregistre tout, et le lien ne peut plus servir
        if (!result.Succeeded) return result.ToError();
        await transaction.CommitAsync(stop);
        mails?.AddressChanged(user, old);
        return new Done();
    }
}
