using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Fleet;

/// <summary>
/// Les seuils de l'état du parc, gardés en mémoire. Relus seulement sur un signal de l'administration, qui les règle
/// (<see cref="FleetListener"/>), et après une coupure de l'écoute.
/// </summary>
public sealed class FleetCache(IServiceScopeFactory scopes)
{
    private readonly SemaphoreSlim _reading = new(1);
    private FleetThresholds? _kept;

    public async Task<FleetThresholds> GetAsync(CancellationToken stop)
    {
        if (_kept is { } kept) return kept;
        await _reading.WaitAsync(stop);
        try { return _kept ??= await ReadAsync(stop); }
        finally { _reading.Release(); }
    }

    public async Task ReloadAsync(CancellationToken stop)
    {
        await _reading.WaitAsync(stop);
        try { _kept = await ReadAsync(stop); }
        finally { _reading.Release(); }
    }

    private async Task<FleetThresholds> ReadAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var row = await db.FleetLimits.AsNoTracking().SingleOrDefaultAsync(f => f.Id == FleetLimits.Single, stop);
        return row?.ToThresholds() ?? FleetThresholds.Default;
    }
}

public sealed class FleetListener(DatabaseConnection connection, FleetCache cache, ILogger<FleetListener> logger)
    : DatabaseListener(connection, DatabaseSignals.Fleet, logger)
{
    protected override Task OnSignalAsync(string payload, CancellationToken stop) => cache.ReloadAsync(stop);

    protected override Task CatchUpAsync(CancellationToken stop) => cache.ReloadAsync(stop);
}

/// <summary>Une carte et son état. <paramref name="OnlineShare"/> va de 0 à 1.</summary>
/// <param name="Crashes">Redémarrages subis en 7 jours (plantage, programme bloqué, tension trop basse).</param>
/// <param name="LastRestart">La raison du dernier démarrage annoncé (« power_on », « crash »…), ou rien.</param>
/// <param name="Wifi">Le dernier signal Wi-Fi annoncé, en dBm.</param>
/// <param name="StartedAt">Le dernier démarrage, d'après la carte.</param>
public sealed record FleetDeviceView(
    string Id, string Name, Guid PlaceId, bool Online, DateTimeOffset? LastSeenAt, FleetState State, FleetReason[] Reasons,
    int CutsDay, int CutsWeek, double? OnlineShare, string? Version, string? NewestVersion, string? Sdk, double? Battery,
    int Crashes, string? LastRestart, int? Wifi, DateTimeOffset? StartedAt);

/// <param name="Devices">Les cartes reliées et déjà vues, des lieux de la personne : les pires d'abord.</param>
public sealed record FleetView(FleetThresholds Thresholds, string LatestSdk, FleetDeviceView[] Devices);

/// <summary>L'état des cartes que la personne voit, calculé sur les 7 derniers jours du journal.</summary>
public sealed class FleetReader(KiwibiDbContext db, FleetCache cache, TimeProvider clock)
{
    private sealed record ModelVersion(string Model, string Version);

