using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>Ce que la mesure a déjà fait chez soi : de quoi choisir un chiffre sans le deviner.</summary>
/// <param name="Largest">Le plus grand mouvement dans ce sens, sur la durée demandée.</param>
/// <param name="DeviceName">L'appareil qui l'a fait, quand la règle en regarde plusieurs.</param>
/// <param name="Times">Combien de fois la règle aurait prévenu. Null sans seuil.</param>
/// <param name="Days">Le nombre de jours de mesures relus : 7 au plus.</param>
public sealed record RecentChangesView(double Largest, string? DeviceName, int? Times, int Days);

/// <summary>Null : moins d'un jour de mesures, il n'y a rien à en dire.</summary>
public sealed record GetRecentChanges(
    string? DeviceId, Guid? PlaceId, Guid? RoomId, string Signal, Comparison Comparison, int Minutes, double? Threshold);

public sealed class GetRecentChangesHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
    : IQueryHandler<GetRecentChanges, RecentChangesView?>
{
    private const int Days = 7;
    /// <summary>La durée est découpée en autant de pas : relire chaque mesure coûterait trop, et ne dirait pas mieux.</summary>
    private const int Steps = 12;

    private sealed record Row(string DeviceId, double Largest, int Times, DateTimeOffset FirstAt);

    public async Task<RecentChangesView?> HandleAsync(GetRecentChanges query, CancellationToken stop)
    {
        if (query.Minutes is < Variations.Shortest or > Variations.Longest) return null;
        // Le filtre automatique ne s'applique pas à du SQL écrit à la main : seuls les appareils visibles sont nommés.
        var devices = await db.Devices.Where(d => query.DeviceId != null ? d.Id == query.DeviceId
                : d.PlaceId == query.PlaceId && (query.RoomId == null || d.RoomId == query.RoomId))
            .ToDictionaryAsync(d => d.Id, d => d.Name, stop);
        if (devices.Count == 0) return null;
        var now = clock.GetUtcNow();
        var (ids, from, sign) = (devices.Keys.ToArray(), now.AddDays(-Days), query.Comparison == Comparison.Above ? 1d : -1d);
        var (span, step) = (TimeSpan.FromMinutes(query.Minutes), TimeSpan.FromMinutes(query.Minutes / (double)Steps));
        var (inner, limit) = (query.Signal + ".", query.Threshold ?? double.MaxValue);
        // Pour une mesure qui descend, tout est lu à l'envers : descendre de 3, c'est monter de 3.
        var rows = await db.Database.SqlQuery<Row>($"""
            WITH steps AS (
                SELECT "DeviceId", "Metric", date_bin({step}, "At", {from}) AS "Step", min({sign} * "Value") AS "Low", max({sign} * "Value") AS "High"
                FROM "Measurements"
                WHERE "AccountId" = {current.Id} AND "DeviceId" = ANY({ids}) AND "At" >= {from} AND "At" < {now}
                  AND ("Metric" = {query.Signal} OR starts_with("Metric", {inner}))
                GROUP BY 1, 2, 3
            ), moves AS (
                SELECT "DeviceId", "Metric", "Step",
                       greatest(0, "High" - min("Low") OVER (PARTITION BY "DeviceId", "Metric" ORDER BY "Step"
                           RANGE BETWEEN {span}::interval PRECEDING AND {step}::interval PRECEDING)) AS "Size"
                FROM steps
            ), marked AS (
                SELECT *, "Size" >= {limit} AND lag("Size", 1, 0) OVER (PARTITION BY "DeviceId", "Metric" ORDER BY "Step") < {limit} AS "Starts" FROM moves
            )
            SELECT "DeviceId", coalesce(max("Size"), 0)::float8 AS "Largest", (count(*) FILTER (WHERE "Starts"))::int AS "Times", min("Step") AS "FirstAt"
            FROM marked GROUP BY "DeviceId"
            """).ToListAsync(stop);
        rows.RemoveAll(r => now - r.FirstAt < TimeSpan.FromDays(1));
        if (rows.Count == 0) return null;
        var largest = rows.MaxBy(r => r.Largest)!;
        return new RecentChangesView(largest.Largest, query.DeviceId is null && rows.Count > 1 ? devices[largest.DeviceId] : null,
            query.Threshold is null ? null : rows.Sum(r => r.Times), Math.Min(Days, (int)Math.Round((now - rows.Min(r => r.FirstAt)).TotalDays)));
    }
}
