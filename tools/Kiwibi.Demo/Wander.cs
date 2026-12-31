namespace Kiwibi.Demo;

/// <summary>Les règles de la vie d'une carte de démonstration, sans réseau : à essayer telles quelles.</summary>
public static class Wander
{
    /// <summary>La valeur suivante d'une mesure, <paramref name="elapsed"/> plus tard.</summary>
    public static double Next(double value, MeasureSpec spec, TimeSpan elapsed, Random random)
    {
        var next = value + spec.Drift * elapsed.TotalHours + (random.NextDouble() * 2 - 1) * spec.Step;
        // Une batterie vide est rechargée : la démonstration ne s'arrête pas.
        if (spec.Drift != 0 && (next <= spec.Min || next >= spec.Max)) next = spec.Start;
        // Une valeur sans pente qui s'éloigne revient doucement vers celle de départ (une batterie, elle, se vide).
        else if (spec.Drift == 0) next += (spec.Start - next) * 0.02;
        return Math.Round(Math.Clamp(next, spec.Min, spec.Max), spec.Decimals);
    }

    /// <summary>Vrai si l'événement arrive pendant <paramref name="elapsed"/>.</summary>
    public static bool Happens(EventSpec spec, TimeSpan elapsed, Random random) =>
        random.NextDouble() < spec.PerHour * elapsed.TotalHours;
}
