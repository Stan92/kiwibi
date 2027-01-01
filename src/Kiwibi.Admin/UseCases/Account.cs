using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

public sealed record MeView(
    Guid Id, string DisplayName, string Email, OperatorRole Role, bool TwoFactorEnabled, int RecoveryCodesLeft, string? Language,
    bool HelpMails, bool ServiceMails);

public sealed record GetMe;

public sealed class GetMeHandler(UserManager<Operator> users, CurrentOperator current) : IQueryHandler<GetMe, MeView>
{
    public async Task<MeView> HandleAsync(GetMe query, CancellationToken stop)
    {
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        return new MeView(person.Id, person.DisplayName, person.Email!, person.Role, person.TwoFactorEnabled,
            await users.CountRecoveryCodesAsync(person), person.Language, person.HelpMails, person.ServiceMails);
    }
}

/// <summary>La langue de ses pages et de ses e-mails.</summary>
public sealed record SetMyLanguage(string? Language);

public sealed class SetMyLanguageHandler(AdminDbContext db, CurrentOperator current) : ICommandHandler<SetMyLanguage, Done>
{
    public async Task<Result<Done>> HandleAsync(SetMyLanguage command, CancellationToken stop)
    {
        if (Language.Known(command.Language) is not { } language) return Error.Invalid(T("Cette langue n'est pas proposée."));
        await db.Users.Where(o => o.Id == current.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Language, language), stop);
        return new Done();
    }
}

/// <summary>Chacun peut désactiver sa propre double authentification, mot de passe redemandé.</summary>
public sealed record DisableMyTwoFactor(string? Password, Visitor Visitor);

public sealed class DisableMyTwoFactorHandler(UserManager<Operator> users, CurrentOperator current, Journal journal, AdminDbContext db)
    : ICommandHandler<DisableMyTwoFactor, Done>
{
    public async Task<Result<Done>> HandleAsync(DisableMyTwoFactor command, CancellationToken stop)
    {
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (!person.TwoFactorEnabled) return new Done();
        if (await Passwords.CheckAsync(users, person, command.Password) is { } refused) return refused;
        await users.SetTwoFactorEnabledAsync(person, false);
        journal.Note(current, ActionKinds.TwoFactorDisabled, command.Visitor, current.Email);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

public sealed record PrepareMyTwoFactor;

public sealed class PrepareMyTwoFactorHandler(UserManager<Operator> users, CurrentOperator current)
    : ICommandHandler<PrepareMyTwoFactor, TwoFactorSetupView>
{
    internal static readonly Error AlreadyOn = new(ErrorKind.Conflict, T("La double authentification est déjà activée."));

    public async Task<Result<TwoFactorSetupView>> HandleAsync(PrepareMyTwoFactor command, CancellationToken stop)
    {
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (person.TwoFactorEnabled) return AlreadyOn;
        return await TwoFactorSetupView.CreateAsync(users, person);
    }
}

/// <summary>Réactivée seulement après un premier code correct, mot de passe redemandé ; de nouveaux codes de secours.</summary>
public sealed record EnableMyTwoFactor(string? Code, string? Password, Visitor Visitor);

/// <summary>Montrés une seule fois.</summary>
public sealed record RecoveryCodes(string[] Codes);

public sealed class EnableMyTwoFactorHandler(UserManager<Operator> users, CurrentOperator current, Journal journal, AdminDbContext db)
    : ICommandHandler<EnableMyTwoFactor, RecoveryCodes>
{
    public async Task<Result<RecoveryCodes>> HandleAsync(EnableMyTwoFactor command, CancellationToken stop)
    {
        var person = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (person.TwoFactorEnabled) return PrepareMyTwoFactorHandler.AlreadyOn;
        if (await Passwords.CheckAsync(users, person, command.Password) is { } refused) return refused;
        if (!await users.VerifyTwoFactorTokenAsync(person, users.Options.Tokens.AuthenticatorTokenProvider, command.Code?.Replace(" ", "") ?? ""))
            return TwoFactorCodes.Wrong;
        person.TwoFactorChosen = true;
        await users.SetTwoFactorEnabledAsync(person, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(person, 8);
        journal.Note(current, ActionKinds.TwoFactorEnabled, command.Visitor, current.Email);
        await db.SaveChangesAsync(stop);
        return new RecoveryCodes([.. codes!]);
    }
}

public sealed record SignOut(Visitor Visitor);

public sealed class SignOutHandler(OperatorSessions sessions, CurrentOperator current, Journal journal, AdminDbContext db)
    : ICommandHandler<SignOut, Done>
{
    public async Task<Result<Done>> HandleAsync(SignOut command, CancellationToken stop)
    {
        await sessions.CloseAsync(current.SessionId, stop);
        journal.Note(current, ActionKinds.SignOut, command.Visitor);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

public sealed record ActionView(DateTimeOffset At, string Operator, string Kind, string? Target, string? Detail, string? Address);

/// <summary>Le journal, du plus récent au plus ancien, page par page.</summary>
public sealed record GetJournal(int Page);

public sealed class GetJournalHandler(AdminDbContext db) : IQueryHandler<GetJournal, Page<ActionView>>
{
    public async Task<Page<ActionView>> HandleAsync(GetJournal query, CancellationToken stop) =>
        await db.Actions.OrderByDescending(a => a.At)
            .Select(a => new ActionView(a.At, a.Operator, a.Kind, a.Target, a.Detail, a.Address))
            .ToPageAsync(await db.Actions.CountAsync(stop), query.Page, stop);
}
