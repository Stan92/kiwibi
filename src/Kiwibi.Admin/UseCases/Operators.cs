using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

// Réservé aux super administrateurs (SuperAdministratorFilter). Personne ne touche ici à son propre accès : son rôle,
// sa double authentification et son retrait passent par « Mon compte » ou par un autre super administrateur. Comme
// celui qui agit est lui-même super administrateur et ne peut pas se viser, il en reste toujours au moins un.

public sealed record OperatorView(
    Guid Id, string DisplayName, string Email, OperatorRole Role, bool TwoFactorEnabled, bool Pending,
    DateTimeOffset CreatedAt, DateTimeOffset? LastSignInAt, bool You);

/// <summary>Les collaborateurs, par nom. Cherche dans le nom et l'adresse.</summary>
public sealed record GetOperators(string? Search, int Page);

public sealed class GetOperatorsHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<GetOperators, Page<OperatorView>>
{
    public async Task<Page<OperatorView>> HandleAsync(GetOperators query, CancellationToken stop)
    {
        IQueryable<Operator> found = db.Users;
        if (Paging.Containing(query.Search) is { } like)
            found = found.Where(o => EF.Functions.ILike(o.DisplayName, like, Paging.Escape) || EF.Functions.ILike(o.Email!, like, Paging.Escape));
        return await found.OrderBy(o => o.DisplayName).ThenBy(o => o.Id)
            .Select(o => new OperatorView(o.Id, o.DisplayName, o.Email!, o.Role, o.TwoFactorEnabled, o.PasswordHash == null,
                o.CreatedAt, db.Sessions.Where(s => s.OperatorId == o.Id).Max(s => (DateTimeOffset?)s.CreatedAt), o.Id == current.Id))
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}

/// <summary>Les règles communes : l'exploitant visé existe, et ce n'est pas soi-même.</summary>
public sealed class OperatorTargets(UserManager<Operator> users, CurrentOperator current)
{
    internal static readonly Error NotYourself = new(ErrorKind.Conflict, T("Pour votre propre accès, passez par « Mon compte »."));
    internal static readonly Error NoMail = new(ErrorKind.Conflict, T("L'envoi d'e-mails n'est pas réglé sur ce serveur."));

