namespace Kiwibi.Core.Alerts;

/// <summary>Une ligne de l'historique : sa valeur, la plus basse et la plus haute de sa minute.</summary>
public readonly record struct Sample(DateTimeOffset At, double Value, double Low, double High);

/// <summary>Une période passée au-delà d'un seuil.</summary>
/// <param name="Peak">La valeur la plus éloignée du seuil.</param>
/// <param name="Ongoing">La dernière mesure connue est encore au-delà.</param>
public sealed record Excess(DateTimeOffset Since, DateTimeOffset Until, double Peak, bool Ongoing);

/// <summary>Retrouve dans des mesures déjà passées ce qu'une règle aurait signalé.</summary>
public static class Excesses
{
    /// <summary>Deux dépassements plus proches que cela n'en font qu'un : un seul message.</summary>
    public static readonly TimeSpan Merge = TimeSpan.FromMinutes(15);

    /// <param name="samples">Une seule mesure, par date.</param>
    /// <param name="minutes">0 : même un instant compte, et les extrêmes de chaque minute aussi.</param>
    public static List<Excess> Find(IReadOnlyList<Sample> samples, Comparison way, double threshold, int minutes)
    {
        var silence = Silence(samples);
        double Worst(Sample s) => minutes > 0 ? s.Value : way == Comparison.Above ? s.High : s.Low;
        double Farthest(double a, double b) => way == Comparison.Above ? Math.Max(a, b) : Math.Min(a, b);

        var found = new List<Excess>();
        Excess? run = null;
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            // Après un silence, rien ne dit que le problème a duré jusque-là.
            if (run is not null && sample.At - samples[i - 1].At > silence)
            {
                found.Add(run);
                run = null;
            }
            var worst = Worst(sample);
            if (way.Passed(worst, threshold))
                run = run is null ? new Excess(sample.At, sample.At, worst, false) : run with { Until = sample.At, Peak = Farthest(run.Peak, worst) };
            else if (run is not null)
            {
                found.Add(run with { Until = sample.At });
                run = null;
            }
        }
        // Une pointe dont la minute se termine bien est finie, même si c'est la dernière ligne.
        if (run is not null) found.Add(run with { Ongoing = way.Passed(samples[^1].Value, threshold) });

        var lasting = new List<Excess>();
        foreach (var one in found.Where(e => e.Until - e.Since >= TimeSpan.FromMinutes(minutes) || e.Ongoing))
        {
            if (lasting.Count > 0 && lasting[^1] is var last && one.Since - last.Until < Merge)
                lasting[^1] = one with { Since = last.Since, Peak = Farthest(last.Peak, one.Peak) };
            else lasting.Add(one);
        }
        return lasting;
    }

    /// <summary>Comme pour les résumés : 10 minutes, ou trois fois le rythme habituel s'il est plus lent.</summary>
    private static TimeSpan Silence(IReadOnlyList<Sample> samples)
    {
        var least = TimeSpan.FromMinutes(10);
        if (samples.Count < 3) return TimeSpan.FromHours(1);
        var gaps = samples.Zip(samples.Skip(1), (a, b) => b.At - a.At).Order().ToList();
        var usual = gaps[gaps.Count / 2] * 3;
        return usual > least ? usual : least;
    }
}
