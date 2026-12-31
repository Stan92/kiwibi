using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Les comptages des assistants : la base regroupe et compte, le modèle ne reçoit que les nombres. Commun à Kiwa et à
/// l'assistant de l'administration.
/// </summary>
public static class Counting
{
    public const int MaxGroups = 60;

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Le nom IANA du fuseau, que PostgreSQL comprend (« Europe/Paris »).</summary>
    public static string ZoneIdOf(TimeZoneInfo zone) =>
        zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";

    public static async Task<List<(TKey Key, int Count)>> GroupAsync<T, TKey>(
        IQueryable<T> rows, Expression<Func<T, TKey>> key, CancellationToken stop) =>
        [.. (await rows.GroupBy(key).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(stop)).Select(g => (g.Key, g.Count))];

    public static List<(string, int)> Named<TKey>(List<(TKey Key, int Count)> groups, Func<TKey, string>? name = null) =>
        [.. groups.GroupBy(g => name is null ? g.Key?.ToString() ?? "?" : name(g.Key)).Select(g => (g.Key, g.Sum(x => x.Count)))];

    public static List<(string, int)> Days(List<(DateTime Key, int Count)> groups) =>
        [.. groups.OrderBy(g => g.Key).Select(g => (g.Key.ToString("yyyy-MM-dd (dddd)", Culture), g.Count))];

    public static List<(string, int)> Months(List<((int Year, int Month) Key, int Count)> groups) =>
        [.. groups.OrderBy(g => g.Key).Select(g => (new DateTime(g.Key.Year, g.Key.Month, 1).ToString("yyyy-MM (MMMM)", Culture), g.Count))];

    public static List<(string, int)> Hours(List<(int Key, int Count)> groups) =>
        [.. groups.OrderBy(g => g.Key).Select(g => ($"{g.Key:00}:00-{g.Key:00}:59", g.Count))];

    public static List<(string, int)> Weekdays(List<(DayOfWeek Key, int Count)> groups) =>
        [.. groups.OrderBy(g => ((int)g.Key + 6) % 7).Select(g => (Culture.DateTimeFormat.GetDayName(g.Key), g.Count))];

    /// <summary>Les groupes du plus grand au plus petit, ou dans l'ordre du temps ; « most » est le plus grand.</summary>
    /// <param name="period">La période comptée, en mots ; null : tout.</param>
    public static object Grouped(string? period, string by, List<(string Key, int Count)> groups, bool inTimeOrder)
    {
        var ordered = inTimeOrder ? groups : [.. groups.OrderByDescending(g => g.Count).ThenBy(g => g.Key, StringComparer.Ordinal)];
        (string Key, int Count)? most = groups.Count == 0 ? null : groups.MaxBy(g => g.Count);
        return new
        {
            period, by, total = groups.Sum(g => g.Count),
            most = most is { } top ? new { top.Key, top.Count, tied = groups.Count(g => g.Count == top.Count) > 1 ? true : (bool?)null } : null,
            groups = ordered.Take(MaxGroups).Select(g => new { g.Key, g.Count }),
            more = groups.Count > MaxGroups ? $"{groups.Count - MaxGroups} autres groupes ne sont pas montrés." : null,
        };
    }
}
