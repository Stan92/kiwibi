using Kiwibi.Core.Catalog;

namespace Kiwibi.Core.Schedules;

/// <summary>Une fois d'une programmation, à venir ou passée, telle que le calendrier la compare aux autres.</summary>
public sealed record CalendarSlot(Guid Schedule, string Device, string Type, IReadOnlyDictionary<string, string> Data, DateTimeOffset At);

/// <summary>Les règles du calendrier des programmations.</summary>
public static class ScheduleCalendarRules
{
    /// <summary>Une vue mois : six semaines, et un jour de marge pour les fuseaux.</summary>
    public static readonly TimeSpan MaxSpan = TimeSpan.FromDays(43);

    /// <summary>La période demandée, ou pourquoi elle est refusée.</summary>
    public static Text? Check(DateTimeOffset from, DateTimeOffset to) =>
        to <= from ? T("La fin de la période doit venir après son début.")
        : to - from > MaxSpan ? T("Le calendrier se lit six semaines au plus à la fois.")
        : null;

    /// <summary>Les fois de cette programmation dans la période, à partir de <paramref name="after"/> (exclu).</summary>
    public static IEnumerable<DateTimeOffset> Between(Timetable timetable, TimeZoneInfo zone, DateTimeOffset after, DateTimeOffset to)
    {
        while (timetable.Next(after, zone) is { } next && next < to)
        {
            yield return next;
            after = next;
        }
    }

    /// <summary>Vrai si <paramref name="at"/> est bien l'une des fois de cette programmation.</summary>
    public static bool IsOneOf(Timetable timetable, TimeZoneInfo zone, DateTimeOffset at) =>
        timetable.Next(at.AddTicks(-1), zone) == at;

    /// <summary>
    /// Deux commandes du même réglage du même appareil (et de la même ampoule, ou de toutes), dans la même minute, avec des valeurs différentes : chacune
    /// est marquée « en même temps que » la première autre qui la contredit.
    /// </summary>
    public static Dictionary<(Guid Schedule, DateTimeOffset At), Guid> Conflicts(IEnumerable<CalendarSlot> slots)
    {
        var found = new Dictionary<(Guid, DateTimeOffset), Guid>();
        foreach (var group in slots.GroupBy(s => (s.Device, s.Type, Minute: Minute(s.At))))
        {
            var list = group.ToList();
            foreach (var slot in list)
                if (list.FirstOrDefault(other => other.Schedule != slot.Schedule && SameTarget(other.Data, slot.Data) && !Same(other.Data, slot.Data)) is { } other)
                    found[(slot.Schedule, slot.At)] = other.Schedule;
        }
        return found;
    }

    private static DateTimeOffset Minute(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, TimeSpan.Zero);
    }

    /// <summary>« Toutes les ampoules » comprend chacune d'elles.</summary>
    private static bool SameTarget(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
    {
        var (one, other) = (a.GetValueOrDefault(Elements.DataKey), b.GetValueOrDefault(Elements.DataKey));
        return one == other || one == Elements.All || other == Elements.All;
    }

    /// <summary>Les mêmes valeurs, sans compter la cible.</summary>
    private static bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
    {
        static Dictionary<string, string> Values(IReadOnlyDictionary<string, string> data) =>
            data.Where(p => p.Key != Elements.DataKey).ToDictionary(p => p.Key, p => p.Value);
        var (first, second) = (Values(a), Values(b));
        return first.Count == second.Count && first.All(p => second.TryGetValue(p.Key, out var value) && value == p.Value);
    }
}
