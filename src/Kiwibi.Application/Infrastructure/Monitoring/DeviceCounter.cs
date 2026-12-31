using System.Diagnostics.Metrics;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Monitoring;

/// <summary>Compte les appareils de tous les comptes, pour la surveillance.</summary>
public sealed class DeviceCounter(KiwibiMetrics metrics, IServiceScopeFactory scopes, ILogger<DeviceCounter> logger)
    : PeriodicService(TimeSpan.FromSeconds(15), "Appareils non comptés", logger)
{
    private volatile Measurement<int>[] _counts = [];

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        metrics.WatchDevices(() => _counts);
        return base.ExecuteAsync(stoppingToken);
    }

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        try { _counts = await CountAsync(stop); }
        catch
        {
            _counts = [];   // mieux vaut un trou dans la courbe qu'un ancien chiffre
            throw;
        }
    }

    private async Task<Measurement<int>[]> CountAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var groups = await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Devices.IgnoreQueryFilters()
            .Where(d => d.DeletedAt == null)
            .GroupBy(d => new { d.Online, Seen = d.LastSeenAt != null })
            .Select(g => new { g.Key.Online, g.Key.Seen, Count = g.Count() }).ToListAsync(stop);
        return
        [
            Of("online", groups.Where(g => g.Online).Sum(g => g.Count)),
            Of("offline", groups.Where(g => !g.Online && g.Seen).Sum(g => g.Count)),
            Of("never_seen", groups.Where(g => !g.Online && !g.Seen).Sum(g => g.Count)),
        ];
    }

    private static Measurement<int> Of(string state, int count) => new(count, new KeyValuePair<string, object?>("state", state));
}
