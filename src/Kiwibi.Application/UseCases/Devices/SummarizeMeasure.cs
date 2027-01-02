using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Devices;

/// <param name="Average">Moyenne dans le temps : une valeur compte autant qu'elle a duré.</param>
/// <param name="CoveredMinutes">Le temps réellement mesuré : les silences de la carte n'en font pas partie.</param>
/// <param name="BeyondMinutes">Parmi lui, le temps passé au-delà du seuil. Null sans seuil.</param>
/// <param name="LongestGapMinutes">Le plus long silence entre deux mesures. Null s'il n'y en a pas eu d'anormal.</param>
public sealed record MeasureSummary(
    int Count, double Min, DateTimeOffset MinAt, double Max, DateTimeOffset MaxAt, double Average,
    DateTimeOffset FirstAt, DateTimeOffset LastAt, double CoveredMinutes, double? BeyondMinutes, double? LongestGapMinutes);

/// <summary>Une grandeur sur une période, en quelques nombres.</summary>
/// <param name="Above">Vrai : le temps passé au-dessus du seuil ; faux : au-dessous.</param>
public sealed record SummarizeMeasure(
    string DeviceId, string Metric, DateTimeOffset From, DateTimeOffset To, double? Threshold = null, bool Above = true);

/// <summary>Rend null s'il n'y a aucune mesure sur cette période.</summary>
public sealed class SummarizeMeasureHandler(KiwibiDbContext db, CurrentAccount account, TimeProvider clock)
    : IQueryHandler<SummarizeMeasure, MeasureSummary?>
{
    private sealed record Row(
        int Count, double? Min, DateTimeOffset? MinAt, double? Max, DateTimeOffset? MaxAt, double? Average,
        DateTimeOffset? FirstAt, DateTimeOffset? LastAt, double Covered, double Beyond, double? Gap);

    public async Task<MeasureSummary?> HandleAsync(SummarizeMeasure query, CancellationToken stop)
    {
        // Comme pour les courbes : le filtre automatique ne s'applique pas à du SQL écrit à la main.
        if (!await db.Devices.AnyAsync(d => d.Id == query.DeviceId, stop)) return null;
        var now = clock.GetUtcNow();
        var end = query.To < now ? query.To : now;
        var (threshold, above) = (query.Threshold ?? 0, query.Above);
        // Une valeur vaut jusqu'à la suivante, mais pas au-delà d'un silence : 10 minutes, ou trois fois le rythme
        // habituel de la carte si elle est plus lente.
        var row = await db.Database.SqlQuery<Row>($"""
            WITH points AS (
                SELECT "At", "Value", coalesce("Low", "Value") AS "Low", coalesce("High", "Value") AS "High", lead("At") OVER (ORDER BY "At") AS "Next" FROM "Measurements"
                WHERE "AccountId" = {account.Id} AND "DeviceId" = {query.DeviceId} AND "Metric" = {query.Metric}
                  AND "At" >= {query.From} AND "At" < {end}
            ), pace AS (
                SELECT greatest(interval '10 minutes', 3 * percentile_cont(0.5) WITHIN GROUP (ORDER BY "Next" - "At")) AS "Silence" FROM points
            ), held AS (
                SELECT "At", "Value", "Low", "High",
                       extract(epoch FROM least(coalesce("Next", {end}) - "At", "Silence"))::float8 / 60 AS "Minutes",
                       CASE WHEN "Next" - "At" > "Silence" THEN extract(epoch FROM "Next" - "At")::float8 / 60 END AS "Gap"
                FROM points CROSS JOIN pace
            )
            SELECT count(*)::int AS "Count", min(coalesce("Low", "Value")) AS "Min", max(coalesce("High", "Value")) AS "Max",
                   (SELECT "At" FROM held ORDER BY "Low", "At" LIMIT 1) AS "MinAt",
                   (SELECT "At" FROM held ORDER BY "High" DESC, "At" LIMIT 1) AS "MaxAt",
                   coalesce(sum("Value" * "Minutes") / nullif(sum("Minutes"), 0), avg("Value")) AS "Average",
                   min("At") AS "FirstAt", max("At") AS "LastAt",
                   coalesce(sum("Minutes"), 0) AS "Covered",
                   coalesce(sum("Minutes") FILTER (WHERE CASE WHEN {above} THEN "Value" > {threshold} ELSE "Value" < {threshold} END), 0) AS "Beyond",
                   max("Gap") AS "Gap"
            FROM held
            """).SingleAsync(stop);
        return row.Count == 0 ? null : new MeasureSummary(
            row.Count, row.Min!.Value, row.MinAt!.Value, row.Max!.Value, row.MaxAt!.Value, row.Average!.Value,
            row.FirstAt!.Value, row.LastAt!.Value, row.Covered, query.Threshold is null ? null : row.Beyond, row.Gap);
    }
}