    public async Task<FleetView> ReadAsync(string? deviceId, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var weekAgo = now - FleetHealth.Week;
        var dayAgo = now.AddDays(-1);
        var limits = await cache.GetAsync(stop);

        // La base ne rend que les appareils que cette personne peut voir.
        var devices = await db.Devices.AsNoTracking()
            .Where(d => d.ProtectedSecret != null && d.FirstSeenAt != null && (deviceId == null || d.Id == deviceId))
            .Select(d => new
            {
                d.Id, d.Name, d.PlaceId, d.Online, d.LastSeenAt, d.FirstSeenAt, d.Version, d.Sdk, d.Contract, d.WifiSignal, d.StartedAt,
                Battery = d.Latest.Where(l => l.Metric == "battery").Select(l => (double?)l.Value).FirstOrDefault(),
            })
            .ToListAsync(stop);
        var ids = devices.Select(d => d.Id).ToArray();
        var changes = (await db.Events.AsNoTracking()
                .Where(e => ids.Contains(e.DeviceId) && e.At >= weekAgo && (e.Type == EventType.Online || e.Type == EventType.Offline))
                .Select(e => new { e.DeviceId, e.At, e.Type })
                .ToListAsync(stop))
            .ToLookup(e => e.DeviceId, e => (e.At, Online: e.Type == EventType.Online));
        // Les démarrages annoncés par les cartes (SDK 0.9.0 et suivants), avec leur raison.
        var restarts = (await db.Events.AsNoTracking()
                .Where(e => ids.Contains(e.DeviceId) && e.At >= weekAgo && e.Type == EventType.Reported && e.Signal == Restarts.Event)
                .Select(e => new { e.DeviceId, e.At, e.Data })
                .ToListAsync(stop))
            .ToLookup(e => e.DeviceId, e => (e.At, Reason: e.Data.GetValueOrDefault(Restarts.Reason)));
        var newest = await NewestByModelAsync(stop);

        var views = devices.Select(d =>
        {
            var mine = changes[d.Id].OrderBy(c => c.At).ToList();
            var from = d.FirstSeenAt > weekAgo ? d.FirstSeenAt.Value : weekAgo;
            // Avant le premier passage de la période, la carte était dans l'état contraire ; sans passage, dans l'état actuel.
            bool? before = mine.Count > 0 ? !mine[0].Online : d.Online;
            var model = d.Contract?.Model;
            var started = restarts[d.Id].OrderBy(r => r.At).ToList();
            var facts = new FleetFacts(
                d.Online, d.LastSeenAt,
                mine.Count(c => !c.Online && c.At >= dayAgo), mine.Count(c => !c.Online),
                FleetHealth.OnlineShare(before, mine, from, now),
                d.Version, model is null ? null : newest.GetValueOrDefault(model), d.Sdk, d.Battery,
                started.Count(r => Restarts.IsCrash(r.Reason)), d.WifiSignal);
            var verdict = FleetHealth.Judge(facts, limits, now);
            return new FleetDeviceView(d.Id, d.Name, d.PlaceId, d.Online, d.LastSeenAt, verdict.State, verdict.Reasons,
                facts.CutsDay, facts.CutsWeek, facts.OnlineShare, d.Version, facts.NewestVersion, d.Sdk, d.Battery,
                facts.Crashes, started.LastOrDefault().Reason, d.WifiSignal, d.StartedAt);
        });
        return new FleetView(limits, FleetHealth.LatestSdk,
            [.. views.OrderByDescending(v => v.State).ThenByDescending(v => v.CutsWeek).ThenBy(v => v.Name)]);
    }

    /// <summary>
    /// La version la plus récente de chaque modèle, tous comptes confondus : seul le numéro sert, rien d'un autre compte
    /// n'est montré.
    /// </summary>
    private async Task<Dictionary<string, string>> NewestByModelAsync(CancellationToken stop)
    {
        var pairs = await db.Database.SqlQuery<ModelVersion>($"""
            SELECT DISTINCT "Contract" ->> 'model' AS "Model", "Version"
            FROM "Devices"
            WHERE "DeletedAt" IS NULL AND "Version" IS NOT NULL AND "Contract" ->> 'model' IS NOT NULL
            """).ToListAsync(stop);
        return pairs.GroupBy(p => p.Model)
            .Select(g => (g.Key, Newest: Versions.Newest(g.Select(p => p.Version))))
            .Where(g => g.Newest is not null)
            .ToDictionary(g => g.Key, g => g.Newest!);
    }
}

/// <summary>L'état du parc, ou d'une seule carte (<paramref name="Device"/>).</summary>
public sealed record GetFleet(string? Device = null);

public sealed class GetFleetHandler(FleetReader reader) : IQueryHandler<GetFleet, FleetView>
{
    public Task<FleetView> HandleAsync(GetFleet query, CancellationToken stop) => reader.ReadAsync(query.Device, stop);
}
