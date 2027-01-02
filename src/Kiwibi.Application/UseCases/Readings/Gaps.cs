using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Readings;

/// <param name="Ongoing">Il dure encore : des mesures peuvent arriver en retard.</param>
public sealed record GapView(DateTimeOffset Since, DateTimeOffset Until, bool Ongoing, GapCause Cause);

/// <param name="Judged">Faux : trop peu de mesures pour connaître son rythme, rien n'est dit de ce qui manque.</param>
/// <param name="EverySeconds">Le temps habituel entre deux mesures gardées.</param>
/// <param name="Readings">Les mesures gardées sur la durée.</param>
/// <param name="Late">Les envois arrivés après coup.</param>
/// <param name="Skipped">Les messages écartés : il en envoyait trop.</param>
/// <param name="Missing">Les minutes sans mesure, dans la durée demandée seulement.</param>
/// <param name="Arriving">Des mesures en retard arrivent encore.</param>
/// <param name="Lost">Les envois que son boîtier a dû jeter : sa mémoire était pleine.</param>
/// <param name="Count">Tous les trous ; seuls les plus récents sont détaillés.</param>
public sealed record GapsView(
    bool Judged, int? EverySeconds, int Readings, int Late, int Skipped, int Lost, int Missing, bool Arriving, int Count, List<GapView> Gaps)
{
    /// <summary>Combien de temps son boîtier garde ses mesures si Internet est coupé. Null : elle n'a pas de boîtier.</summary>
    public int? KeptSeconds { get; init; }
}

/// <summary>Ce qui manque à l'historique d'une grandeur, et pourquoi si Kiwibi le sait.</summary>
public sealed class GapFinder(KiwibiDbContext db, CurrentAccount account, TimeProvider clock)
{
    private const int MaxDetailed = 50;
    private static readonly TimeSpan RhythmReach = TimeSpan.FromDays(30);
    private static readonly TimeSpan StillArriving = TimeSpan.FromMinutes(2);

    private sealed record Rhythm(int Gaps, double? Usual, double? Common, double? Rare);
    private sealed record Hole(DateTimeOffset Since, DateTimeOffset Until);

    /// <summary>Null si cet appareil n'est pas visible par la personne.</summary>
    public async Task<GapsView?> FindAsync(string id, string metric, DateTimeOffset from, DateTimeOffset to, CancellationToken stop, int detailed = MaxDetailed)
    {
        // Le filtre automatique ne s'applique pas au SQL écrit à la main : cette lecture vérifie le lieu, et le compte est dans chaque requête.
        if (await db.Devices.Where(d => d.Id == id).Select(d => new { d.Bought, d.Online }).SingleOrDefaultAsync(stop) is not { } device) return null;
        var now = clock.GetUtcNow();
        if (to > now) to = now;
        (from, to) = (from.ToUniversalTime(), to.ToUniversalTime());

        var readings = await db.Measurements.CountAsync(m => m.DeviceId == id && m.Metric == metric && m.At >= from && m.At <= to, stop);
        var hours = await db.ReadingHours.AsNoTracking().Where(h => h.DeviceId == id && h.Hour >= from.AddHours(-1) && h.Hour <= to).ToListAsync(stop);
        var arriving = await db.LateReadings.AnyAsync(l => l.DeviceId == id && l.LastAt >= now - StillArriving, stop);

        var start = to - RhythmReach;
        var rhythm = await db.Database.SqlQuery<Rhythm>($"""
            WITH r AS (SELECT "At" FROM "Measurements"
                       WHERE "AccountId" = {account.Id} AND "DeviceId" = {id} AND "Metric" = {metric} AND "At" >= {start} AND "At" <= {to}
                       ORDER BY "At" DESC LIMIT 5000),
                 s AS (SELECT extract(epoch FROM "At" - lag("At") OVER (ORDER BY "At"))::float8 AS g FROM r)
            SELECT count(*)::int AS "Gaps", percentile_disc(0.5) WITHIN GROUP (ORDER BY g) AS "Usual",
                   percentile_disc(0.95) WITHIN GROUP (ORDER BY g) AS "Common", percentile_disc(0.99) WITHIN GROUP (ORDER BY g) AS "Rare"
            FROM s WHERE g > 0
            """).SingleAsync(stop);
        var (late, skipped, lost) = (hours.Sum(h => h.Late), hours.Sum(h => h.Skipped), hours.Sum(h => h.Lost));
        if (ReadingRhythm.Limit(rhythm.Gaps, rhythm.Common ?? 0, rhythm.Rare ?? 0) is not { } limit)
            return new GapsView(false, null, readings, late, skipped, lost, 0, arriving, 0, []);

        // De la dernière mesure d'avant jusqu'à la fin : un trou peut commencer avant la durée demandée, ou durer encore.
        // Avant la toute première mesure, rien ne manque.
        var holes = await db.Database.SqlQuery<Hole>($"""
            WITH r AS (
                (SELECT "At" FROM "Measurements" WHERE "AccountId" = {account.Id} AND "DeviceId" = {id} AND "Metric" = {metric} AND "At" < {from}
                 ORDER BY "At" DESC LIMIT 1)
                UNION ALL
                SELECT "At" FROM "Measurements" WHERE "AccountId" = {account.Id} AND "DeviceId" = {id} AND "Metric" = {metric} AND "At" >= {from} AND "At" <= {to}
                UNION ALL SELECT {to}),
                 s AS (SELECT lag("At") OVER (ORDER BY "At") AS "Since", "At" AS "Until" FROM r)
            SELECT "Since", "Until" FROM s WHERE "Until" - "Since" > {limit} ORDER BY "Since"
            """).ToListAsync(stop);
        var missing = (int)Math.Round(holes.Sum(h => (h.Until - (h.Since < from ? from : h.Since)).TotalMinutes));
        var causes = await CausesAsync(id, device.Bought, [.. holes.TakeLast(detailed)], hours, stop);
        var end = to.AddMilliseconds(-1);   // la base arrondit à la microseconde
        return new GapsView(true, (int)Math.Round(rhythm.Usual ?? 0), readings, late, skipped, lost, missing, arriving, holes.Count,
            [.. causes.Select(c => new GapView(c.Hole.Since, c.Hole.Until, c.Hole.Until >= end && now - to < TimeSpan.FromMinutes(1), c.Cause))]);
    }

