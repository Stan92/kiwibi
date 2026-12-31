using System.Globalization;
using System.Text.Json.Serialization;

namespace Kiwibi.Core.Ai;

/// <summary>Les périodes dont on parle : « hier », « cette semaine »… Le modèle en choisit une, Kiwibi en calcule les dates.</summary>
public enum NamedPeriod
{
    Today, Yesterday,
    [JsonStringEnumMemberName("last_24_hours")] Last24Hours,
    ThisWeek, LastWeek,
    [JsonStringEnumMemberName("last_7_days")] Last7Days,
    ThisMonth, LastMonth,
    [JsonStringEnumMemberName("last_30_days")] Last30Days,
    /// <summary>Du jour et de l'heure donnés, à l'heure de la personne.</summary>
    Custom,
}

/// <summary>De <paramref name="From"/> inclus à <paramref name="To"/> exclu.</summary>
public readonly record struct Span(DateTimeOffset From, DateTimeOffset To);

public static class Periods
{
    public const int MaxDays = 366;

    /// <summary>
    /// Les dates d'une période, dans le fuseau de la personne : « hier » va de minuit à minuit chez elle, même la nuit
    /// d'un changement d'heure. Null, avec la raison, si les dates données ne conviennent pas.
    /// </summary>
    public static (Span? Span, string? Error) Resolve(
        NamedPeriod period, string? from, string? to, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateTime(today.Year, today.Month, 1);
        Span Days(DateTime first, DateTime end) => new(At(first, zone), At(end, zone));
        return period switch
        {
            NamedPeriod.Today => (Days(today, today.AddDays(1)), null),
            NamedPeriod.Yesterday => (Days(today.AddDays(-1), today), null),
            NamedPeriod.Last24Hours => (new Span(now.AddHours(-24), now), null),
            NamedPeriod.ThisWeek => (Days(monday, monday.AddDays(7)), null),
            NamedPeriod.LastWeek => (Days(monday.AddDays(-7), monday), null),
            NamedPeriod.Last7Days => (new Span(now.AddDays(-7), now), null),
            NamedPeriod.ThisMonth => (Days(month, month.AddMonths(1)), null),
            NamedPeriod.LastMonth => (Days(month.AddMonths(-1), month), null),
            NamedPeriod.Last30Days => (new Span(now.AddDays(-30), now), null),
            _ => Custom(from, to, zone),
        };
    }

    private static (Span?, string?) Custom(string? from, string? to, TimeZoneInfo zone)
    {
        if (Read(from, false) is not { } first || Read(to, true) is not { } end)
            return (null, "Donnez « from » et « to », écrits 2026-12-19 ou 2026-12-19T22:00.");
        if (end <= first) return (null, "« to » doit être après « from ».");
        return end - first > TimeSpan.FromDays(MaxDays)
            ? (null, $"La période dépasse {MaxDays} jours.") : (new Span(At(first, zone), At(end, zone)), null);
    }

    /// <param name="closing">Un jour de fin, donné sans heure, est compris en entier.</param>
    private static DateTime? Read(string? text, bool closing)
    {
        var invariant = CultureInfo.InvariantCulture;
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", invariant, DateTimeStyles.None, out var day))
            return InRange(day) ? closing ? day.AddDays(1) : day : null;
        return DateTime.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], invariant, DateTimeStyles.None, out var at)
               && InRange(at) ? at : null;
    }

    private static bool InRange(DateTime date) => date.Year is >= 2000 and <= 2200;

    /// <summary>Une heure qui n'existe pas, la nuit du passage à l'heure d'été, est comptée avec l'heure d'avant.</summary>
    private static DateTimeOffset At(DateTime local, TimeZoneInfo zone) => new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
}
