namespace Kiwibi.Core.Fleet;

/// <summary>Ce que Kiwibi peut dire de la fin d'une batterie.</summary>
public enum BatteryOutlook
{
    /// <summary>Aucune décharge complète n'a encore été vue : il n'a rien à quoi se fier.</summary>
    Learning,
    /// <summary>Le niveau ne baisse pas comme à la dernière décharge : chargée il y a peu, ou branchée.</summary>
    Steady,
    /// <summary>Elle se vide : on sait à peu près quand elle sera vide.</summary>
    Draining,
}

/// <param name="Left">Dans combien de temps elle sera vide, si la carte reste allumée. Seulement quand elle se vide.</param>
/// <param name="LearnedAt">La fin de la décharge complète qui sert de modèle.</param>
/// <param name="Ahead">Le niveau prévu, d'ici là.</param>
/// <param name="Whole">Combien de temps dure une décharge complète, du plus haut niveau connu.</param>
public sealed record BatteryForecast(
    BatteryOutlook Outlook, TimeSpan? Left = null, DateTimeOffset? LearnedAt = null, IReadOnlyList<(DateTimeOffset At, double Level)>? Ahead = null,
    TimeSpan Whole = default)
{
    /// <summary>« Vide » : en dessous, une carte s'éteint d'un moment à l'autre.</summary>
    public const double Empty = 5;
    /// <summary>Jusqu'où chercher une décharge complète.</summary>
    public static readonly TimeSpan Memory = TimeSpan.FromDays(60);

    /// <summary>Il est temps d'y penser : deux heures avant pour ce qui se vide en une journée, deux jours au plus pour ce qui dure.</summary>
    public bool IsSoon => Left <= Limit(Whole / 5);

    private static TimeSpan Limit(TimeSpan span) =>
        span < TimeSpan.FromHours(2) ? TimeSpan.FromHours(2) : span > TimeSpan.FromDays(2) ? TimeSpan.FromDays(2) : span;

    /// <summary>Rechargée depuis ce niveau ? Une remontée plus petite est du bruit.</summary>
    public static bool IsCharged(double lowest, double level) => level >= lowest + Charge;

    /// <summary>Une remontée plus petite est du bruit : le niveau est souvent estimé d'après la tension.</summary>
    private const double Charge = 6;
    /// <summary>Partie de plus bas, une décharge n'apprend presque rien.</summary>
    private const double LeastTop = 40;
    private const double Stride = 5;
    /// <summary>Un palier tant de fois plus lent que le reste : la carte était encore branchée.</summary>
    private const double Plugged = 8;
    /// <summary>La baisse récente regardée, en points, pour savoir si la carte se vide vraiment.</summary>
    private const double Recent = 4;
    private const double SameLevel = 4, Unseen = 10;
    private static readonly TimeSpan Silence = TimeSpan.FromHours(1);

    /// <param name="Hours">Le temps passé allumée depuis le premier niveau : éteinte, une carte ne se vide pas.</param>
    private readonly record struct Step(double Hours, double Level, DateTimeOffset At);

    /// <param name="levels">Du plus ancien au plus récent, en %.</param>
    /// <returns>Null : la carte n'a pas de batterie, ou n'en dit plus rien.</returns>
    public static BatteryForecast? Of(IReadOnlyList<(DateTimeOffset At, double Level)> levels, DateTimeOffset now)
    {
        if (levels.Count == 0) return null;
        var silence = Gap(levels);
        if (now - levels[^1].At > silence) return null;
        var falls = Falls(levels, silence);
        if (falls.Select(Curve.Read).LastOrDefault(c => c is not null) is not { } curve) return new(BatteryOutlook.Learning);

        var level = levels[^1].Level;
        if (level > Empty && !IsDraining(falls[^1], curve)) return new(BatteryOutlook.Steady, LearnedAt: curve.EndedAt);
        var left = curve.Left(level)!.Value;
        return new(BatteryOutlook.Draining, TimeSpan.FromHours(left), curve.EndedAt,
            [(now, level), .. curve.Points.Reverse().Where(p => p.Level < level).Select(p => (now.AddHours(left - p.Left), p.Level))],
            TimeSpan.FromHours(curve.Points[^1].Left));
    }

    /// <summary>Le niveau baisse-t-il à peu près comme la dernière fois ? Branchée, une carte perd aussi un peu, mais bien plus lentement.</summary>
    private static bool IsDraining(List<Step> fall, Curve curve)
    {
        var last = fall[^1];
        if (curve.Left(last.Level) is not { } left || curve.Left(last.Level + Recent) is not { } above) return false;
        var span = Math.Max(0.5, above - left);
        var expected = (curve.LevelAt(left + span) ?? last.Level + Recent) - last.Level;
        var from = fall.FindLastIndex(s => s.Hours <= last.Hours - span);
        // Une baisse commencée depuis moins longtemps compte si elle est déjà franche.
        var lost = (from < 0 ? fall[0].Level : Between(fall[from], fall[from + 1], last.Hours - span)) - last.Level;
        return lost >= Math.Max(2, expected / 2) && lost <= 3 * expected;

        static double Between(Step a, Step b, double hours) =>
            b.Hours <= a.Hours ? a.Level : a.Level + (hours - a.Hours) / (b.Hours - a.Hours) * (b.Level - a.Level);
    }

    /// <summary>Plus long que d'habitude entre deux niveaux : la carte était éteinte, ou coupée du réseau.</summary>
    private static TimeSpan Gap(IReadOnlyList<(DateTimeOffset At, double Level)> levels)
    {
        if (levels.Count < 2) return Silence;
        var gaps = levels.Skip(1).Select((l, i) => l.At - levels[i].At).Order().ToList();
        var usual = 4 * gaps[gaps.Count / 2];
        return usual > Silence ? usual : Silence;
    }

    /// <summary>Les baisses, séparées par les charges. La dernière est celle en cours.</summary>
    private static List<List<Step>> Falls(IReadOnlyList<(DateTimeOffset At, double Level)> levels, TimeSpan silence)
    {
        var falls = new List<List<Step>> { new() { new Step(0, levels[0].Level, levels[0].At) } };
        var low = levels[0].Level;
        for (var i = 1; i < levels.Count; i++)
        {
            var fall = falls[^1];
            var ((at, level), before) = (levels[i], fall[^1]);
            var gap = at - before.At > silence;
            var lost = before.Level - level;
            if (IsCharged(low, level) || (gap && lost > Unseen)) falls.Add([new Step(0, level, at)]);
            // Aussi haut qu'au début : elle ne se vidait pas encore.
            else if (level >= fall[0].Level) falls[^1] = [new Step(0, level, at)];
            else
            {
                // Le même niveau après un silence : elle était éteinte, ce temps ne compte pas.
                fall.Add(new Step(before.Hours + (gap && lost < SameLevel ? 0 : (at - before.At).TotalHours), level, at));
                low = Math.Min(low, level);
                continue;
            }
            low = level;
        }
        return falls;
    }

    /// <summary>Combien de temps il restait à chaque niveau, lors d'une décharge complète.</summary>
    /// <param name="Points">Du plus bas au plus haut.</param>
    private sealed record Curve(IReadOnlyList<(double Level, double Left)> Points, DateTimeOffset EndedAt)
    {
        /// <summary>Null : cette baisse n'est pas allée jusqu'au bout, ou part de trop bas.</summary>
        public static Curve? Read(List<Step> fall)
        {
            var end = fall.FindIndex(s => s.Level <= Empty);
            if (end < 1 || fall[0].Level < LeastTop) return null;
            var points = new List<(double Level, double Left)> { (Empty, 0) };
            var empty = LastAt(Empty);
            for (var level = Empty + Stride; level <= fall[0].Level; level += Stride)
            {
                var left = empty - LastAt(level);
                var taken = left - points[^1].Left;
                if (points.Count > 4 && taken > Plugged * points[^1].Left / (points.Count - 1)) break;
                points.Add((level, left));
            }
            return points[^1].Level >= LeastTop ? new Curve(points, fall[end].At) : null;

            // La dernière fois qu'elle a eu ce niveau : ce qui précède, elle ne se vidait pas vraiment.
            double LastAt(double level)
            {
                var i = fall.FindLastIndex(end - 1, s => s.Level >= level);
                var (a, b) = (fall[i], fall[i + 1]);
                return a.Hours + (a.Level - level) / (a.Level - b.Level) * (b.Hours - a.Hours);
            }
        }

        /// <summary>Null : plus haut que ce qu'elle a montré.</summary>
        public double? Left(double level) => level <= Empty ? 0 : Interpolate(level, p => p.Level, p => p.Left);

        public double? LevelAt(double left) => Interpolate(left, p => p.Left, p => p.Level);

        private double? Interpolate(double x, Func<(double Level, double Left), double> from, Func<(double Level, double Left), double> to)
        {
            for (var i = 1; i < Points.Count; i++)
            {
                var (a, b) = (Points[i - 1], Points[i]);
                if (x <= from(b)) return from(b) <= from(a) ? to(b) : to(a) + (x - from(a)) / (from(b) - from(a)) * (to(b) - to(a));
            }
            return null;
        }
    }
}
