using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>Les coupures de plusieurs appareils d'un compte : ouvertes, suivies, puis fermées quand tout est revenu.</summary>
internal static class OutageFollower
{
    /// <summary>Une coupure plus ancienne que cela est déjà connue, ou ne l'a jamais été : le serveur était arrêté.</summary>
    private static readonly TimeSpan Lookback = TimeSpan.FromMinutes(10);

    /// <summary>Un appareil revenu depuis ce temps, quand la plupart se taisent encore, a quitté la coupure : s'il retombe, on le dira.</summary>
    private static readonly TimeSpan Away = TimeSpan.FromHours(1);

    /// <param name="Active">Celles qui durent, ou qui viennent de finir à ce passage.</param>
    /// <param name="FallenAt">Quand chaque appareil muet depuis peu a cessé de répondre.</param>
    internal sealed record Followed(List<Outage> Active, Dictionary<string, DateTimeOffset> FallenAt);

    /// <summary>Combien de comptes ont perdu plusieurs appareils en ce moment : à partir de deux, la cause est peut-être chez Kiwibi.</summary>
    public static async Task<bool> IsSharedAsync(KiwibiDbContext db, DateTimeOffset now, CancellationToken stop) =>
        await db.Events.IgnoreQueryFilters().Where(e => e.Type == EventType.Offline && e.At >= now - Outages.Spread)
            .GroupBy(e => e.AccountId).Where(g => g.Select(e => e.DeviceId).Distinct().Count() >= Outages.MinDevices).Take(2).CountAsync(stop) > 1;

    /// <param name="devices">Tous les appareils du compte : son lieu, et s'il répond.</param>
    public static async Task<Followed> FollowAsync(
        KiwibiDbContext db, IReadOnlyDictionary<string, (Guid Place, bool Online)> devices, bool shared, DateTimeOffset now, CancellationToken stop)
    {
        var active = await db.Outages.Where(o => o.EndedAt == null).ToListAsync(stop);
        // Le dernier départ de chacun, d'après le journal : le serveur qui perd sa liaison n'en écrit pas.
        var left = await db.Events.AsNoTracking().Where(e => e.Type == EventType.Offline && e.At >= now - Lookback)
            .GroupBy(e => e.DeviceId).Select(g => new { g.Key, At = g.Max(e => e.At) }).ToListAsync(stop);
        var ids = left.Select(l => l.Key).ToArray();
        var through = ids.Length == 0 ? [] : await db.ZigbeeThings.AsNoTracking().Where(t => t.DeviceId != null && ids.Contains(t.DeviceId))
            .ToDictionaryAsync(t => t.DeviceId!, t => t.HomeId, stop);
        if (ids.Length > 0)
            foreach (var relayed in await db.Sensors.AsNoTracking().Where(s => s.SourceId != null && ids.Contains(s.Id)).Select(s => new { s.Id, s.SourceId }).ToListAsync(stop))
                through[relayed.Id] = relayed.SourceId!;
        var fallen = left.Where(l => devices.TryGetValue(l.Key, out var d) && !d.Online)
            .Select(l => new Fallen(l.Key, devices[l.Key].Place, l.At, through.GetValueOrDefault(l.Key))).ToList();

        foreach (var outage in active)
        {
            foreach (var late in fallen.Where(f => f.PlaceId == outage.PlaceId && !outage.Devices.Contains(f.DeviceId)
                         && (f.At - outage.Since).Duration() <= Outages.Spread)) outage.Devices.Add(late.DeviceId);
            if (shared && now - outage.Since <= Outages.Spread) outage.Shared = true;
        }
        var known = active.SelectMany(o => o.Devices).ToHashSet();
        foreach (var together in Outages.Find(fallen.Where(f => !known.Contains(f.DeviceId))))
        {
            var place = together[0].PlaceId;
            var outage = new Outage
            {
                PlaceId = place, Since = together[0].At, Devices = [.. together.Select(f => f.DeviceId)], Shared = shared,
                Total = together.Count + devices.Values.Count(d => d.Place == place && d.Online),
            };
            db.Outages.Add(outage);
            active.Add(outage);
        }
        foreach (var outage in active) await TryEndAsync(db, outage, devices, now, stop);
        return new Followed(active, fallen.ToDictionary(f => f.DeviceId, f => f.At));
    }

    private static async Task TryEndAsync(
        KiwibiDbContext db, Outage outage, IReadOnlyDictionary<string, (Guid Place, bool Online)> devices, DateTimeOffset now, CancellationToken stop)
    {
        // Un appareil supprimé ou rangé dans un autre lieu n'est plus attendu.
        var expected = outage.Devices.Where(id => devices.TryGetValue(id, out var d) && d.Place == outage.PlaceId).ToList();
        var back = expected.Where(id => devices[id].Online).ToList();
        if (back.Count * 2 < expected.Count)
        {
            outage.BackAt = null;
            var recent = await db.Events.Where(e => back.Contains(e.DeviceId) && e.Type == EventType.Online && e.At >= now - Away)
                .Select(e => e.DeviceId).Distinct().ToListAsync(stop);
            if (back.Except(recent).ToList() is { Count: > 0 } gone) outage.Devices = [.. outage.Devices.Except(gone)];
            return;
        }
        outage.BackAt ??= now;
        if (now < outage.BackAt + (back.Count == expected.Count ? Outages.Settle : Outages.Lateness)) return;

        var since = await db.Events.AsNoTracking()
            .Where(e => back.Contains(e.DeviceId) && e.At >= outage.Since && (e.Type == EventType.Online || e.Signal == Restarts.Event))
            .Select(e => new { e.DeviceId, e.Type, e.At, e.Data }).ToListAsync(stop);
        outage.EndedAt = since.Where(e => e.Type == EventType.Online).Select(e => (DateTimeOffset?)e.At).Max() ?? now;
        outage.Devices = [.. outage.Devices.Where(id => !expected.Contains(id) || back.Contains(id))];
        if (!outage.Whole || back.Count < expected.Count) return;

        // Seules les cartes qui annoncent leurs démarrages peuvent dire qu'elles n'ont pas redémarré.
        var telling = await db.Events.Where(e => back.Contains(e.DeviceId) && e.Signal == Restarts.Event).Select(e => e.DeviceId).Distinct().ToListAsync(stop);
        outage.Cause = Outages.Cause([.. back.Select(id => since.Where(e => e.DeviceId == id && e.Type == EventType.Reported)
            .OrderBy(e => e.At).Select(e => e.Data.GetValueOrDefault(Restarts.Reason)).DefaultIfEmpty(telling.Contains(id) ? "" : null).First())]);
    }
}
