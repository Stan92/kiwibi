using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>
/// L'historique garde une ligne par minute au plus : certains capteurs envoient une mesure par seconde. Les suivantes de
/// la même minute ne se perdent pas pour autant : la ligne retient la plus basse et la plus haute.
/// </summary>
internal sealed class MinuteRows
{
    private readonly Dictionary<(string Device, string Metric, long Minute), Measurement> _rows = [];

    /// <summary>Les lignes déjà écrites pour ces minutes : un paquet peut en commencer une au milieu, et une mesure arriver en retard.</summary>
    public static async Task<MinuteRows> LoadAsync(KiwibiDbContext db, string[] devices, IEnumerable<DateTimeOffset> times, CancellationToken stop)
    {
        var rows = new MinuteRows();
        DateTimeOffset[] starts = [.. times.Select(Minute).Distinct().Order().Select(m => DateTimeOffset.FromUnixTimeSeconds(m * 60))];
        if (starts.Length == 0) return rows;
        var (from, to) = (starts[0], starts[^1].AddMinutes(1));
        foreach (var row in await db.Measurements.Where(m => devices.Contains(m.DeviceId) && m.At >= from && m.At < to && starts.Any(s => m.At >= s && m.At < s.AddMinutes(1)))
                     .OrderBy(m => m.At).ToListAsync(stop))
            rows._rows[(row.DeviceId, row.Metric, Minute(row.At))] = row;
        return rows;
    }

    public void Add(KiwibiDbContext db, string device, string metric, double value, SensorMessage message, DateTimeOffset at)
    {
        if (_rows.TryGetValue((device, metric, Minute(at)), out var row))
        {
            row.Widen(value);
            return;
        }
        _rows[(device, metric, Minute(at))] = row = new Measurement
        {
            DeviceId = device, MessageId = message.Id.ToString("N"), Metric = metric, Value = value, At = at, ReceivedAt = message.At,
        };
        db.Measurements.Add(row);
    }

    private static long Minute(DateTimeOffset at) => at.ToUnixTimeSeconds() / 60;
}
