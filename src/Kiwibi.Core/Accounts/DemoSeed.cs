using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Core.Alerts;

namespace Kiwibi.Core.Accounts;

/// <summary>
/// Le contenu de départ du compte de démonstration, recréé à chaque remise à zéro. Les cartes sont nommées par leur
/// profil (dossier « profiles » de Kiwibi.Demo), les lieux par leur nom.
/// </summary>
public sealed record DemoSeed(
    string Name, SeedPlace[] Places, SeedCard[] Cards, SeedRule[] Rules, SeedSchedule[] Schedules, SeedScenario[] Scenarios,
    SeedFavorite[] Favorites)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Celui du dépôt, sans rien de propre à une installation.</summary>
    public static DemoSeed Default { get; } = Read();

    private static DemoSeed Read()
    {
        using var stream = typeof(DemoSeed).Assembly.GetManifestResourceStream("Kiwibi.Core.Accounts.demo-account.json")!;
        return JsonSerializer.Deserialize<DemoSeed>(stream, Json)!;
    }

    public SeedCard Card(string profile) => Cards.Single(c => c.Profile == profile);
}

public sealed record SeedPlace(string Name, double? Latitude, double? Longitude);

public sealed record SeedCard(string Profile, string Name, string Place);

/// <summary>Une règle d'alerte sur un lieu (<paramref name="Place"/>) ou une carte (<paramref name="Card"/>).</summary>
public sealed record SeedRule(
    string Name, string? Place, string? Card, AlertKind Kind, string? Signal, Comparison? Comparison, double? Threshold, int Minutes);

/// <param name="Days">Comme les programmations : « 1234567 » du lundi au dimanche.</param>
/// <param name="Time">Heure de Paris, « 22:00 » ; vide quand elle suit le soleil.</param>
public sealed record SeedSchedule(
    string Card, string Type, Dictionary<string, string> Data, string Days, string? Time, Sky.SunEvent? Sun = null, int SunOffset = 0);

public sealed record SeedScenario(string Name, string Card, AlertKind Kind, string? Signal, SeedStep[] Steps);

/// <param name="Message">À toutes les personnes du lieu ; les autres champs sont alors vides.</param>
public sealed record SeedStep(string? Card, string? Type, Dictionary<string, string>? Data, string? Message = null);

public sealed record SeedFavorite(string Card, string Type);

/// <summary>
/// L'identifiant et la clé des cartes de démonstration, tirés d'un secret commun à Kiwibi et au conteneur qui fait
/// vivre ces cartes : chacun les retrouve sans qu'aucune clé soit recopiée. Un autre secret donne d'autres cartes.
/// </summary>
public static class DemoCards
{
    /// <summary>Assez long pour qu'on ne puisse pas le deviner à partir d'un identifiant, qui, lui, se voit.</summary>
    public const int MinimumSecret = 32;

    private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";

    public static string Id(string secret, string profile) => Draw(secret, "id:" + profile, DeviceId.Length);

    public static string Key(string secret, string profile) => Draw(secret, "key:" + profile, DeviceKey.Length);

    /// <summary>
    /// Une carte d'un espace du bac à sable : le même tirage, propre à l'espace. Le « / » ne se trouve dans aucun nom
    /// de profil : les cartes d'un espace ne peuvent pas être celles du compte de démonstration.
    /// </summary>
    public static string Id(string secret, Guid space, string profile) => Id(secret, $"{space:N}/{profile}");

    public static string Key(string secret, Guid space, string profile) => Key(secret, $"{space:N}/{profile}");

    /// <summary>
    /// « Ma carte » d'un espace : un appareil sans carte virtuelle, que le visiteur relie à son propre programme. Son
    /// identifiant et sa clé se tirent comme ceux d'une carte virtuelle, sous ce nom (qui n'est celui d'aucun profil).
    /// </summary>
    public const string MyCard = "my-card";

    /// <summary>Le compte Mosquitto du bac à sable, qui lit les messages des « Ma carte » et de rien d'autre.</summary>
    public static string WatcherName(string root) => $"sandbox-watch-{root}";

    public static string WatcherPassword(string secret) => Draw(secret, "watcher", 40);

    /// <summary>Des caractères de l'alphabet des appareils, tirés d'une suite HMAC-SHA256 ; sans biais (octets écartés au-delà de 248).</summary>
    private static string Draw(string secret, string label, int length)
    {
        if (secret.Length < MinimumSecret) throw new ArgumentException($"Le secret des cartes de démonstration doit faire {MinimumSecret} caractères au moins.");
        var text = new StringBuilder(length);
        for (var block = 0; text.Length < length; block++)
            foreach (var b in HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{label}:{block}")))
                if (b < 248 && text.Length < length) text.Append(Alphabet[b % Alphabet.Length]);
        return text.ToString();
    }
}
