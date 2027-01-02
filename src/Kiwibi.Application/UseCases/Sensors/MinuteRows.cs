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
    private readonly Dictionary<(string Device, string Metric), Measurement> _last = [];

    /// <summary>Un paquet peut commencer au milieu d'une minute : les lignes déjà écrites pour elle.</summary>
    public static async Task<MinuteRows> LoadAsync(KiwibiDbContext db, string[] devices, DateTimeOffset first, CancellationToken stop)
    {
        var rows = new MinuteRows();
        var from = DateTimeOffset.FromUnixTimeSeconds(Minute(first) * 60);
        var to = from.AddMinutes(1);
        foreach (var row in await db.Measurements.Where(m => devices.Contains(m.DeviceId) && m.At >= from && m.At < to).OrderBy(m => m.At).ToListAsync(stop))
            rows._last[(row.DeviceId, row.Metric)] = row;
        return rows;
    }

    public void Add(KiwibiDbContext db, string device, string metric, double value, SensorMessage message)
    {
        if (_last.TryGetValue((device, metric), out var row) && Minute(row.At) == Minute(message.At))
        {
            row.Widen(value);
            return;
        }
        _last[(device, metric)] = row = new Measurement
        {
            DeviceId = device, MessageId = message.Id.ToString("N"), Metric = metric, Value = value, At = message.At, ReceivedAt = message.At,
        };
        db.Measurements.Add(row);
    }

    private static long Minute(DateTimeOffset at) => at.ToUnixTimeSeconds() / 60;
}
