using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Admin.UseCases;

// Les clés d'accès d'un collaborateur : le même code que Kiwibi (PasskeyCeremonies, PasskeyBook), ses propres tables.

public sealed record ListMyPasskeys;

public sealed class ListMyPasskeysHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<ListMyPasskeys, List<PasskeyView>>
{
    public Task<List<PasskeyView>> HandleAsync(ListMyPasskeys query, CancellationToken stop) => PasskeyBook.ListAsync(db, current.Id, stop);
}

/// <summary>Le mot de passe est redemandé : une page laissée ouverte ne doit pas suffire à ajouter un appareil.</summary>
public sealed record StartMyPasskeyCreation(string? Password, HttpContext Http);

public sealed class StartMyPasskeyCreationHandler(
    AdminDbContext db, UserManager<Operator> users, CurrentOperator current, PasskeyCeremonies<Operator> ceremonies)
    : ICommandHandler<StartMyPasskeyCreation, PasskeyChallenge>
{
    public async Task<Result<PasskeyChallenge>> HandleAsync(StartMyPasskeyCreation command, CancellationToken stop)
    {
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, person, command.Password) is { } refused) return refused;
        if (await PasskeyBook.FullAsync(db, person.Id, stop) is { } full) return full;
        return await ceremonies.StartCreationAsync(person.Id.ToString(), person.Email!, person.DisplayName, command.Http);
    }
}

public sealed record AddMyPasskey(string? Credential, string? State, string? Name, Visitor Visitor, HttpContext Http);

public sealed class AddMyPasskeyHandler(
    AdminDbContext db, UserManager<Operator> users, CurrentOperator current, PasskeyCeremonies<Operator> ceremonies, Journal journal,
    OperatorMails? mails = null) : ICommandHandler<AddMyPasskey, PasskeyView>
{
    public async Task<Result<PasskeyView>> HandleAsync(AddMyPasskey command, CancellationToken stop)
    {
        var made = await ceremonies.FinishCreationAsync(current.Id.ToString(), command.Credential, command.State, command.Name, command.Http);
        if (made.Error is not null) return made.Error;
        if (await PasskeyBook.FullAsync(db, current.Id, stop) is { } full) return full;
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        var added = await PasskeyBook.AddAsync(users, person, made.Value!);
        if (added.Error is not null) return added;
        journal.Note(current, ActionKinds.PasskeyAdded, command.Visitor, detail: added.Value!.Name);
        await db.SaveChangesAsync(stop);
        mails?.PasskeyAdded(person, added.Value.Name);
        return added;
    }
}

public sealed record RenameMyPasskey(string? Id, string? Name);

public sealed class RenameMyPasskeyHandler(UserManager<Operator> users, CurrentOperator current) : ICommandHandler<RenameMyPasskey, Done>
{
    public async Task<Result<Done>> HandleAsync(RenameMyPasskey command, CancellationToken stop) =>
        await PasskeyBook.RenameAsync(users, (await users.FindByIdAsync(current.Id.ToString()))!, command.Id, command.Name);
}

public sealed record RemoveMyPasskey(string? Id, string? Password, Visitor Visitor);

public sealed class RemoveMyPasskeyHandler(UserManager<Operator> users, CurrentOperator current, Journal journal, AdminDbContext db)
    : ICommandHandler<RemoveMyPasskey, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveMyPasskey command, CancellationToken stop)
    {
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, person, command.Password) is { } refused) return refused;
        var removed = await PasskeyBook.RemoveAsync(users, person, command.Id);
        if (removed.Error is not null) return removed;
        journal.Note(current, ActionKinds.PasskeyRemoved, command.Visitor);
        await db.SaveChangesAsync(stop);
        return removed;
    }
}

// --- La connexion

public sealed record StartOperatorPasskeySignIn(HttpContext Http);

public sealed class StartOperatorPasskeySignInHandler(PasskeyCeremonies<Operator> ceremonies)
    : ICommandHandler<StartOperatorPasskeySignIn, PasskeyChallenge>
{
    public async Task<Result<PasskeyChallenge>> HandleAsync(StartOperatorPasskeySignIn command, CancellationToken stop) =>
        await ceremonies.StartRequestAsync(command.Http);
}

/// <summary>
/// Une clé d'accès remplace le mot de passe et le second code : elle a vérifié la personne (visage, empreinte ou code
/// de l'appareil), exigé à la création comme ici. Elle ne s'ajoute qu'une fois connecté, donc après le premier
/// réglage de la double authentification, qui reste obligatoire.
/// </summary>
public sealed record OperatorPasskeySignIn(string? Credential, string? State, Visitor Visitor, HttpContext Http);

public sealed class OperatorPasskeySignInHandler(
    AdminDbContext db, UserManager<Operator> users, PasskeyCeremonies<Operator> ceremonies, SignInSteps steps, TimeProvider clock)
    : ICommandHandler<OperatorPasskeySignIn, SignInStep>
{
    public async Task<Result<SignInStep>> HandleAsync(OperatorPasskeySignIn command, CancellationToken stop)
    {
        if (await ceremonies.FinishRequestAsync(command.Credential, command.State, command.Http) is not var (person, passkey))
        {
            await steps.RefuseAsync(null, "", command.Visitor, "clé d'accès refusée", stop);
            return PasskeyBook.Refused;
        }
        if (await users.IsLockedOutAsync(person))
        {
            await steps.RefuseAsync(person.Id, person.Email!, command.Visitor, "trop d'essais", stop);
            return TwoFactorCodes.Locked;
        }
        await PasskeyBook.NoteUseAsync(users, db, person, person.Id, passkey, clock.GetUtcNow(), stop);
        return await steps.OpenAsync(person, command.Visitor, stop, passkey: true);
    }
}
