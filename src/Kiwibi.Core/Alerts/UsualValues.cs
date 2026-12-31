namespace Kiwibi.Core.Alerts;

/// <summary>
/// Ce qui sort de l'habitude : une mesure loin de ses valeurs des dernières semaines à la même heure. Ce n'est pas
/// forcément un problème, et Kiwibi ne sait pas pourquoi : il compare.
/// </summary>
public static class UsualValues
{
    /// <summary>Les quatre dernières semaines ; en dessous de quatorze jours, on ne sait pas ce qui est habituel.</summary>
    public static readonly TimeSpan Past = TimeSpan.FromDays(28);
    public const int MinDays = 14;
    /// <summary>Il faut en sortir aussi longtemps : une porte ouverte cinq minutes n'est pas une surprise.</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromHours(1);
    /// <summary>Sans valeur depuis ce temps, on ne dit plus rien du présent.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromMinutes(20);
    /// <summary>La part des valeurs passées laissée de côté à chaque bout : un jour exceptionnel n'élargit pas l'habitude.</summary>
    public const double Rare = 0.05;

    /// <summary>« C'est normal » : on n'en parle plus pendant ce temps.</summary>
    public static readonly TimeSpan Accepted = TimeSpan.FromDays(7);

    /// <summary>
    /// De combien il faut sortir de l'habitude pour que cela se remarque. Null : cette mesure varie trop, ou on ne la
    /// connaît pas assez (lumière, bruit, batterie). « temperature.outside » compte comme « temperature ».
    /// </summary>
    public static double? Margin(string metric) => metric.Split('.', 2)[0] switch
    {
        "temperature" => 1.5,
        "humidity" => 5,
        _ => null,
    };

    /// <summary>De combien de marges une valeur est sortie : de quoi comparer des degrés et des points d'humidité.</summary>
    public static double Distance(string metric, double value, double low, double high) =>
        Math.Max(0, Math.Max(value - high, low - value)) / (Margin(metric) ?? 1);

    /// <summary>De quel côté toutes les valeurs de la dernière heure sont sorties ; null si une seule y est restée.</summary>
    public static Comparison? Leaves(double lowest, double highest, double low, double high, double margin) =>
        lowest > high + margin ? Comparison.Above : highest < low - margin ? Comparison.Below : null;

    /// <summary>Déjà inhabituelle, elle le reste jusqu'à son retour dans la zone, marge non comprise : sinon elle clignoterait.</summary>
    public static bool Stays(Comparison side, double latest, double low, double high) => side == Comparison.Above ? latest > high : latest < low;
}
