using Kiwibi.Application.History;
using Kiwibi.Core.History;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

public enum AiKeyCheck { Valid, Refused, Unreachable }

/// <summary>Demande au service d'IA si une clé est bien à lui.</summary>
public interface IAiKeyChecker
{
    Task<AiKeyCheck> CheckAsync(AiProvider provider, string key, CancellationToken stop);
}

/// <summary>Ce qu'une clé doit être avant d'être gardée : commun à Kiwibi et à son administration.</summary>
public static class AiKeyRules
{
    /// <summary>Null si elle a la bonne forme et que le service l'accepte.</summary>
    public static async Task<Error?> CheckAsync(IAiKeyChecker checker, AiProvider provider, string? key, CancellationToken stop)
    {
        if (!AiKeys.LooksValid(key)) return Error.Invalid(T("Cette clé n'a pas la forme attendue. Collez-la en entier, sans espace."));
        return await checker.CheckAsync(provider, key!, stop) switch
        {
            AiKeyCheck.Refused => Error.Invalid(T("Ce service refuse cette clé. Vérifiez qu'elle est entière et encore active.")),
            AiKeyCheck.Unreachable => Error.Invalid(T("Ce service n'a pas répondu : la clé n'a pas pu être vérifiée. Réessayez dans un instant.")),
            _ => null,
        };
    }
}

/// <summary>Ce que tout membre peut savoir : les fonctions d'IA sont-elles ouvertes à son compte ?</summary>
/// <param name="Informal">L'assistant tutoie cette personne.</param>
/// <param name="AutoSend">Elle laisse partir sans son accord les commandes que l'assistant prépare.</param>
/// <param name="AutoSendAllowed">Le super administrateur le permet dans ce compte.</param>
/// <param name="OwnHost">Le serveur de l'IA du compte, s'il en a une : chacun sait à qui vont ses questions.</param>
public sealed record AiStatus(bool Available, bool Informal, bool AutoSend, bool AutoSendAllowed, string? OwnHost = null);

public sealed record GetAiStatus;

public sealed class GetAiStatusHandler(KiwibiDbContext db, CurrentAccount current, IAiKeySource keys) : IQueryHandler<GetAiStatus, AiStatus>
{
    public async Task<AiStatus> HandleAsync(GetAiStatus query, CancellationToken stop)
    {
        var person = await db.Users.Where(u => u.Id == current.UserId).Select(u => new { u.Informal, u.AutoSend }).SingleAsync(stop);
        // Pas d'assistant pendant une assistance (les clés et le plafond sont ceux du client). Dans un espace d'essai,
        // les clés de la plateforme, si l'administration n'y a pas fermé Kiwa.
        var own = current.Assistance is null ? await keys.OwnAsync(stop) : null;
        var open = current.Assistance is null && (own?.Usable ?? (await keys.UsableAsync(stop)).Count > 0)
            && (current.Kind != Kiwibi.Core.Accounts.AccountKind.Sandbox || (await db.SandboxLimits.AsNoTracking().SingleAsync(stop)).QuestionsPerSpace > 0);
        return new(open, person.Informal, person.AutoSend,
            await db.Accounts.AnyAsync(a => a.Id == current.Id && a.AutoSendAllowed, stop), own is null ? null : OwnAi.Host(own.Url));
    }
}

/// <summary>
/// La personne choisit d'être tutoyée ou vouvoyée par l'assistant, et si les commandes qu'il prépare partent sans son
/// accord. Pour elle seule.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record SetAssistantChoices(bool Informal, bool AutoSend = false);

public sealed class SetAssistantChoicesHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<SetAssistantChoices, Done>
{
    public async Task<Result<Done>> HandleAsync(SetAssistantChoices command, CancellationToken stop)
    {
        await db.Users.Where(u => u.Id == current.UserId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Informal, command.Informal).SetProperty(u => u.AutoSend, command.AutoSend), stop);
        return new Done();
    }
}

