using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Un appel inscrit au journal, à fermer quand il est fini.</summary>
public sealed record AiCallTicket(Guid Id, DateTimeOffset At);

/// <summary>Le journal des appels payants et son plafond : ceux d'un compte client, ou ceux de l'administration.</summary>
public interface IAiCallBook
{
    /// <summary>
    /// Inscrit l'appel avant de le faire : plusieurs demandes en même temps ne peuvent pas dépasser le plafond ensemble.
    /// Null s'il est atteint.
    /// </summary>
    Task<AiCallTicket?> ReserveAsync(AiNeed need, AiProvider provider, string model, CancellationToken stop);

    Task CloseAsync(AiCallTicket call, AiOutcome outcome, long input, long output, CancellationToken stop);

    /// <summary>Le message à montrer quand le plafond est atteint.</summary>
    Error LimitReached { get; }
}

/// <summary>Tient le journal des appels payants d'un compte, et le plafond du mois.</summary>
public sealed class AiCalls(KiwibiDbContext db, CurrentAccount current, AiSettings settings, TimeProvider clock) : IAiCallBook
{
    Error IAiCallBook.LimitReached => LimitReached;
    public static readonly Error LimitReached = new(ErrorKind.TooManyAttempts,
        T("Le plafond mensuel d'appels à l'IA de ce compte est atteint. Les appels reprennent le premier jour du mois prochain."));

    /// <summary>Le plafond du mois ; null s'il n'y en a pas.</summary>
    public int? Limit => settings.MonthlyCalls > 0 ? settings.MonthlyCalls : null;

    public async Task<bool> IsLimitReachedAsync(CancellationToken stop) =>
        settings.MonthlyCalls > 0 && await CountAsync(stop) >= settings.MonthlyCalls;

    public async Task<AiCallTicket?> ReserveAsync(AiNeed need, AiProvider provider, string model, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // Un compte à la fois, jusqu'à la fin de la transaction ; les autres comptes n'attendent pas.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"ai-calls-{current.Id}"}, 0))", stop);
        if (await IsLimitReachedAsync(stop)) return null;
        var call = new AiCall { At = clock.GetUtcNow(), UserId = current.UserId, Need = need, Provider = provider, Model = model };
        db.AiCalls.Add(call);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        db.Entry(call).State = EntityState.Detached;
        return new AiCallTicket(call.Id, call.At);
    }

    public async Task CloseAsync(AiCallTicket call, AiOutcome outcome, long input, long output, CancellationToken stop)
    {
        var duration = (int)(clock.GetUtcNow() - call.At).TotalMilliseconds;
        await db.AiCalls.Where(c => c.Id == call.Id && c.At == call.At).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Outcome, outcome).SetProperty(c => c.InputTokens, input)
            .SetProperty(c => c.OutputTokens, output).SetProperty(c => c.DurationMs, duration), stop);
    }

    /// <summary>Les appels du mois en cours pour tout le compte, ceux refusés exceptés.</summary>
    public Task<int> CountAsync(CancellationToken stop)
    {
        var month = MonthOf(clock.GetUtcNow());
        return db.AiCalls.CountAsync(c => c.At >= month && c.Outcome != AiOutcome.Refused, stop);
    }

    public static DateTimeOffset MonthOf(DateTimeOffset now) => new(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);
}

public sealed record AiProviderUsage(string Provider, int Calls, long InputTokens, long OutputTokens);

/// <param name="Limit">Null : pas de plafond.</param>
public sealed record AiUsageView(int Calls, int? Limit, List<AiProviderUsage> Providers);

/// <summary>La consommation du mois en cours. Null pour qui n'est pas super administrateur, comme les clés.</summary>
public sealed record GetAiUsage;

public sealed class GetAiUsageHandler(KiwibiDbContext db, CurrentAccount current, AiSettings settings, TimeProvider clock)
    : IQueryHandler<GetAiUsage, AiUsageView?>
{
    public async Task<AiUsageView?> HandleAsync(GetAiUsage query, CancellationToken stop)
    {
        if (current.Role != MemberRole.SuperAdministrator) return null;
        var month = AiCalls.MonthOf(clock.GetUtcNow());
        var rows = await db.AiCalls.Where(c => c.At >= month && c.Outcome != AiOutcome.Refused).GroupBy(c => c.Provider)
            .Select(g => new { g.Key, Count = g.Count(), Input = g.Sum(c => c.InputTokens), Output = g.Sum(c => c.OutputTokens) })
            .ToListAsync(stop);
        return new AiUsageView(rows.Sum(r => r.Count), settings.MonthlyCalls > 0 ? settings.MonthlyCalls : null,
            [.. rows.OrderBy(r => r.Key).Select(r => new AiProviderUsage(AiKeys.Code(r.Key), r.Count, r.Input, r.Output))]);
    }
}
