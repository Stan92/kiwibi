using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Catalogs;

/// <summary>Ce que chaque appareil peut annoncer : pour ne proposer, à surveiller, que ce qui a un sens.</summary>
public sealed record GetDeviceReports;

/// <param name="PlaceId">Son lieu : une règle sur tout un lieu prend ce qu'annoncent ses appareils.</param>
/// <param name="Signals">
/// Les codes de mesure et d'événement : ceux que décrit sa carte, les mesures qu'il a envoyées et les événements reçus
/// depuis <see cref="GetDeviceReportsHandler.LookBack"/>. Une mesure garde sa suite (« temperature.outside »).
/// </param>
/// <param name="RoomId">Sa pièce, pour une règle qui ne vaut que pour elle.</param>
public sealed record DeviceReports(Guid PlaceId, string[] Signals, Guid? RoomId = null);

public sealed class GetDeviceReportsHandler(KiwibiDbContext db, TimeProvider clock) : IQueryHandler<GetDeviceReports, Dictionary<string, DeviceReports>>
{
    /// <summary>Un événement plus ancien ne compte plus : la carte a pu changer de programme depuis.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(90);

    public async Task<Dictionary<string, DeviceReports>> HandleAsync(GetDeviceReports query, CancellationToken stop)
    {
        var since = clock.GetUtcNow() - LookBack;
        // La base ne montre ici que les appareils que cette personne peut voir.
        var devices = await db.Devices.AsNoTracking()
            .Select(d => new { d.Id, d.PlaceId, d.RoomId, d.Contract, Metrics = d.Latest.Select(l => l.Metric).ToList() }).ToListAsync(stop);
        var received = (await db.Events.AsNoTracking().Where(e => e.Type == EventType.Reported && e.Signal != null && e.At >= since)
            .Select(e => new { e.DeviceId, e.Signal }).Distinct().ToListAsync(stop)).ToLookup(e => e.DeviceId, e => e.Signal!);
        return devices.ToDictionary(d => d.Id, d => new DeviceReports(d.PlaceId,
        [
            .. (d.Contract?.Signals.Select(s => s.Code) ?? []).Concat(d.Metrics).Concat(received[d.Id]).Distinct().Order(StringComparer.Ordinal),
        ], d.RoomId));
    }
}
