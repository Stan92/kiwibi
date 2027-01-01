namespace Kiwibi.Core.Compatibility;

/// <summary>
/// La petite liste tenue à la main : ce que les bibliothèques ne disent pas. « Essayé » veut dire essayé avec le vrai
/// appareil ; l'électroménager est par marque, car c'est elle qui ouvre ou non son service.
/// </summary>
public static class OwnCompatible
{
    private const string PlugId = "shelly|plug-s-gen3";
    private const string CameraId = "reolink|e1-pro";

    public static readonly IReadOnlyList<CompatibleDevice> All = [.. List()];

    private static IEnumerable<CompatibleDevice> List()
    {
        var wifi = T("Il parle directement à Kiwibi par votre Wi-Fi, en MQTT chiffré.");
        var video = T("Un petit ordinateur, près de la caméra, envoie ses photos et son direct à Kiwibi.");
        var service = T("Il ne parle qu'au service de sa marque. Kiwibi ne s'y relie pas encore.");
        var app = T("Il ne parle qu'à l'application de sa marque.");
        var old = T("Cette première génération ne sait pas chiffrer sa liaison : Kiwibi la refuse.");
        Text[] metered = [T("Allumer et éteindre"), T("Puissance"), T("Énergie"), T("Tension")];
        Text[] weather = [T("Température"), T("Humidité"), T("Batterie")];
        Text[] seen = [T("Photos"), T("Direct"), T("Mouvement")];

        CompatibleDevice Shelly(string model, CompatibleKind kind, Entry entry, Text[] does) =>
            new($"shelly|{Slug(model)}", "Shelly", model, null, kind, Answer.Should, entry, does, wifi, []);
        IEnumerable<CompatibleDevice> Brands(CompatibleKind kind, Text why, string[] instead, params string[] brands) =>
            brands.Select(b => new CompatibleDevice($"{Slug(b)}|*", b, "", null, kind, Answer.No, Entry.None, [], why, instead));

        return
        [
            new("kiwibi|esp32", "Kiwibi", "ESP32", null, CompatibleKinds.Card, Answer.Tried, Entry.Card, [T("Ce que vous voulez")], T("Elle se présente toute seule à Kiwibi, avec notre programme."), []),

            Shelly("Plug S Gen3", CompatibleKinds.Plug, Entry.Plug, metered),
            Shelly("Plus Plug S", CompatibleKinds.Plug, Entry.Plug, metered),
            Shelly("1PM Gen3", CompatibleKinds.Module, Entry.Plug, metered),
            Shelly("Plus 1PM", CompatibleKinds.Module, Entry.Plug, metered),
            Shelly("Pro 1PM", CompatibleKinds.Module, Entry.Plug, metered),
            Shelly("H&T Gen3", CompatibleKinds.Climate, Entry.Sensor, weather),
            Shelly("Plus H&T", CompatibleKinds.Climate, Entry.Sensor, weather),
            Shelly("Pro 3EM", CompatibleKinds.Meter, Entry.Sensor, [T("Puissance"), T("Énergie"), T("Tension"), T("Intensité")]),
            new("shelly|plug-s-gen1", "Shelly", "Plug S (Gen1)", null, CompatibleKinds.Plug, Answer.No, Entry.None, [], old, [PlugId]),
            new("shelly|h-t-gen1", "Shelly", "H&T (Gen1)", null, CompatibleKinds.Climate, Answer.No, Entry.None, [], old, ["shelly|h-t-gen3"]),
            new("tasmota|esp32", "Tasmota", "ESP32", null, CompatibleKinds.Plug, Answer.Should, Entry.Plug, [T("Allumer et éteindre"), T("Puissance")], wifi, []),
            new("tasmota|esp8266", "Tasmota", "ESP8266", null, CompatibleKinds.Plug, Answer.No, Entry.None, [], T("Cette puce ne sait pas chiffrer sa liaison d'origine : Kiwibi la refuse."), [PlugId]),

            new(CameraId, "Reolink", "E1 Pro", null, CompatibleKinds.Camera, Answer.Tried, Entry.Camera, [.. seen, T("Personne")], video, []),
            new("onvif|camera", "ONVIF", "RTSP", null, CompatibleKinds.Camera, Answer.Computer, Entry.Camera, seen, video, []),

            .. Brands(CompatibleKinds.Appliance, service, [PlugId], "Bosch", "Siemens", "Neff", "Gaggenau", "Miele", "LG", "Samsung", "Haier", "Candy", "Hoover", "Electrolux", "AEG", "Whirlpool"),
            .. Brands(CompatibleKinds.Coffee, service, [PlugId], "De'Longhi"),
            .. Brands(CompatibleKinds.Robot, app, [], "Roborock", "iRobot", "Ecovacs"),
            .. Brands(CompatibleKinds.Bell, app, [CameraId], "Ring", "Google Nest", "Arlo", "Blink"),
            .. Brands(CompatibleKinds.Heating, service, [], "Netatmo", "tado°"),
        ];
    }

    private static string Slug(string text) => string.Join('-', text.ToLowerInvariant().Split([' ', '&', '(', ')', '\'', '°'], StringSplitOptions.RemoveEmptyEntries));
}
