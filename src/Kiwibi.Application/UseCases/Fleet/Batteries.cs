using System.Collections.Concurrent;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Fleet;

/// <summary>Les prévisions déjà calculées : 60 jours de niveaux à relire, pour une estimation qui bouge lentement.</summary>
public sealed class BatteryCache
{
    internal static readonly TimeSpan Kept = TimeSpan.FromMinutes(5);
    internal ConcurrentDictionary<string, (DateTimeOffset At, BatteryForecast? Forecast)> Recent { get; } = [];

    public void Forget() => Recent.Clear();
}

/// <summary>Quand une batterie sera vide, d'après la dernière décharge complète de la même carte (<see cref="BatteryForecast"/>).</summary>
public sealed class BatteryReader(KiwibiDbContext db, BatteryCache cache)
{
    public const string Metric = "battery";

    private sealed record Level(string DeviceId, DateTimeOffset At, double Value);

    /// <param name="devices">Des appareils que la personne peut voir : rien n'est vérifié ici.</param>
    /// <returns>Seulement ceux dont le niveau est encore connu.</returns>
    public async Task<Dictionary<string, BatteryForecast>> ReadAsync(IReadOnlyCollection<string> devices, DateTimeOffset now, CancellationToken stop)
    {
        string[] stale = [.. devices.Distinct().Where(d => !cache.Recent.TryGetValue(d, out var kept) || (now - kept.At).Duration() >= BatteryCache.Kept)];
        if (stale.Length > 0)
        {
            var from = now - BatteryForecast.Memory;
            // Au quart d'heure : assez fin pour prévoir, et le bruit d'une mesure isolée s'efface.
            var levels = (await db.Database.SqlQuery<Level>($"""
                SELECT "DeviceId", to_timestamp(avg(extract(epoch FROM "At"))) AS "At", avg("Value") AS "Value"
                FROM "Measurements"
                WHERE "DeviceId" = ANY ({stale}) AND "Metric" = {Metric} AND "At" >= {from} AND "At" <= {now}
                GROUP BY "DeviceId", date_bin('15 minutes', "At", '2026-01-01+00')
                """).ToListAsync(stop)).ToLookup(l => l.DeviceId);
            foreach (var device in stale)
                cache.Recent[device] = (now, BatteryForecast.Of([.. levels[device].OrderBy(l => l.At).Select(l => (l.At, l.Value))], now));
        }
        return devices.Distinct().Select(d => (Id: d, cache.Recent[d].Forecast)).Where(d => d.Forecast is not null).ToDictionary(d => d.Id, d => d.Forecast!);
    }
}

public sealed record LevelView(DateTimeOffset At, double Level);

/// <param name="Hours">Dans combien d'heures elle sera vide. Seulement quand elle se vide.</param>
/// <param name="LearnedAt">La fin de la décharge complète qui sert de modèle.</param>
public sealed record BatteryView(BatteryOutlook Outlook, double? Hours, DateTimeOffset? LearnedAt, LevelView[] Ahead)
{
    internal static BatteryView Of(BatteryForecast f) =>
        new(f.Outlook, f.Left?.TotalHours, f.LearnedAt, [.. (f.Ahead ?? []).Select(p => new LevelView(p.At, p.Level))]);
}

/// <summary>Null : pas de batterie, ou son niveau n'est plus connu.</summary>
public sealed record GetBattery(string DeviceId);

public sealed class GetBatteryHandler(KiwibiDbContext db, BatteryReader batteries, TimeProvider clock) : IQueryHandler<GetBattery, BatteryView?>
{
    public async Task<BatteryView?> HandleAsync(GetBattery query, CancellationToken stop)
    {
        // Hors ligne, le dernier niveau ne dit plus où elle en est.
        if (!await db.Devices.AnyAsync(d => d.Id == query.DeviceId && d.Online, stop)) return null;
        var found = await batteries.ReadAsync([query.DeviceId], clock.GetUtcNow(), stop);
        return found.TryGetValue(query.DeviceId, out var forecast) ? BatteryView.Of(forecast) : null;
    }
}
