using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;

namespace Kiwibi.Core.Readings;

/// <summary>La taille d'une case ou d'un point d'un rapport.</summary>
public enum Grain { HalfHour, Hour, ThreeHours, Day, Week, Month }

/// <summary>Un seuil posé par une règle d'alerte : un dépassement plus court que <paramref name="Minutes"/> ne compte pas.</summary>
public readonly record struct Limit(double Threshold, int Minutes);

/// <param name="Mean">Null : aucune mesure reçue.</param>
/// <param name="Missing">Les minutes sans mesure.</param>
public sealed record Slice(DateTimeOffset From, DateTimeOffset To, double? Low, double? Mean, double? High, bool Over, int Missing)
{
    /// <summary>Un trou de quelques minutes ne se voit pas dans une case d'une journée.</summary>
    public bool Lacks => Missing >= Math.Max(5, (To - From).TotalMinutes * .05);
}

/// <param name="Above">Vrai : au-dessus du maximum. Faux : sous le minimum.</param>
public sealed record ReportExcess(DateTimeOffset Since, DateTimeOffset Until, double Peak, bool Above)
{
    public TimeSpan Lasted => Until - Since;
}

/// <summary>Ce qu'un rapport raconte d'une mesure. Rien n'y est deviné : seulement des mesures reçues, et ce qui manque.</summary>
/// <param name="Since">La première mesure de la période : avant elle, rien ne manque.</param>
/// <param name="Inside">La part du temps mesuré passée dans les limites ; null sans limite, ou sans mesure.</param>
/// <param name="Cells">Les cases du résumé, et <paramref name="Points"/> celles, plus fines, de la courbe.</param>
/// <param name="Hours">Une journée type, heure par heure ; vide avec moins de trois jours de mesures, ou s'il manque une heure.</param>
/// <param name="Worst">La courbe autour du plus long dépassement.</param>
public sealed record ReportSeries(
    int Count, DateTimeOffset? Since, double? Mean, Sample? Low, Sample? High, double? Inside,
    List<Slice> Cells, List<Slice> Points, List<HourOfDay> Hours, List<ReportExcess> Excesses, List<(DateTimeOffset At, double Value)> Worst);

public readonly record struct HourOfDay(double Low, double Mean, double High);

public static class Report
{
    /// <summary>Au-delà, la courbe d'un long dépassement ne serait pas plus précise sur une feuille.</summary>
    private const int MaxWorst = 400;

    /// <summary>Assez de cases pour voir la période, assez peu pour tenir sur une ligne.</summary>
    public static Grain CellsOf(Span period) => (period.To - period.From).TotalDays switch
    {
        <= 1.1 => Grain.Hour, <= 35 => Grain.Day, <= 218 => Grain.Week, _ => Grain.Month,
    };

    public static Grain PointsOf(Span period) => (period.To - period.From).TotalDays switch
    {
        <= 1.1 => Grain.HalfHour, <= 2.1 => Grain.Hour, <= 8.1 => Grain.ThreeHours, <= 62 => Grain.Day, _ => Grain.Week,
    };

    /// <summary>Découpe une période à l'heure de la personne. Une nuit de changement d'heure a une case plus longue ou plus courte, jamais en double.</summary>
    public static List<Span> Split(Span period, Grain grain, TimeZoneInfo zone)
    {
        var at = TimeZoneInfo.ConvertTime(period.From, zone).DateTime;
        at = grain switch
        {
            Grain.Month => new DateTime(at.Year, at.Month, 1), Grain.Week => at.Date.AddDays(-(((int)at.DayOfWeek + 6) % 7)), Grain.Day => at.Date,
            Grain.ThreeHours => at.Date.AddHours(at.Hour / 3 * 3), Grain.Hour => at.Date.AddHours(at.Hour), _ => at.Date.AddMinutes(at.Hour * 60 + at.Minute / 30 * 30),
        };
        var (slices, from) = (new List<Span>(), period.From);
        while (from < period.To)
        {
            at = grain switch
            {
                Grain.Month => at.AddMonths(1), Grain.Week => at.AddDays(7), Grain.Day => at.AddDays(1),
                Grain.ThreeHours => at.AddHours(3), Grain.Hour => at.AddHours(1), _ => at.AddMinutes(30),
            };
            // L'heure sautée au printemps n'existe pas : la case suivante la remplace.
            if (zone.IsInvalidTime(at)) continue;
            var to = new DateTimeOffset(at, zone.GetUtcOffset(at)).ToUniversalTime();
            if (to > period.To) to = period.To;
            if (to <= from) continue;
            slices.Add(new Span(from, to));
            from = to;
        }
        return slices;
    }

