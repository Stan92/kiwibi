namespace Kiwibi.Core.Alerts;

/// <summary>Ce qu'une règle surveille.</summary>
public enum AlertKind
{
    /// <summary>L'appareil ne donne plus de nouvelles.</summary>
    Offline,
    /// <summary>Une mesure passe au-dessus ou au-dessous d'un seuil.</summary>
    Measure,
    /// <summary>La carte annonce un événement : un mouvement, une personne.</summary>
    Event,
    /// <summary>L'appareil revient en ligne, ou s'y met pour la première fois.</summary>
    Online,
    /// <summary>Un élément de la carte reste dans un état décrit par elle : une porte ouverte.</summary>
    State,
    /// <summary>Une mesure monte ou descend vite : « 3 °C en une heure ». <see cref="Comparison.Above"/> : elle monte.</summary>
    Change,
    /// <summary>Rien ne bouge là où quelque chose devrait bouger (<see cref="SilenceWatch"/>). Une seule alerte pour toute la règle.</summary>
    Silence,
    /// <summary>La maison entre dans un mode : « Absent ». Pour un scénario seulement, et sans appareil.</summary>
    Mode,
    /// <summary>La batterie sera vide dans moins de tant de minutes, d'après sa dernière décharge complète.</summary>
    Battery,
}

public enum Comparison { Above, Below }

/// <summary>Combien de temps avant la fin d'une batterie on peut être prévenu, en minutes.</summary>
public static class BatteryNotice
{
    public const int Shortest = 60, Usual = 120, Longest = 24 * 60;
}

/// <summary>De combien une mesure a bougé dans le sens surveillé, depuis son point le plus éloigné de la période.</summary>
public static class Variations
{
    /// <summary>En minutes : en dessous, une mesure toutes les cinq minutes ne montrerait rien.</summary>
    public const int Shortest = 15, Longest = 24 * 60;

    /// <summary>D'où elle est partie, et de combien elle s'en est éloignée.</summary>
    public static (double From, double Size) Of(Comparison way, double lowest, double highest, double latest) =>
        way == Comparison.Above ? (lowest, latest - lowest) : (highest, highest - latest);

    /// <summary>Une fois l'alerte ouverte, elle dure tant que la moitié du mouvement est là : sinon elle s'ouvrirait et se fermerait sans cesse.</summary>
    public static bool Holds(double size, double amount, bool open) => size >= (open ? amount / 2 : amount);
}

public static class Thresholds
{
    /// <summary>La règle regarde une mesure : son seuil, ou sa vitesse.</summary>
    public static bool IsMeasured(this AlertKind kind) => kind is AlertKind.Measure or AlertKind.Change;

    public static bool Passed(this Comparison comparison, double value, double threshold) =>
        comparison == Comparison.Above ? value > threshold : value < threshold;

    /// <summary>« temperature » surveille aussi « temperature.outside ».</summary>
    public static bool Covers(string signal, string metric) =>
        metric == signal || metric.StartsWith(signal + '.', StringComparison.Ordinal);
}

/// <summary>Les heures où quelqu'un ne veut pas être dérangé, dans son fuseau horaire.</summary>
public static class QuietHours
{
    /// <summary>Le premier instant où l'on peut prévenir : tout de suite, ou à la fin des heures calmes.</summary>
    /// <param name="from">Vide, ou égal à <paramref name="to"/> : pas d'heures calmes.</param>
    public static DateTimeOffset NextAllowed(DateTimeOffset now, TimeOnly? from, TimeOnly? to, TimeZoneInfo zone)
    {
        if (from is not { } start || to is not { } end || start == end) return now;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var time = TimeOnly.FromTimeSpan(local.TimeOfDay);
        // « 22:00 à 07:00 » passe minuit.
        var overnight = start > end;
        if (!(overnight ? time >= start || time < end : time >= start && time < end)) return now;

        var day = DateOnly.FromDateTime(local.DateTime);
        if (overnight && time >= start) day = day.AddDays(1);
        var wake = day.ToDateTime(end);
        // Au passage à l'heure d'été, une heure n'existe pas : on prévient à la suivante.
        if (zone.IsInvalidTime(wake)) wake = wake.AddHours(1);
        return new DateTimeOffset(wake, zone.GetUtcOffset(wake));
    }
}
