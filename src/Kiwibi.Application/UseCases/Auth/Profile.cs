using Kiwibi.Application.History;
using Kiwibi.Core.History;
using Kiwibi.Core.Languages;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Auth;

/// <param name="AvatarAt">Quand la photo de profil a été choisie ; null s'il n'y en a pas.</param>
/// <param name="Language">« fr », « en » ; null tant que la personne n'a rien choisi.</param>
/// <param name="Assistance">Une session d'assistance : ce que les pages doivent en dire et en cacher. Null pour un membre.</param>
/// <param name="Kind">Client, démonstration ou bac à sable : les pages l'annoncent en haut.</param>
/// <param name="ExpiresAt">Un espace du bac à sable : quand il sera effacé.</param>
/// <param name="SandboxUrl">Un espace du bac à sable : où revient le visiteur qui l'efface.</param>
public sealed record ProfileView(
    Guid Id, string DisplayName, string Email, string AccountName, MemberRole Role, bool TwoFactorEnabled, DateTimeOffset? AvatarAt,
    string? Language, AssistanceProfile? Assistance = null, Kiwibi.Core.Accounts.AccountKind Kind = default, DateTimeOffset? ExpiresAt = null,
    string? SandboxUrl = null);

public sealed record AssistanceProfile(string Operator, DateTimeOffset EndsAt, bool Photos, bool Changes);

public sealed record GetProfile;

public sealed class GetProfileHandler(KiwibiDbContext db, CurrentAccount current, Sandbox.SandboxSettings? sandbox = null)
    : IQueryHandler<GetProfile, ProfileView>
{
    public async Task<ProfileView> HandleAsync(GetProfile query, CancellationToken stop) =>
        await ReadAsync(stop) is var view && view.Kind == Kiwibi.Core.Accounts.AccountKind.Sandbox && sandbox?.Url is { Length: > 0 } url
            ? view with { SandboxUrl = url } : view;

    private Task<ProfileView> ReadAsync(CancellationToken stop) => current.Assistance is { } assistance
        ? db.SupportGrants.Where(g => g.Id == assistance.GrantId)
            .Select(g => new ProfileView(current.UserId, db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).First(), "",
                db.Accounts.Where(a => a.Id == g.AccountId).Select(a => a.Name).First(), current.Role, false, null, null,
                new AssistanceProfile(assistance.Operator, g.EndsAt, g.Photos, g.Changes)))
            .SingleAsync(stop)
        : db.Memberships.Where(m => m.UserId == current.UserId && m.AccountId == current.Id)
            .Select(m => new ProfileView(m.UserId, m.User!.DisplayName, m.User.Email!, m.Account!.Name, m.Role, m.User.TwoFactorEnabled,
                db.Avatars.Where(a => a.UserId == m.UserId).Select(a => (DateTimeOffset?)a.At).SingleOrDefault(), m.User.Language,
                null, m.Account.Kind, m.Account.ExpiresAt))
            .SingleAsync(stop);
}

/// <summary>Le nom du compte ne se donne que si on le change, ce que seul le super administrateur peut faire.</summary>
[AllowedFor(MemberRole.User)]
public sealed record UpdateProfile(string? DisplayName, string? AccountName);

public sealed class UpdateProfileHandler(KiwibiDbContext db, CurrentAccount current, SettingTrail trail) : ICommandHandler<UpdateProfile, Done>
{
    public async Task<Result<Done>> HandleAsync(UpdateProfile command, CancellationToken stop)
    {
        if (Names.Clean(command.DisplayName) is not { } displayName) return Names.Bad;
        string? accountName = null;
        if (command.AccountName is not null)
        {
            if (current.Role != MemberRole.SuperAdministrator) return Error.Forbidden;
            if ((accountName = Names.Clean(command.AccountName)) is null) return Names.Bad;
        }
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        await db.Users.Where(u => u.Id == current.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, displayName), stop);
        if (accountName is not null)
        {
            var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == current.Id, stop);
            await db.Accounts.Where(a => a.Id == current.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Name, accountName), stop);
            await trail.NoteAsync(db, account, ChangeAction.Updated, stop, new Dictionary<string, object?> { [nameof(Account.Name)] = accountName });
        }
        await transaction.CommitAsync(stop);
        return new Done();
    }
}

/// <summary>La langue de la personne : celle de ses pages, et plus tard de ses e-mails et notifications.</summary>
[AllowedFor(MemberRole.User)]
public sealed record SetLanguage(string? Language);

public sealed class SetLanguageHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<SetLanguage, Done>
{
    public async Task<Result<Done>> HandleAsync(SetLanguage command, CancellationToken stop)
    {
        if (Language.Known(command.Language) is not { } language) return Error.Invalid(T("Cette langue n'est pas proposée."));
        await db.Users.Where(u => u.Id == current.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, language), stop);
        return new Done();
    }
}

/// <summary>Les autres navigateurs sont déconnectés : on change souvent de mot de passe parce qu'il a été vu.</summary>
[AllowedFor(MemberRole.User)]
public sealed record ChangePassword(string? Current, string? New);

public sealed class ChangePasswordHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, ICommandHandler<RevokeSessions, Done> sessions)
    : ICommandHandler<ChangePassword, Done>
{
    public async Task<Result<Done>> HandleAsync(ChangePassword command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Current) is { } refused) return refused;
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var result = await users.ChangePasswordAsync(user, command.Current!, command.New ?? "");
        if (!result.Succeeded) return result.ToError();
        await sessions.HandleAsync(new RevokeSessions(null), stop);
        await transaction.CommitAsync(stop);
        return new Done();
    }
}

