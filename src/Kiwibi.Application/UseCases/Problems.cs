using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;

namespace Kiwibi.Application;

/// <summary>Ce qui mérite l'attention : coupures, commandes sans succès et alertes du catalogue, depuis 24 heures.</summary>
public sealed class Problems(TimeProvider clock, CatalogCache catalogs)
{
    private static readonly EventType[] Types = [EventType.Offline, EventType.CommandFailed, EventType.CommandExpired];

    public async Task<IQueryable<DeviceEvent>> AmongAsync(IQueryable<DeviceEvent> events, CancellationToken stop)
    {
        var alerts = (await catalogs.GetAsync(stop)).Signals.Where(s => s.Alert).Select(s => s.Code).ToArray();
        var yesterday = clock.GetUtcNow().AddDays(-1);
        return events.Where(e => e.At >= yesterday
            && (Types.Contains(e.Type) || (e.Signal != null && alerts.Contains(e.Signal))));
    }
}
