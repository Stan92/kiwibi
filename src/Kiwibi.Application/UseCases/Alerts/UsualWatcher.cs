using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Alerts;

/// <summary>
/// Calcule chaque nuit la zone habituelle des mesures, puis garde celles qui en sortent. Rien n'est jamais envoyé ;
/// <see cref="UnusualSettings.Shown"/> dit si l'accueil les montre.
/// </summary>
public sealed class UsualWatcher(IServiceScopeFactory scopes, TimeProvider clock, ILogger<UsualWatcher> logger)
    : PeriodicService(TimeSpan.FromMinutes(10), "Valeurs habituelles remises à plus tard", logger)
{
    /// <summary>L'heure (UTC) du calcul : la nuit en Europe.</summary>
    private const int NightHour = 2;
    private static readonly TimeSpan Slot = TimeSpan.FromMinutes(10);
    /// <summary>Le calcul lit quatre semaines de mesures : plus long que les 30 secondes d'une lecture ordinaire.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    private DateTimeOffset? _computed;

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        var night = new DateTimeOffset(now.UtcDateTime.Date.AddHours(NightHour), TimeSpan.Zero);
        if (now < night) night = night.AddDays(-1);
        List<Guid> known;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            // Après un redémarrage du serveur : le calcul de cette nuit n'est pas refait.
            _computed ??= await db.UsualRanges.IgnoreQueryFilters().MaxAsync(r => (DateTimeOffset?)r.ComputedAt, stop);
            if (_computed is null || _computed < night)
            {
                var measured = await db.LatestValues.IgnoreQueryFilters().Select(l => l.AccountId).Distinct().ToListAsync(stop);
                await EachAccountAsync(scopes, measured, (account, own) => ComputeAsync(own.GetRequiredService<KiwibiDbContext>(), account, now, stop));
                _computed = now;
                await SumUpAsync(db, now, stop);
            }
            known = await db.UsualRanges.IgnoreQueryFilters().Select(r => r.AccountId).Distinct().ToListAsync(stop);
        }
        await EachAccountAsync(scopes, known, (_, own) => WatchAsync(own.GetRequiredService<KiwibiDbContext>(), now, stop));
    }

    /// <summary>Ce qu'il aurait dit depuis la veille : c'est ce qui permet de régler les écarts.</summary>
    private async Task SumUpAsync(KiwibiDbContext db, DateTimeOffset now, CancellationToken stop) => logger.LogInformation(
        "Valeurs habituelles calculées pour {Measures} mesures ; {Unusual} sorties inhabituelles en 24 heures",
        await db.UsualRanges.IgnoreQueryFilters().Select(r => new { r.DeviceId, r.Metric }).Distinct().CountAsync(stop),
        await db.UnusualValues.IgnoreQueryFilters().CountAsync(u => u.Since >= now.AddDays(-1), stop));

    /// <summary>
    /// La zone de chaque heure du jour, ses deux voisines comprises : sans marche d'une heure à l'autre. En heure UTC : au
    /// changement d'heure, un chauffage réglé sur la montre s'en écarte d'une heure pendant quelques semaines.
    /// </summary>
    private static async Task ComputeAsync(KiwibiDbContext db, Guid account, DateTimeOffset now, CancellationToken stop)
    {
        // Toutes les mesures du compte, corbeille comprise : une carte restaurée retrouve sa zone.
        var measured = await db.LatestValues.IgnoreQueryFilters().Where(l => l.AccountId == account).Select(l => new { l.DeviceId, l.Metric }).ToListAsync(stop);
        var followed = measured.Where(m => UsualValues.Margin(m.Metric) is not null).ToList();
        string[] devices = [.. followed.Select(m => m.DeviceId)], metrics = [.. followed.Select(m => m.Metric)];
        var from = now - UsualValues.Past;

        db.Database.SetCommandTimeout(Patience);
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        await db.UsualRanges.IgnoreQueryFilters().Where(r => r.AccountId == account).ExecuteDeleteAsync(stop);
        // Une valeur par tranche de dix minutes : une carte bavarde ne pèse pas plus qu'une autre. Les heures voisines
        // élargissent la zone, sans compter comme des jours de mesure de cette heure-là.
        await db.Database.ExecuteSqlAsync($"""
            WITH slots AS (
                SELECT m."DeviceId", m."Metric", date_bin({Slot}, m."At", TIMESTAMPTZ '2025-01-01 00:00:00Z') AT TIME ZONE 'UTC' AS "Slot", avg(m."Value") AS "Value"
                FROM unnest({devices}, {metrics}) AS f("DeviceId", "Metric")
                JOIN "Measurements" m ON m."DeviceId" = f."DeviceId" AND m."Metric" = f."Metric"
                WHERE m."AccountId" = {account} AND m."At" >= {from} AND m."At" < {now}
                GROUP BY 1, 2, 3
            ), near AS (
                SELECT "DeviceId", "Metric", (extract(hour FROM "Slot")::int + d + 24) % 24 AS "Hour", CASE WHEN d = 0 THEN "Slot"::date END AS "Day", "Value"
                FROM slots CROSS JOIN generate_series(-1, 1) AS d
            )
            INSERT INTO "UsualRanges" ("AccountId", "DeviceId", "Metric", "Hour", "Low", "High", "ComputedAt")
            SELECT {account}, "DeviceId", "Metric", "Hour",
                   percentile_cont({UsualValues.Rare}) WITHIN GROUP (ORDER BY "Value"), percentile_cont({1 - UsualValues.Rare}) WITHIN GROUP (ORDER BY "Value"), {now}
            FROM near GROUP BY "DeviceId", "Metric", "Hour" HAVING count(DISTINCT "Day") >= {UsualValues.MinDays}
            """, stop);
        await transaction.CommitAsync(stop);
    }

    private sealed record Hour(string DeviceId, string Metric, double Lowest, double Highest, double Latest, DateTimeOffset FirstAt, DateTimeOffset LastAt);

    private static async Task WatchAsync(KiwibiDbContext db, DateTimeOffset now, CancellationToken stop)
    {
        var ranges = await db.UsualRanges.AsNoTracking().Where(r => r.Hour == now.UtcDateTime.Hour).ToListAsync(stop);
        var open = await db.UnusualValues.Where(u => u.EndedAt == null).ToListAsync(stop);
        if (ranges.Count == 0 && open.Count == 0) return;
        string[] devices = [.. ranges.Select(r => r.DeviceId)], metrics = [.. ranges.Select(r => r.Metric)];
        var from = now - UsualValues.Lasting;
        var hours = (await db.Database.SqlQuery<Hour>($"""
            SELECT m."DeviceId", m."Metric", min(m."Value") AS "Lowest", max(m."Value") AS "Highest", (array_agg(m."Value" ORDER BY m."At" DESC))[1] AS "Latest",
                   min(m."At") AS "FirstAt", max(m."At") AS "LastAt"
            FROM unnest({devices}, {metrics}) AS f("DeviceId", "Metric")
            JOIN "Measurements" m ON m."DeviceId" = f."DeviceId" AND m."Metric" = f."Metric"
            WHERE m."At" >= {from} AND m."At" <= {now}
            GROUP BY 1, 2
            """).ToListAsync(stop)).ToDictionary(h => (h.DeviceId, h.Metric));

        foreach (var range in ranges)
        {
            var key = (range.DeviceId, range.Metric);
            var one = open.Find(u => (u.DeviceId, u.Metric) == key);
            if (!hours.TryGetValue(key, out var hour) || now - hour.LastAt > UsualValues.Silence) continue;
            if (one is not null)
            {
                if (UsualValues.Stays(one.Side, hour.Latest, range.Low, range.High)) (one.Value, one.Low, one.High) = (hour.Latest, range.Low, range.High);
                else one.EndedAt = now;
                open.Remove(one);
            }
            // Des mesures de toute l'heure : une carte qui vient de revenir n'a encore rien prouvé.
            else if (hour.FirstAt - from <= UsualValues.Silence
                && UsualValues.Leaves(hour.Lowest, hour.Highest, range.Low, range.High, UsualValues.Margin(range.Metric)!.Value) is { } side)
                db.UnusualValues.Add(new UnusualValue { DeviceId = range.DeviceId, Metric = range.Metric, Side = side, Since = from, Value = hour.Latest, Low = range.Low, High = range.High });
        }
        // Plus de mesures, ou plus de zone : on ne sait plus.
        foreach (var lost in open) lost.EndedAt = now;
        await db.SaveChangesAsync(stop);
    }
}

/// <summary>Entre quelles valeurs une mesure se tient d'ordinaire, pour chaque heure du jour (UTC). Une heure absente : on ne sait pas.</summary>
public sealed record UsualRangeView(int Hour, double Low, double High);

public sealed record GetUsualRanges(string DeviceId, string Metric);

public sealed class GetUsualRangesHandler(KiwibiDbContext db) : IQueryHandler<GetUsualRanges, List<UsualRangeView>>
{
    public Task<List<UsualRangeView>> HandleAsync(GetUsualRanges query, CancellationToken stop) =>
        db.UsualRanges.Where(r => r.DeviceId == query.DeviceId && r.Metric == query.Metric).OrderBy(r => r.Hour)
            .Select(r => new UsualRangeView(r.Hour, r.Low, r.High)).ToListAsync(stop);
}