    private async Task<List<(Hole Hole, GapCause Cause)>> CausesAsync(string id, bool bought, List<Hole> holes, List<ReadingHour> hours, CancellationToken stop)
    {
        if (holes.Count == 0) return [];
        var (first, last) = (holes[0].Since, holes[^1].Until);
        var outages = (await db.Outages.AsNoTracking().Where(o => o.Since <= last && (o.EndedAt == null || o.EndedAt >= first)).ToListAsync(stop))
            .Where(o => o.Devices.Contains(id)).ToList();
        // Un capteur du commerce n'a pas de liaison permanente : « hors ligne » veut dire qu'il se tait, pas pourquoi.
        var connections = db.Events.Where(e => e.DeviceId == id && (e.Type == EventType.Online || e.Type == EventType.Offline) && e.At <= last);
        List<(DateTimeOffset At, EventType Type)> moves = [];
        if (!bought)
        {
            var before = await connections.Where(e => e.At < first).OrderByDescending(e => e.At).Select(e => new { e.At, e.Type }).FirstOrDefaultAsync(stop);
            moves = [.. (await connections.Where(e => e.At >= first).OrderBy(e => e.At).Select(e => new { e.At, e.Type }).ToListAsync(stop)).Select(e => (e.At, e.Type))];
            if (before is not null) moves.Insert(0, (before.At, before.Type));
        }

        return holes.ConvertAll(hole =>
        {
            var middle = hole.Since + (hole.Until - hole.Since) / 2;
            var inside = hours.FindAll(h => h.Hour > hole.Since.AddHours(-1) && h.Hour < hole.Until);
            if (inside.Exists(h => h.Skipped > 0)) return (hole, GapCause.TooMany);
            if (inside.Exists(h => h.Lost > 0)) return (hole, GapCause.BoxFull);
            if (outages.Find(o => o.Since <= middle && (o.EndedAt ?? DateTimeOffset.MaxValue) >= middle) is { } outage)
                return (hole, outage.Shared ? GapCause.Kiwibi : outage.Cause switch
                {
                    OutageCause.Power => GapCause.Power, OutageCause.Network => GapCause.Network, _ => GapCause.Place,
                });
            return (hole, moves.FindLast(m => m.At <= middle).Type == EventType.Offline ? GapCause.Offline : GapCause.Unknown);
        });
    }
}

/// <summary>Ce qui manque sur les dernières heures, pour les mêmes durées que la courbe.</summary>
public sealed record GetGaps(string DeviceId, string Metric, int Hours);

/// <summary>Rend null si la durée n'est pas prévue, ou si l'appareil n'est pas visible.</summary>
public sealed class GetGapsHandler(KiwibiDbContext db, CurrentAccount account, GapFinder finder, TimeProvider clock) : IQueryHandler<GetGaps, GapsView?>
{
    public async Task<GapsView?> HandleAsync(GetGaps query, CancellationToken stop)
    {
        if (new Devices.GetMeasurements(query.DeviceId, query.Metric, query.Hours).Step is null) return null;
        var now = clock.GetUtcNow();
        return await finder.FindAsync(query.DeviceId, query.Metric, now.AddHours(-query.Hours), now, stop) is { } found
            ? found with { KeptSeconds = await KeptAsync(query.DeviceId, stop) } : null;
    }

    private async Task<int?> KeptAsync(string id, CancellationToken stop)
    {
        if (await db.Machines.AsNoTracking().SingleOrDefaultAsync(m => m.DeviceId == id, stop) is not { BoxId: { } box } machine) return null;
        // Le boîtier est peut-être dans un lieu que cette personne ne voit pas ; rien d'autre n'est dit de lui.
        var state = await db.Devices.IgnoreQueryFilters().Where(d => d.AccountId == account.Id && d.Id == box).Select(d => d.State).SingleOrDefaultAsync(stop);
        return machine.Sheet.Every * (state is null ? MachineTalk.OldKept : Machines.MachineBoxes.Keeps(state));
    }
}
