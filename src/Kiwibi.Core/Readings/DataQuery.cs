using Kiwibi.Core.Ai;
using Kiwibi.Core.Languages;

namespace Kiwibi.Core.Readings;

/// <summary>La durée que résume une ligne de l'accès en lecture.</summary>
public enum DataDetail { Hour, Day, Minute }

/// <summary>Ce qu'un tableur ou un programme demande à l'accès en lecture, et ses limites.</summary>
public static class DataQuery
{
    public const int DefaultDays = 30;
    /// <summary>Ligne par ligne, un mois de mesures en fait déjà des centaines de milliers.</summary>
    public const int MaxMinuteDays = 31;
    public const int MaxRows = 1_000_000;

    /// <param name="days">Les derniers jours, aujourd'hui compris.</param>
    /// <param name="from">Le premier jour, « 2026-12-01 » ; avec <paramref name="to"/>, le dernier, compris. Passent avant <paramref name="days"/>.</param>
    public static (Span Period, Text? Error) Period(int? days, string? from, string? to, DataDetail detail, DateTimeOffset now, TimeZoneInfo zone)
    {
        Span span;
        if (from is not null || to is not null)
        {
            var today = TimeZoneInfo.ConvertTime(now, zone).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (Periods.Resolve(NamedPeriod.Custom, from, to ?? today, now, zone).Span is not { } asked)
                return (default, T($"« from » et « to » s'écrivent 2026-12-31, avec {Periods.MaxDays} jours au plus."));
            span = asked;
        }
        else
        {
            if (days is < 1 or > Periods.MaxDays) return (default, T($"« days » va de 1 à {Periods.MaxDays}."));
            var first = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(1 - (days ?? DefaultDays));
            span = new Span(new DateTimeOffset(first, zone.GetUtcOffset(first)), now);
        }
        // Une journée peut durer 25 heures.
        return detail == DataDetail.Minute && span.To - span.From > TimeSpan.FromDays(MaxMinuteDays).Add(TimeSpan.FromHours(1))
            ? (default, T($"Minute par minute, {MaxMinuteDays} jours au plus par lecture. Demandez moins de jours, ou « detail=hour »."))
            : (span with { To = span.To > now ? now : span.To }, null);
    }
}
