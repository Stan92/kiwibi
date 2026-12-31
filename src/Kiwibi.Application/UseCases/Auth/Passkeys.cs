using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Application.Auth;

// --- Les clés d'accès de la personne connectée (« Mon compte »)

public sealed record ListPasskeys;

public sealed class ListPasskeysHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListPasskeys, List<PasskeyView>>
{
    public Task<List<PasskeyView>> HandleAsync(ListPasskeys query, CancellationToken stop) => PasskeyBook.ListAsync(db, current.UserId, stop);
}

/// <summary>
/// Le début de l'ajout d'une clé : le mot de passe est redemandé, sinon une page laissée ouverte suffirait à ouvrir
/// le compte à un autre appareil.
/// </summary>
[AllowedFor(MemberRole.User)]
[NotInSandbox]
public sealed record StartPasskeyCreation(string? Password, HttpContext Http);

public sealed class StartPasskeyCreationHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, PasskeyCeremonies<AppUser> ceremonies)
    : ICommandHandler<StartPasskeyCreation, PasskeyChallenge>
{
    public async Task<Result<PasskeyChallenge>> HandleAsync(StartPasskeyCreation command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        if (await PasskeyBook.FullAsync(db, user.Id, stop) is { } full) return full;
        return await ceremonies.StartCreationAsync(user.Id.ToString(), user.Email!, user.DisplayName, command.Http);
    }
}

/// <summary>La réponse du navigateur : la clé est vérifiée, enregistrée sous son nom, et la personne prévenue par e-mail.</summary>
[AllowedFor(MemberRole.User)]
[NotInSandbox]
public sealed record AddPasskey(string? Credential, string? State, string? Name, HttpContext Http);

public sealed class AddPasskeyHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, PasskeyCeremonies<AppUser> ceremonies, TimeProvider clock,
    AccountMails? mails = null) : ICommandHandler<AddPasskey, PasskeyView>
{
    public async Task<Result<PasskeyView>> HandleAsync(AddPasskey command, CancellationToken stop)
    {
        var made = await ceremonies.FinishCreationAsync(current.UserId.ToString(), command.Credential, command.State, command.Name, command.Http);
        if (made.Error is not null) return made.Error;
        if (await PasskeyBook.FullAsync(db, current.UserId, stop) is { } full) return full;
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        var added = await PasskeyBook.AddAsync(users, user, made.Value!);
        if (added.Error is null && mails is not null)
            mails.PasskeyAdded(user, added.Value!.Name, await LocalTimes.ForUserAsync(db, user.Id, clock.GetUtcNow(), stop));
        return added;
    }
}

[AllowedFor(MemberRole.User)]
public sealed record RenamePasskey(string? Id, string? Name);

public sealed class RenamePasskeyHandler(UserManager<AppUser> users, CurrentAccount current) : ICommandHandler<RenamePasskey, Done>
{
    public async Task<Result<Done>> HandleAsync(RenamePasskey command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        return await PasskeyBook.RenameAsync(users, user, command.Id, command.Name);
    }
}

/// <summary>Le mot de passe est redemandé : retirer une clé ne doit pas se faire depuis une page laissée ouverte.</summary>
[AllowedFor(MemberRole.User)]
public sealed record RemovePasskey(string? Id, string? Password);

public sealed class RemovePasskeyHandler(UserManager<AppUser> users, CurrentAccount current) : ICommandHandler<RemovePasskey, Done>
{
    public async Task<Result<Done>> HandleAsync(RemovePasskey command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        return await PasskeyBook.RemoveAsync(users, user, command.Id);
    }
}

// --- La connexion par clé d'accès

[Anonymous]
public sealed record StartPasskeySignIn(HttpContext Http);

public sealed class StartPasskeySignInHandler(PasskeyCeremonies<AppUser> ceremonies) : ICommandHandler<StartPasskeySignIn, PasskeyChallenge>
{
    public async Task<Result<PasskeyChallenge>> HandleAsync(StartPasskeySignIn command, CancellationToken stop) =>
        await ceremonies.StartRequestAsync(command.Http);
}

/// <summary>
/// Une clé d'accès vaut le mot de passe et le second code : elle prouve l'appareil, et la personne (visage, empreinte
/// ou code de l'appareil, exigés à la création comme ici).
/// </summary>
[Anonymous]
public sealed record PasskeySignIn(string? Credential, string? State, Visitor Visitor, HttpContext Http);

public sealed class PasskeySignInHandler(
    KiwibiDbContext db, UserManager<AppUser> users, PasskeyCeremonies<AppUser> ceremonies, SessionService sessions, TimeProvider clock)
    : ICommandHandler<PasskeySignIn, SignInOutcome>
{
    public async Task<Result<SignInOutcome>> HandleAsync(PasskeySignIn command, CancellationToken stop)
    {
        if (await ceremonies.FinishRequestAsync(command.Credential, command.State, command.Http) is not var (user, passkey))
            return PasskeyBook.Refused;
        if (await users.IsLockedOutAsync(user))
        {
            await sessions.RefuseAsync(user.Id, command.Visitor, SignInKind.Locked, stop);
            return LogInHandler.Locked;
        }
        await PasskeyBook.NoteUseAsync(users, db, user, user.Id, passkey, clock.GetUtcNow(), stop);
        await users.ResetAccessFailedCountAsync(user);
        return new SignInOutcome(await sessions.OpenAsync(user, command.Visitor, stop, passkey: true), null);
    }
}