    public async Task<Result<Operator>> FindAsync(Guid id)
    {
        if (id == current.Id) return NotYourself;
        return await users.FindByIdAsync(id.ToString()) is { } person ? person : new Error(ErrorKind.NotFound, T("Ce collaborateur n'existe plus."));
    }
}

/// <summary>Invite un exploitant par e-mail : il choisit son mot de passe et règle sa double authentification.</summary>
public sealed record InviteOperator(string? Email, string? DisplayName, OperatorRole Role, Visitor Visitor);

public sealed class InviteOperatorHandler(
    UserManager<Operator> users, AdminDbContext db, OperatorLinkTickets tickets, CurrentOperator current, Journal journal,
    TimeProvider clock, OperatorMails? mails = null) : ICommandHandler<InviteOperator, OperatorView>
{
    public async Task<Result<OperatorView>> HandleAsync(InviteOperator command, CancellationToken stop)
    {
        if (mails is null) return OperatorTargets.NoMail;
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;
        if (Names.Clean(command.DisplayName) is not { } name) return Names.Bad;
        if (!Enum.IsDefined(command.Role)) return Error.Invalid(T("Ce rôle n'existe pas."));
        if (await users.FindByEmailAsync(email) is not null) return new Error(ErrorKind.Conflict, T("Cette adresse a déjà un accès."));
        var person = new Operator { DisplayName = name, UserName = email, Email = email, Role = command.Role, CreatedAt = clock.GetUtcNow() };
        var created = await users.CreateAsync(person);
        if (!created.Succeeded) return created.ToError();
        var host = (await users.FindByIdAsync(current.Id.ToString()))!.DisplayName;
        journal.Note(current, ActionKinds.OperatorInvited, command.Visitor, email, command.Role.ToString());
        await db.SaveChangesAsync(stop);
        if (!await mails.InviteAsync(person, host, tickets.Create(person), stop))
            return new Error(ErrorKind.Conflict, T("L'accès est créé, mais l'e-mail n'est pas parti. Renvoyez l'invitation."));
        return new OperatorView(person.Id, name, email, person.Role, false, true, person.CreatedAt, null, false);
    }
}

/// <summary>Une invitation perdue ou périmée : un nouveau lien, l'ancien ne vaut plus.</summary>
public sealed record ResendInvitation(Guid Id, Visitor Visitor);

public sealed class ResendInvitationHandler(
    UserManager<Operator> users, OperatorTargets targets, OperatorLinkTickets tickets, CurrentOperator current, Journal journal,
    AdminDbContext db, OperatorMails? mails = null) : ICommandHandler<ResendInvitation, Done>
{
    public async Task<Result<Done>> HandleAsync(ResendInvitation command, CancellationToken stop)
    {
        if (mails is null) return OperatorTargets.NoMail;
        if ((await targets.FindAsync(command.Id)).Error is { } error) return error;
        var person = (await users.FindByIdAsync(command.Id.ToString()))!;
        if (person.PasswordHash is not null) return new Error(ErrorKind.Conflict, T("Cette personne a déjà choisi son mot de passe."));
        await users.UpdateSecurityStampAsync(person);
        var host = (await users.FindByIdAsync(current.Id.ToString()))!.DisplayName;
        journal.Note(current, ActionKinds.InvitationResent, command.Visitor, person.Email);
        await db.SaveChangesAsync(stop);
        return await mails.InviteAsync(person, host, tickets.Create(person), stop)
            ? new Done() : new Error(ErrorKind.Conflict, T("L'e-mail n'est pas parti. Réessayez dans un instant."));
    }
}

public sealed record ChangeOperatorRole(Guid Id, OperatorRole Role, Visitor Visitor);

public sealed class ChangeOperatorRoleHandler(
    UserManager<Operator> users, OperatorTargets targets, CurrentOperator current, Journal journal)
    : ICommandHandler<ChangeOperatorRole, Done>
{
    public async Task<Result<Done>> HandleAsync(ChangeOperatorRole command, CancellationToken stop)
    {
        if (!Enum.IsDefined(command.Role)) return Error.Invalid(T("Ce rôle n'existe pas."));
        var found = await targets.FindAsync(command.Id);
        if (found.Error is { } error) return error;
        var person = found.Value!;
        if (person.Role == command.Role) return new Done();
        journal.Note(current, ActionKinds.OperatorRoleChanged, command.Visitor, person.Email, $"{person.Role} → {command.Role}");
        person.Role = command.Role;
        await users.UpdateAsync(person);   // enregistre aussi le journal
        return new Done();
    }
}

/// <summary>Téléphone perdu : la personne règle de nouveau sa double authentification à sa prochaine connexion.</summary>
public sealed record ResetOperatorTwoFactor(Guid Id, string? Password, Visitor Visitor);

public sealed class ResetOperatorTwoFactorHandler(
    UserManager<Operator> users, OperatorTargets targets, OperatorSessions sessions, CurrentOperator current, Journal journal)
    : ICommandHandler<ResetOperatorTwoFactor, Done>
{
    public async Task<Result<Done>> HandleAsync(ResetOperatorTwoFactor command, CancellationToken stop)
    {
        var me = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, me, command.Password) is { } refused) return refused;
        var found = await targets.FindAsync(command.Id);
        if (found.Error is { } error) return error;
        var person = found.Value!;
        person.TwoFactorChosen = false;
        person.TwoFactorEnabled = false;
        await users.ResetAuthenticatorKeyAsync(person);   // l'ancien téléphone ne donne plus de bons codes
        await sessions.CloseAllAsync(person.Id, stop);
        journal.Note(current, ActionKinds.OperatorTwoFactorReset, command.Visitor, person.Email);
        await users.UpdateAsync(person);
        return new Done();
    }
}

public sealed record RemoveOperator(Guid Id, string? Password, Visitor Visitor);

public sealed class RemoveOperatorHandler(
    UserManager<Operator> users, OperatorTargets targets, CurrentOperator current, Journal journal, AdminDbContext db)
    : ICommandHandler<RemoveOperator, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveOperator command, CancellationToken stop)
    {
        var me = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, me, command.Password) is { } refused) return refused;
        var found = await targets.FindAsync(command.Id);
        if (found.Error is { } error) return error;
        var person = found.Value!;
        // Ses sessions partent avec lui ; le journal garde son adresse.
        journal.Note(current, ActionKinds.OperatorRemoved, command.Visitor, person.Email);
        await db.SaveChangesAsync(stop);
        // Ses conversations avec l'assistant, que lui seul lisait.
        await db.AiConversations.Where(c => c.OperatorId == person.Id).ExecuteDeleteAsync(stop);
        var removed = await users.DeleteAsync(person);
        return removed.Succeeded ? new Done() : removed.ToError();
    }
}

/// <summary>Mot de passe oublié : un lien par e-mail, si l'adresse a un accès. La réponse ne le dit pas.</summary>
public sealed record ForgetPassword(string? Email, Visitor Visitor);

public sealed class ForgetPasswordHandler(
    UserManager<Operator> users, OperatorLinkTickets tickets, Journal journal, AdminDbContext db, OperatorMails? mails = null)
    : ICommandHandler<ForgetPassword, Done>
{
    public async Task<Result<Done>> HandleAsync(ForgetPassword command, CancellationToken stop)
    {
        if (mails is null) return OperatorTargets.NoMail;
        if (Emails.Clean(command.Email) is { } email && await users.FindByEmailAsync(email) is { PasswordHash: not null } person)
        {
            journal.Note(person.Id, person.Email!, ActionKinds.PasswordLinkSent, command.Visitor);
            await db.SaveChangesAsync(stop);
            mails.Password(person, tickets.Create(person));
        }
        return new Done();
    }
}

/// <summary>Ce que la page doit savoir avant toute connexion.</summary>
public sealed record OptionsView(bool Mail, string? GrafanaUrl);
