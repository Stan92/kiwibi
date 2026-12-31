namespace Kiwibi.Core.Weather;

/// <summary>
/// Les codes du temps de l'Organisation météorologique mondiale (tableau 4677, réduit), tels qu'Open-Meteo les donne.
/// En français : ils partent vers l'assistant, qui répond dans la langue de la personne.
/// </summary>
public static class WeatherCodes
{
    public static string Words(int? code) => code switch
    {
        0 => "ciel dégagé",
        1 => "plutôt dégagé",
        2 => "partiellement nuageux",
        3 => "couvert",
        45 or 48 => "brouillard",
        51 or 53 or 55 => "bruine",
        56 or 57 => "bruine verglaçante",
        61 => "pluie faible",
        63 => "pluie",
        65 => "forte pluie",
        66 or 67 => "pluie verglaçante",
        71 => "neige faible",
        73 => "neige",
        75 => "forte neige",
        77 => "grains de neige",
        80 or 81 => "averses",
        82 => "fortes averses",
        85 or 86 => "averses de neige",
        95 => "orage",
        96 or 99 => "orage avec grêle",
        null => "inconnu",
        _ => "inconnu",
    };

    /// <summary>Arrondie à deux décimales, environ un kilomètre : le service ne reçoit pas l'adresse exacte.</summary>
    public static double Blur(double coordinate) => Math.Round(coordinate, 2, MidpointRounding.AwayFromZero);
}