/// <summary>Permet ou interdit à tout le compte l'envoi sans accord des commandes préparées par l'assistant.</summary>
[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record AllowAutoSend(bool Allowed);

public sealed class AllowAutoSendHandler(KiwibiDbContext db, CurrentAccount current, SettingTrail trail) : ICommandHandler<AllowAutoSend, Done>
{
    public async Task<Result<Done>> HandleAsync(AllowAutoSend command, CancellationToken stop)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == current.Id, stop);
        await db.Accounts.Where(a => a.Id == current.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.AutoSendAllowed, command.Allowed), stop);
        await trail.NoteAsync(db, account, ChangeAction.Updated, stop,
            new Dictionary<string, object?> { [nameof(Account.AutoSendAllowed)] = command.Allowed });
        return new Done();
    }
}

/// <summary>Une clé enregistrée, sans elle : de quoi la reconnaître, et qui l'a posée.</summary>
public sealed record AiKeyView(string Provider, string Hint, DateTimeOffset SetAt, string? SetBy, DateTimeOffset? RefusedAt);

public sealed record ListAiKeys;

/// <summary>Null pour qui n'est pas super administrateur : la facture est la sienne, les clés aussi.</summary>
public sealed class ListAiKeysHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListAiKeys, AiKeyView[]?>
{
    public async Task<AiKeyView[]?> HandleAsync(ListAiKeys query, CancellationToken stop)
    {
        if (current.Role != MemberRole.SuperAdministrator) return null;
        var keys = await db.AiKeys.AsNoTracking().OrderBy(k => k.Provider)
            .Select(k => new { k.Provider, k.Hint, k.SetAt, k.RefusedAt, By = db.Users.Where(u => u.Id == k.SetBy).Select(u => u.DisplayName).FirstOrDefault() })
            .ToArrayAsync(stop);
        return [.. keys.Select(k => new AiKeyView(AiKeys.Code(k.Provider), k.Hint, k.SetAt, k.By, k.RefusedAt))];
    }
}

/// <summary>
/// Enregistre ou remplace la clé d'un service d'IA. Le mot de passe est redemandé : cette clé engage la facture
/// du compte chez ce service. Elle est vérifiée auprès de lui avant d'être gardée.
/// </summary>
[AllowedFor(MemberRole.SuperAdministrator)]
[NotInSandbox]
public sealed record SetAiKey(string? Provider, string? Key, string? Password);

public sealed class SetAiKeyHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, IAiKeyChecker checker, AiKeySafe safe, TimeProvider clock)
    : ICommandHandler<SetAiKey, Done>
{
    public async Task<Result<Done>> HandleAsync(SetAiKey command, CancellationToken stop)
    {
        if (!AiKeys.TryParse(command.Provider, out var provider)) return Error.NotFound;
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        var key = command.Key?.Trim();
        if (await AiKeyRules.CheckAsync(checker, provider, key, stop) is { } wrong) return wrong;

        var known = await db.AiKeys.SingleOrDefaultAsync(k => k.Provider == provider, stop);
        if (known is null) db.AiKeys.Add(known = new AiKey { Provider = provider, Content = [], Hint = "" });
        (known.Content, known.Hint, known.SetBy, known.SetAt, known.RefusedAt) =
            (safe.Close(key!), AiKeys.Hint(key!), current.UserId, clock.GetUtcNow(), null);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record RemoveAiKey(string? Provider, string? Password);

public sealed class RemoveAiKeyHandler(KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, SettingTrail trail)
    : ICommandHandler<RemoveAiKey, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveAiKey command, CancellationToken stop)
    {
        if (!AiKeys.TryParse(command.Provider, out var provider)) return Error.NotFound;
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        await trail.NoteItemsAsync(db, db.AiKeys.Where(k => k.Provider == provider), ChangeAction.Deleted, stop);
        await db.AiKeys.Where(k => k.Provider == provider).ExecuteDeleteAsync(stop);
        return new Done();
    }
}
