using System.Text.Json;

namespace Kiwibi.Core.Messages;

/// <param name="From">La première heure.</param>
/// <param name="Counts">Les envois jetés, heure après heure. Zéro : rien de perdu cette heure-là.</param>
public sealed record LostHours(DateTimeOffset From, int[] Counts);

/// <summary>
/// Ce qu'un boîtier a dû jeter pendant une coupure, dans « lost » de son état. Ce sont des totaux, répétés à chaque état
/// pendant 30 jours : les relire ne change rien, et un Kiwibi plus ancien ne les voit pas.
/// </summary>
public static class LostSends
{
    private const int MaxHours = DeviceMessages.MaxLostDays * 24 + 1;
    private const int MaxPerHour = 1_000_000;

    /// <summary>Null s'il n'a rien jeté.</summary>
    public static LostHours? Write(IReadOnlyDictionary<DateTimeOffset, int> lost)
    {
        if (lost.Count == 0) return null;
        var last = lost.Keys.Max();
        var from = lost.Keys.Where(h => h > last.AddHours(-MaxHours)).Min();
        return new(from, [.. Enumerable.Range(0, (int)(last - from).TotalHours + 1).Select(i => lost.GetValueOrDefault(from.AddHours(i)))]);
    }

    /// <summary>Ce qui est mal formé est laissé de côté.</summary>
    internal static Dictionary<DateTimeOffset, int> Read(JsonElement root)
    {
        if (!root.TryGetProperty("lost", out var lost) || lost.ValueKind != JsonValueKind.Object
            || !lost.TryGetProperty("from", out var start) || start.ValueKind != JsonValueKind.String || !start.TryGetDateTimeOffset(out var at)
            || !lost.TryGetProperty("counts", out var counts) || counts.ValueKind != JsonValueKind.Array || at.UtcDateTime is not { Year: > 2000 and < 9000 } utc) return [];
        var from = new DateTimeOffset(utc.Date.AddHours(utc.Hour), TimeSpan.Zero);
        return counts.EnumerateArray().Take(MaxHours)
            .Select((c, i) => (Hour: from.AddHours(i), Count: c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? Math.Clamp(n, 0, MaxPerHour) : 0))
            .Where(h => h.Count > 0).ToDictionary(h => h.Hour, h => h.Count);
    }
}