// --- Sessions

public sealed record SessionView(Guid Id, string? Browser, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, bool Current);

public sealed record ListSessions;

public sealed class ListSessionsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
    : IQueryHandler<ListSessions, List<SessionView>>
{
    public Task<List<SessionView>> HandleAsync(ListSessions query, CancellationToken stop)
    {
        var (now, sessionId) = (clock.GetUtcNow(), current.SessionId);
        return db.Sessions.Where(s => s.UserId == current.UserId && s.App == null && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastUsedAt)
            .Select(s => new SessionView(s.Id, s.Browser, s.CreatedAt, s.LastUsedAt, s.Id == sessionId)).ToListAsync(stop);
    }
}

/// <summary>Déconnecte un navigateur ou une application reliée, ou tous les autres si <c>Id</c> est vide.</summary>
[AllowedFor(MemberRole.User)]
public sealed record RevokeSessions(Guid? Id);

public sealed class RevokeSessionsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
    : ICommandHandler<RevokeSessions, Done>
{
    public async Task<Result<Done>> HandleAsync(RevokeSessions command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var mine = db.Sessions.Where(s => s.UserId == current.UserId && s.RevokedAt == null);
        var count = await (command.Id is { } id ? mine.Where(s => s.Id == id) : mine.Where(s => s.Id != current.SessionId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
        return command.Id is not null && count == 0 ? Error.NotFound : new Done();
    }
}

// --- Double authentification

public sealed record TwoFactorView(bool Enabled, int RecoveryCodesLeft);

public sealed record GetTwoFactor;

public sealed class GetTwoFactorHandler(UserManager<AppUser> users, CurrentAccount current) : IQueryHandler<GetTwoFactor, TwoFactorView>
{
    public async Task<TwoFactorView> HandleAsync(GetTwoFactor query, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        return new TwoFactorView(user.TwoFactorEnabled, await users.CountRecoveryCodesAsync(user));
    }
}

/// <summary>À saisir, ou à scanner en QR code, dans l'application du téléphone.</summary>
public sealed record TwoFactorSetupView(string Key, string Uri);

[AllowedFor(MemberRole.User)]
public sealed record PrepareTwoFactor;

public sealed class PrepareTwoFactorHandler(UserManager<AppUser> users, CurrentAccount current)
    : ICommandHandler<PrepareTwoFactor, TwoFactorSetupView>
{
    internal static readonly Error AlreadyOn = new(ErrorKind.Conflict, T("La double authentification est déjà activée."));

    public async Task<Result<TwoFactorSetupView>> HandleAsync(PrepareTwoFactor command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (user.TwoFactorEnabled) return AlreadyOn;
        await users.ResetAuthenticatorKeyAsync(user);
        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        return new TwoFactorSetupView(key,
            $"otpauth://totp/Kiwibi:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer=Kiwibi&digits=6");
    }
}

/// <summary>
/// Activée seulement après un premier code correct : sinon, l'utilisateur pourrait s'enfermer dehors. Avec le mot de
/// passe aussi : sinon, quelqu'un d'autre pourrait l'enfermer dehors depuis une page laissée ouverte.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record EnableTwoFactor(string? Code, string? Password);

public sealed record RecoveryCodesView(string[] Codes)
{
    /// <summary>De nouveaux codes ; les anciens ne valent plus rien.</summary>
    internal static async Task<RecoveryCodesView> CreateAsync(UserManager<AppUser> users, AppUser user) =>
        new([.. (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 8))!]);
}

public sealed class EnableTwoFactorHandler(UserManager<AppUser> users, CurrentAccount current)
    : ICommandHandler<EnableTwoFactor, RecoveryCodesView>
{
    public async Task<Result<RecoveryCodesView>> HandleAsync(EnableTwoFactor command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (user.TwoFactorEnabled) return PrepareTwoFactorHandler.AlreadyOn;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        if (!await users.VerifyTwoFactorTokenAsync(
                user, users.Options.Tokens.AuthenticatorTokenProvider, command.Code?.Replace(" ", "") ?? ""))
            return TwoFactorCodes.Wrong;
        await users.SetTwoFactorEnabledAsync(user, true);
        return await RecoveryCodesView.CreateAsync(users, user);
    }
}

/// <summary>Demande un code : une page laissée ouverte ne suffit pas pour retirer cette protection.</summary>
[AllowedFor(MemberRole.User)]
public sealed record DisableTwoFactor(string? Code);

public sealed class DisableTwoFactorHandler(UserManager<AppUser> users, CurrentAccount current)
    : ICommandHandler<DisableTwoFactor, Done>
{
    public async Task<Result<Done>> HandleAsync(DisableTwoFactor command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (!user.TwoFactorEnabled) return new Done();
        if (await TwoFactorCodes.CheckAsync(users, user, command.Code) is { } refused) return refused;
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        return new Done();
    }
}

/// <summary>Remplace les codes de secours, perdus ou presque tous utilisés.</summary>
[AllowedFor(MemberRole.User)]
public sealed record RenewRecoveryCodes(string? Code);

public sealed class RenewRecoveryCodesHandler(UserManager<AppUser> users, CurrentAccount current)
    : ICommandHandler<RenewRecoveryCodes, RecoveryCodesView>
{
    public async Task<Result<RecoveryCodesView>> HandleAsync(RenewRecoveryCodes command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (!user.TwoFactorEnabled) return Error.NotFound;
        if (await TwoFactorCodes.CheckAsync(users, user, command.Code) is { } refused) return refused;
        return await RecoveryCodesView.CreateAsync(users, user);
    }
}
