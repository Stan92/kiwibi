using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Application.Auth;

/// <summary>À qui s'adresse une invitation, pour l'afficher avant de choisir un mot de passe.</summary>
public sealed record InvitedView(string DisplayName, string Email);

public sealed record ReadInvitation(string? Token);

/// <summary>Rend null si le lien est périmé ou a déjà servi.</summary>
public sealed class ReadInvitationHandler(UserManager<AppUser> users, InvitationTickets tickets)
    : IQueryHandler<ReadInvitation, InvitedView?>
{
    public async Task<InvitedView?> HandleAsync(ReadInvitation query, CancellationToken stop) =>
        await FindAsync(users, tickets, query.Token) is { } user ? new InvitedView(user.DisplayName, user.Email!) : null;

    internal static async Task<AppUser?> FindAsync(UserManager<AppUser> users, InvitationTickets tickets, string? token)
    {
        return await tickets.FindAsync(users, token) is ({ PasswordHash: null } user, _) ? user : null;
    }
}

/// <summary>Le nouvel utilisateur choisit son mot de passe, et se retrouve connecté.</summary>
[Anonymous]
public sealed record AcceptInvitation(string? Token, string? Password, Visitor Visitor);

public sealed class AcceptInvitationHandler(UserManager<AppUser> users, InvitationTickets tickets, SessionService sessions)
    : ICommandHandler<AcceptInvitation, SignInOutcome>
{
    public static readonly Error TooLate =
        Error.Invalid(T("Ce lien est périmé ou a déjà servi. Demandez-en un nouveau à votre administrateur."));

    public async Task<Result<SignInOutcome>> HandleAsync(AcceptInvitation command, CancellationToken stop)
    {
        if (await ReadInvitationHandler.FindAsync(users, tickets, command.Token) is not { } user) return TooLate;
        // L'invitation est arrivée à cette adresse : elle est donc confirmée. Enregistrer un mot de passe change aussi
        // le tampon de sécurité : le lien ne peut plus servir.
        user.EmailConfirmed = true;
        var result = await users.AddPasswordAsync(user, command.Password ?? "");
        if (!result.Succeeded) return result.ToError();
        return new SignInOutcome(await sessions.OpenAsync(user, command.Visitor, stop), null);
    }
}
