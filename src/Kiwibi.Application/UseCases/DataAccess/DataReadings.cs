using Kiwibi.Application.Faults;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Readings;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.DataAccess;

/// <summary>Un appareil, pour un tableur. Les noms des champs ne changent jamais : des rapports en dépendent.</summary>
public sealed record DeviceRow(string DeviceId, string Device, string Place, string? Room, bool Online, DateTimeOffset? LastSeenAt);

/// <summary>Ce que lit un tableur ou un programme. La base ne rend que les lieux ouverts par sa clé ; rien de confidentiel.</summary>
public sealed class DataReader(KiwibiDbContext db, MeasureExporter measures, FaultLister faults, DataSession session, TimeProvider clock)
{
    public async IAsyncEnumerable<DeviceRow> DevicesAsync()
    {
        var found = db.Devices.AsNoTracking().OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new DeviceRow(
            d.Id, d.Name, db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).First(),
            db.Rooms.Where(r => r.Id == d.RoomId).Select(r => r.Name).FirstOrDefault(), d.Online, d.LastSeenAt)).AsAsyncEnumerable();
        await foreach (var device in found)
            yield return device with { LastSeenAt = device.LastSeenAt is { } seen ? TimeZoneInfo.ConvertTime(seen, session.Zone) : null };
    }

    public async Task<Result<IAsyncEnumerable<MeasureRow>>> MeasuresAsync(
        string[] devices, string[] codes, int? days, string? from, string? to, DataDetail detail, string? zone, CancellationToken stop)
    {
        if (ZoneOf(zone) is not { } local) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var (period, error) = DataQuery.Period(days, from, to, detail, clock.GetUtcNow(), local);
        return error is not null ? Error.Invalid(error)
            : await measures.OpenAsync(devices, codes, period, local, detail switch
            {
                DataDetail.Minute => ExportDetail.All, DataDetail.Day => ExportDetail.Daily, _ => ExportDetail.Hourly,
            }, session.Language, DataQuery.MaxRows, stop);
    }

    public Result<IAsyncEnumerable<FaultRow>> Faults(string? device, int? days, string? from, string? to, string? zone, CancellationToken stop)
    {
        if (ZoneOf(zone) is not { } local) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var (span, error) = DataQuery.Period(days, from, to, DataDetail.Hour, clock.GetUtcNow(), local);
        if (error is not null) return Error.Invalid(error);
        var filter = new FaultFilter(device, Period: new(span.From.ToUniversalTime(), span.To.ToUniversalTime()), Outside: true);
        return new(faults.RowsAsync(filter, local, session.Language, stop), null);
    }

    private TimeZoneInfo? ZoneOf(string? asked) =>
        asked is null ? session.Zone : TimeZoneInfo.TryFindSystemTimeZoneById(asked, out var zone) ? zone : null;
}
