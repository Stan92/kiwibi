using System.Text.RegularExpressions;

namespace Kiwibi.Core.Security;

/// <summary>D'où vient une connexion : ce que le navigateur dit de lui-même, et le lieu approximatif de son adresse (« Ville, Pays »).</summary>
public sealed record Origin(string? Browser, string? Place);

/// <summary>Reconnaît une connexion qui ne ressemble à aucune des précédentes.</summary>
public static partial class Origins
{
    // L'ordre compte : Edge, Opera et Samsung Internet se disent aussi Chrome, et Chrome se dit aussi Safari.
    private static readonly (Regex Pattern, string Name)[] Browsers =
    [
        (Edge(), "Edge"), (new Regex("OPR/"), "Opera"), (new Regex("SamsungBrowser/"), "Samsung Internet"),
        (new Regex("Firefox/|FxiOS/"), "Firefox"), (new Regex("Chrome/|CriOS/"), "Chrome"), (new Regex("Safari/"), "Safari"),
    ];

    private static readonly (string Mark, string Name)[] Systems =
    [
        ("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("Windows", "Windows"), ("Macintosh", "Mac"),
        ("Linux", "Linux"), ("X11", "Linux"),
    ];

    [GeneratedRegex("Edg(e|A|iOS)?/")]
    private static partial Regex Edge();

    /// <summary>« Chrome sur Windows ». Sans le numéro de version : une mise à jour n'en fait pas un autre navigateur.</summary>
    public static string BrowserName(string? agent)
    {
        var text = agent ?? "";
        var browser = Browsers.FirstOrDefault(b => b.Pattern.IsMatch(text)).Name ?? "Navigateur inconnu";
        var system = Systems.FirstOrDefault(s => text.Contains(s.Mark, StringComparison.Ordinal)).Name;
        return system is null ? browser : $"{browser} sur {system}";
    }

    /// <summary>Le pays d'un lieu. Null si on ne le connaît pas.</summary>
    public static string? Country(string? place) =>
        string.IsNullOrWhiteSpace(place) ? null : place[(place.LastIndexOf(", ", StringComparison.Ordinal) + 1)..].Trim();

    /// <summary>
    /// Vrai si cette connexion mérite d'être signalée : la personne s'est déjà connectée, mais jamais avec ce
    /// navigateur depuis ce pays. Une toute première connexion n'est pas signalée, ni un pays qu'on ignore.
    /// </summary>
    public static bool IsNew(Origin current, IReadOnlyCollection<Origin> earlier)
    {
        var (browser, country) = (BrowserName(current.Browser), Country(current.Place));
        return earlier.Count > 0 && !earlier.Any(known =>
            BrowserName(known.Browser) == browser
            && (country is null || Country(known.Place) is not { } before || before == country));
    }
}
