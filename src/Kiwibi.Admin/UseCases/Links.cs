using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>
/// Le lien qui donne accès à l'administration, créé par une commande sur le serveur ou au démarrage
/// (<see cref="FirstOperator"/>). L'exploitant est créé s'il n'existe pas, sinon il doit choisir un nouveau mot de passe
/// et régler de nouveau sa double authentification. S'il n'y a aucun super administrateur, il le devient.
/// </summary>
public sealed record CreateLink(string? Email, string? DisplayName);

public sealed class CreateLinkHandler(
    UserManager<Operator> users, AdminDbContext db, OperatorLinkTickets tickets, OperatorSessions sessions, Journal journal,
    TimeProvider clock) : ICommandHandler<CreateLink, string>
{
    public async Task<Result<string>> HandleAsync(CreateLink command, CancellationToken stop)
    {
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;
        var person = await users.FindByEmailAsync(email);
        // Sans aucun super administrateur, personne ne pourrait plus gérer les exploitants : la personne le devient.
        var first = !await db.Users.AnyAsync(o => o.Role == OperatorRole.SuperAdministrator, stop);
        if (person is null)
        {
            if (Names.Clean(command.DisplayName ?? email.Split('@')[0]) is not { } name) return Names.Bad;
            person = new Operator
            {
                DisplayName = name, UserName = email, Email = email, CreatedAt = clock.GetUtcNow(),
                Role = first ? OperatorRole.SuperAdministrator : OperatorRole.Administrator,
            };
            var created = await users.CreateAsync(person);
            if (!created.Succeeded) return created.ToError();
        }
        else
        {
            // Un accès perdu : plus de double authentification ni de session, elle sera réglée de nouveau.
            person.TwoFactorChosen = false;
            if (first) person.Role = OperatorRole.SuperAdministrator;
            await users.SetTwoFactorEnabledAsync(person, false);
            await sessions.CloseAllAsync(person.Id, stop);
        }
        await users.UpdateSecurityStampAsync(person);   // les liens donnés avant ne valent plus rien
        journal.Note(null, Journal.Server, ActionKinds.LinkCreated, target: email);
        await db.SaveChangesAsync(stop);
        return tickets.Create(person);
    }
}

/// <summary>À qui est ce lien. Null s'il est faux, périmé ou a déjà servi.</summary>
public sealed record ReadLink(string? Ticket);

public sealed record LinkView(string Email, string DisplayName);

public sealed class ReadLinkHandler(UserManager<Operator> users, OperatorLinkTickets tickets) : IQueryHandler<ReadLink, LinkView?>
{
    public async Task<LinkView?> HandleAsync(ReadLink query, CancellationToken stop) =>
        await tickets.FindAsync(users, query.Ticket) is var (person, _) ? new LinkView(person.Email!, person.DisplayName) : null;
}

/// <summary>Choisir son mot de passe depuis le lien. La suite est celle d'une connexion.</summary>
public sealed record AcceptLink(string? Ticket, string? Password, Visitor Visitor);

public sealed class AcceptLinkHandler(
    UserManager<Operator> users, OperatorLinkTickets tickets, OperatorSessions sessions, SignInSteps steps, Journal journal,
    AdminDbContext db)
    : ICommandHandler<AcceptLink, SignInStep>
{
    internal static readonly Error TooLate = Error.Invalid(T("Ce lien a expiré ou a déjà servi. Demandez-en un nouveau."));

    public async Task<Result<SignInStep>> HandleAsync(AcceptLink command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Ticket) is not var (person, _)) return TooLate;
        var password = command.Password ?? "";
        foreach (var validator in users.PasswordValidators)
            if (await validator.ValidateAsync(users, person, password) is { Succeeded: false } refused) return refused.ToError();
        person.PasswordHash = users.PasswordHasher.HashPassword(person, password);
        person.EmailConfirmed = true;
        await users.UpdateSecurityStampAsync(person);   // le lien ne sert qu'une fois
        await sessions.CloseAllAsync(person.Id, stop);
        journal.Note(person.Id, person.Email!, ActionKinds.PasswordSet, command.Visitor);
        await db.SaveChangesAsync(stop);
        return await steps.NextAsync(person, command.Visitor, stop);
    }
}
