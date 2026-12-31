using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Core.Ai;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>Le plafond mensuel d'appels de l'assistant de l'administration, gardé en base.</summary>
public sealed class AssistantLimit(AdminDbContext db)
{
    public async Task<int> MonthlyCallsAsync(CancellationToken stop) =>
        await db.AssistantSettings.AsNoTracking().Where(s => s.Id == AssistantSettings.Row).Select(s => (int?)s.MonthlyCalls)
            .SingleOrDefaultAsync(stop) ?? AssistantSettings.DefaultMonthlyCalls;
}

public sealed record ListOperatorAiKeys;

public sealed class ListOperatorAiKeysHandler(AdminDbContext db) : IQueryHandler<ListOperatorAiKeys, AiKeyView[]>
{
    public async Task<AiKeyView[]> HandleAsync(ListOperatorAiKeys query, CancellationToken stop)
    {
        var keys = await db.AiKeys.AsNoTracking().OrderBy(k => k.Provider)
            .Select(k => new { k.Provider, k.Hint, k.SetAt, k.RefusedAt, By = db.Users.Where(o => o.Id == k.SetBy).Select(o => o.DisplayName).FirstOrDefault() })
            .ToArrayAsync(stop);
        return [.. keys.Select(k => new AiKeyView(AiKeys.Code(k.Provider), k.Hint, k.SetAt, k.By, k.RefusedAt))];
    }
}

/// <summary>
/// Enregistre ou remplace la clé d'un service pour l'assistant de l'administration. Le mot de passe est redemandé :
/// elle engage une facture. Elle est vérifiée auprès du service avant d'être gardée.
/// </summary>
public sealed record SetOperatorAiKey(string? Provider, string? Key, string? Password, Visitor Visitor);

public sealed class SetOperatorAiKeyHandler(
    AdminDbContext db, UserManager<Operator> users, CurrentOperator current, IAiKeyChecker checker, AiKeySafe safe, Journal journal, TimeProvider clock,
    PlatformKeyRelay relay)
    : ICommandHandler<SetOperatorAiKey, Done>
{
    public async Task<Result<Done>> HandleAsync(SetOperatorAiKey command, CancellationToken stop)
    {
        if (!AiKeys.TryParse(command.Provider, out var provider)) return Error.NotFound;
        var me = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, me, command.Password) is { } refused) return refused;
        var key = command.Key?.Trim();
        if (await AiKeyRules.CheckAsync(checker, provider, key, stop) is { } wrong) return wrong;

        var known = await db.AiKeys.SingleOrDefaultAsync(k => k.Provider == provider, stop);
        if (known is null) db.AiKeys.Add(known = new OperatorAiKey { Provider = provider, Content = [], Hint = "" });
        (known.Content, known.Hint, known.SetBy, known.SetAt, known.RefusedAt) =
            (safe.Close(key!), AiKeys.Hint(key!), current.Id, clock.GetUtcNow(), null);
        journal.Note(current, ActionKinds.AiKeySet, command.Visitor, AiKeys.Code(provider));
        await db.SaveChangesAsync(stop);
        // Si Kiwibi ne répond pas, la clé reste gardée ici : il la recevra au prochain démarrage de l'administration.
        await relay.SendAsync(provider, key!, stop);
        return new Done();
    }
}

public sealed record RemoveOperatorAiKey(string? Provider, string? Password, Visitor Visitor);

public sealed class RemoveOperatorAiKeyHandler(AdminDbContext db, UserManager<Operator> users, CurrentOperator current, Journal journal, PlatformKeyRelay relay)
    : ICommandHandler<RemoveOperatorAiKey, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveOperatorAiKey command, CancellationToken stop)
    {
        if (!AiKeys.TryParse(command.Provider, out var provider)) return Error.NotFound;
        var me = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, me, command.Password) is { } refused) return refused;
        var key = await db.AiKeys.SingleOrDefaultAsync(k => k.Provider == provider, stop);
        if (key is null) return new Done();
        db.AiKeys.Remove(key);
        journal.Note(current, ActionKinds.AiKeyRemoved, command.Visitor, AiKeys.Code(provider));
        await db.SaveChangesAsync(stop);
        await relay.DropAsync(provider, stop);
        return new Done();
    }
}

/// <summary>Le plafond se change comme une clé : il engage la facture.</summary>
public sealed record SetAssistantLimit(int MonthlyCalls, string? Password, Visitor Visitor);

public sealed class SetAssistantLimitHandler(AdminDbContext db, UserManager<Operator> users, CurrentOperator current, Journal journal)
    : ICommandHandler<SetAssistantLimit, Done>
{
    public async Task<Result<Done>> HandleAsync(SetAssistantLimit command, CancellationToken stop)
    {
        if (command.MonthlyCalls is < 1 or > AssistantSettings.MaxMonthlyCalls)
            return Error.Invalid(T($"Le plafond va de 1 à {AssistantSettings.MaxMonthlyCalls} appels par mois."));
        var me = (await users.FindByIdAsync(current.Id.ToString()))!;
        if (await Passwords.CheckAsync(users, me, command.Password) is { } refused) return refused;
        var settings = await db.AssistantSettings.SingleOrDefaultAsync(s => s.Id == AssistantSettings.Row, stop);
        if (settings is null) db.AssistantSettings.Add(settings = new AssistantSettings());
        else if (settings.MonthlyCalls == command.MonthlyCalls) return new Done();
        journal.Note(current, ActionKinds.AiLimitChanged, command.Visitor, detail: $"{settings.MonthlyCalls} → {command.MonthlyCalls}");
        settings.MonthlyCalls = command.MonthlyCalls;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>La consommation de l'assistant de l'administration depuis le début du mois, et son plafond.</summary>
public sealed record GetOperatorAiUsage;

public sealed class GetOperatorAiUsageHandler(AdminDbContext db, AssistantLimit limit, TimeProvider clock)
    : IQueryHandler<GetOperatorAiUsage, AiUsageView>
{
    public async Task<AiUsageView> HandleAsync(GetOperatorAiUsage query, CancellationToken stop)
    {
        var month = AiCalls.MonthOf(clock.GetUtcNow());
        var rows = await db.AiCalls.AsNoTracking().Where(c => c.At >= month && c.Outcome != AiOutcome.Refused).GroupBy(c => c.Provider)
            .Select(g => new { g.Key, Count = g.Count(), Input = g.Sum(c => c.InputTokens), Output = g.Sum(c => c.OutputTokens) })
            .ToListAsync(stop);
        return new AiUsageView(rows.Sum(r => r.Count), await limit.MonthlyCallsAsync(stop),
            [.. rows.OrderBy(r => r.Key).Select(r => new AiProviderUsage(AiKeys.Code(r.Key), r.Count, r.Input, r.Output))]);
    }
}
