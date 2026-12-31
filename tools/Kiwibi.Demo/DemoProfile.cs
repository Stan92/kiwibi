using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kiwibi.Demo;

/// <summary>
/// Ce qu'une carte de démonstration imite : le contrat de la vraie carte (mêmes mesures, événements, ordres,
/// descriptions), la version de son programme, et une vie plausible : des mesures qui varient, des événements de temps en temps.
/// Le contrat s'écrit comme une carte l'envoie, ou tel que Kiwibi le garde en base (colonne « Contract » des appareils).
/// </summary>
/// <param name="Common">Les ordres du vocabulaire commun qu'elle annonce en plus de son contrat (« reboot », « unlink »).</param>
/// <param name="Settings">Ses réglages au démarrage, par code d'ordre, annoncés dans son état comme le fait la vraie carte.</param>
public sealed record DemoProfile(
    string Version, JsonElement Contract, IReadOnlyList<MeasureSpec> Measures, IReadOnlyList<EventSpec> Events, IReadOnlyList<string>? Common = null,
    IReadOnlyDictionary<string, string>? Settings = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };

    public static DemoProfile Read(string path) =>
        JsonSerializer.Deserialize<DemoProfile>(File.ReadAllText(path), Json) ?? throw new InvalidDataException($"{path} : profil vide");
}

/// <summary>Une mesure qui part de <paramref name="Start"/> et varie d'au plus <paramref name="Step"/>, entre ses bornes.</summary>
/// <param name="Drift">Une pente par heure, comme une batterie qui se vide (négative) ; la valeur repart de <paramref name="Start"/> à la borne.</param>
public sealed record MeasureSpec(string Code, double Start, double Min, double Max, double Step, int Decimals, double Drift = 0);

/// <summary>Un événement, en moyenne <paramref name="PerHour"/> fois par heure.</summary>
public sealed record EventSpec(string Type, double PerHour, Dictionary<string, string>? Data = null)
{
    [JsonIgnore] public Dictionary<string, string> Values => Data ?? [];
}
