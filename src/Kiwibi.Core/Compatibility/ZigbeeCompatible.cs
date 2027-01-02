using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;

namespace Kiwibi.Core.Compatibility;

/// <summary>
/// Les appareils Zigbee, d'après une ligne du fichier fait par Documentation/outils/catalogue : marque, modèle, phrase,
/// limite, ce qu'il fait. Chacun y est déjà passé par <see cref="ZigbeeList"/> : rien n'est promis que Kiwibi ne sache lire.
/// </summary>
public static class ZigbeeCompatible
{
    /// <summary>Les appareils qu'une personne a vraiment fait marcher : « marque|modèle ». Tenu à la main, jamais par l'outil.</summary>
    private static readonly HashSet<string> Tried = [];

    public static int TriedCount => Tried.Count;

    private static readonly Dictionary<string, Text> Orders = new()
    {
        ["lamp"] = T("Allumer et éteindre"), ["switch"] = T("Allumer et éteindre"), ["brightness"] = T("Luminosité"),
        ["white"] = T("Blanc chaud ou froid"), ["color"] = T("Couleur"), ["opening"] = T("Porte ou fenêtre ouverte"), ["presence"] = T("Présence"),
    };

    /// <summary>Des détails qui n'aident pas à choisir.</summary>
    private static readonly string[] Silent = ["chip_temperature", "battery_voltage"];

    public static CompatibleDevice Read(string line)
    {
        var parts = line.Split('\t');
        var (brand, model, about, limit, does) = (parts[0], parts[1], parts[2], parts[3], parts[4].Split(',', StringSplitOptions.RemoveEmptyEntries));
        var key = $"{brand}|{model}";
        Text[] said = [.. does.Select(Name).OfType<Text>().DistinctBy(t => t.In(Language.French))];
        // Rien d'autre que la chaleur de sa puce : personne ne l'achète pour ça.
        if (limit == "" && said.Length == 0) limit = "unknown";
        CompatibleDevice Found(CompatibleKind kind, Answer answer, Text why) =>
            new($"zigbee|{key}", brand, model, about, kind, answer, answer == Answer.No ? Entry.None : Entry.Zigbee, said, why, []);

        return limit switch
        {
            "refused" => Found(CompatibleKinds.Lock, Answer.No, T("Kiwibi ne commande ni les serrures ni les alarmes, par prudence.")),
            "unknown" => Found(KindOf(about), Answer.No, T("Kiwibi ne sait pas encore se servir de cette sorte d'appareil Zigbee.")),
            _ => Found(KindOf(does, about), Tried.Contains(key) ? Answer.Tried : Answer.Computer,
                T("Il parle Zigbee : une petite antenne l'écoute, et un petit ordinateur toujours allumé transmet à Kiwibi.")),
        };
    }

    /// <summary>Null : rien à en dire. Un mot inconnu est une erreur du fichier, vue par les essais.</summary>
    private static Text? Name(string does) => Silent.Contains(does) ? null
        : Orders.GetValueOrDefault(does) ?? SensorMeasures.Find(does)?.Name ?? ZigbeeList.AlarmName(does)
        ?? throw new InvalidDataException($"Mot inconnu dans la liste Zigbee : {does}");

    private static CompatibleKind KindOf(string[] does, string about)
    {
        bool Any(params string[] names) => does.Any(d => names.Any(d.StartsWith));
        return Any("lamp") ? CompatibleKinds.Lamp
            : Any("switch") ? Says(about, "plug", "socket", "outlet") ? CompatibleKinds.Plug : CompatibleKinds.Module
            : Any("water_leak") ? CompatibleKinds.Leak
            : Any("smoke", "gas", "carbon_monoxide") ? CompatibleKinds.Smoke
            : Any("opening") ? CompatibleKinds.Opening
            : Any("presence") ? CompatibleKinds.Presence
            : Any("temperature", "humidity") ? CompatibleKinds.Climate
            : Any("power", "energy") ? CompatibleKinds.Meter : CompatibleKinds.Sensor;
    }

    /// <summary>De ceux que Kiwibi ne lit pas, seule leur phrase dit ce que c'est.</summary>
    private static CompatibleKind KindOf(string about) =>
        Says(about, "thermostat", "radiator", "valve", "heating") ? CompatibleKinds.Heating
        : Says(about, "blind", "curtain", "shade", "shutter", "roller", "cover", "tubular") ? CompatibleKinds.Blind
        : Says(about, "remote", "button", "switch", "scene", "knob", "keypad", "dimmer", "rocker") ? CompatibleKinds.Button
        : CompatibleKinds.Other;

    private static bool Says(string about, params string[] words) => words.Any(w => about.Contains(w, StringComparison.OrdinalIgnoreCase));
}