    /// <param name="samples">Une seule mesure, par date, dans la période.</param>
    /// <param name="holes">Ce qui manque, dans la période.</param>
    public static ReportSeries Build(
        IReadOnlyList<Sample> samples, Limit? min, Limit? max, IReadOnlyList<(DateTimeOffset Since, DateTimeOffset Until)> holes, Span period, TimeZoneInfo zone)
    {
        List<ReportExcess> Passed(Limit? limit, Comparison way) => limit is not { } one ? []
            : Excesses.Find(samples, way, one.Threshold, one.Minutes).ConvertAll(e => new ReportExcess(e.Since, e.Until, e.Peak, way == Comparison.Above));
        List<ReportExcess> excesses = [.. Passed(max, Comparison.Above).Concat(Passed(min, Comparison.Below)).OrderBy(e => e.Since)];

        double? inside = null;
        if ((min ?? max) is not null && samples.Count > 1)
        {
            var known = (samples[^1].At - samples[0].At - Sum(holes.Select(h => Overlap(h.Since, h.Until, samples[0].At, samples[^1].At)))).TotalMinutes;
            if (known > 0) inside = Math.Clamp(1 - Sum(excesses.Select(e => e.Lasted)).TotalMinutes / known, 0, 1);
        }
        List<(DateTimeOffset At, double Value)> worst = [];
        if (excesses.Count > 0)
        {
            var longest = Longest(excesses);
            var around = TimeSpan.FromMinutes(Math.Max(45, longest.Lasted.TotalMinutes * .6));
            var near = samples.Where(s => s.At >= longest.Since - around && s.At <= longest.Until + around).ToList();
            // La même lecture que la règle : même un instant, ou seulement ce qui dure.
            var spikes = (longest.Above ? max : min)!.Value.Minutes == 0;
            double Shown(Sample s) => !spikes ? s.Value : longest.Above ? s.High : s.Low;
            worst = [.. near.Chunk(near.Count / MaxWorst + 1).Select(c => longest.Above ? c.MaxBy(Shown) : c.MinBy(Shown)).Select(s => (s.At, Shown(s)))];
        }
        List<HourOfDay> hours = [];
        if (samples.Count > 0 && (samples[^1].At - samples[0].At).TotalDays >= 3)
            hours = [.. samples.GroupBy(s => TimeZoneInfo.ConvertTime(s.At, zone).Hour).OrderBy(g => g.Key)
                .Select(g => new HourOfDay(g.Min(s => s.Low), g.Average(s => s.Value), g.Max(s => s.High)))];
        if (hours.Count != 24) hours = [];
        return new ReportSeries(samples.Count, samples.Count == 0 ? null : samples[0].At, samples.Count == 0 ? null : samples.Average(s => s.Value),
            samples.Count == 0 ? null : samples.MinBy(s => s.Low), samples.Count == 0 ? null : samples.MaxBy(s => s.High), inside,
            Slices(CellsOf(period)), Slices(PointsOf(period)), hours, excesses, worst);

        List<Slice> Slices(Grain grain)
        {
            var (slices, next) = (new List<Slice>(), 0);
            foreach (var (from, to) in Split(period, grain, zone))
            {
                while (next < samples.Count && samples[next].At < from) next++;
                var (low, high, sum, count) = (double.MaxValue, double.MinValue, 0d, 0);
                for (; next < samples.Count && samples[next].At < to; next++, count++)
                    (low, high, sum) = (Math.Min(low, samples[next].Low), Math.Max(high, samples[next].High), sum + samples[next].Value);
                slices.Add(new Slice(from, to, count == 0 ? null : low, count == 0 ? null : sum / count, count == 0 ? null : high,
                    excesses.Exists(e => e.Since < to && e.Until >= from), (int)Math.Round(Sum(holes.Select(h => Overlap(h.Since, h.Until, from, to))).TotalMinutes)));
            }
            return slices;
        }
    }

    public static ReportExcess Longest(IEnumerable<ReportExcess> excesses) => excesses.OrderByDescending(e => e.Lasted).ThenBy(e => e.Since).First();

    private static TimeSpan Overlap(DateTimeOffset since, DateTimeOffset until, DateTimeOffset from, DateTimeOffset to)
    {
        var (start, end) = (since > from ? since : from, until < to ? until : to);
        return end > start ? end - start : TimeSpan.Zero;
    }

    private static TimeSpan Sum(IEnumerable<TimeSpan> parts) => TimeSpan.FromTicks(parts.Sum(p => p.Ticks));
}
