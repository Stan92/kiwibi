using System.Text.Json;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Core.Zigbee;

/// <summary>Pourquoi un appareil de Zigbee2MQTT ne peut pas entrer dans Kiwibi.</summary>
public enum ZigbeeLimit
{
    None,
    /// <summary>Zigbee2MQTT lui-même ne le connaît pas : ses valeurs sont devinées.</summary>
    Unsupported,
    /// <summary>Une serrure, une alarme : jamais.</summary>
    Refused,
    /// <summary>Rien que Kiwibi sache lire pour l'instant : un bouton, un volet.</summary>
    Unknown,
}

/// <summary>Une ampoule ou une prise, parmi ce que porte un appareil : une prise double en a deux.</summary>
/// <param name="Part">Ce qui la distingue (« l1 »). Null : elle est seule.</param>
/// <param name="State">Le nom de sa marche dans les messages, puis ce qu'elle y écrit.</param>
/// <param name="Brightness">Le nom de son intensité, de 0 à <paramref name="MaxBrightness"/>. Null : elle n'en a pas.</param>
/// <param name="White">Le nom de sa température de blanc, en mireds : plus c'est grand, plus c'est chaud.</param>
public sealed record ZigbeeSwitch(
    bool IsLight, string? Part, string State, string On, string Off, string? Brightness = null, int MaxBrightness = 254,
    string? White = null, int MinMired = 0, int MaxMired = 0, string? Color = null);

/// <summary>Un appareil de la liste de Zigbee2MQTT.</summary>
/// <param name="Ieee">Son adresse Zigbee : son identité. Le nom, lui, peut changer.</param>
/// <param name="Name">Le nom donné dans Zigbee2MQTT : le début de l'adresse de ses messages.</param>
/// <param name="Values">Ce qu'il mesure ou signale, décrit comme pour un capteur du commerce.</param>
public sealed record ZigbeeDevice(
    string Ieee, string Name, string? Vendor, string? Model, ZigbeeLimit Limit, ValueRule[] Values, ZigbeeSwitch[] Switches);

/// <summary>Lit la liste des appareils de Zigbee2MQTT (« bridge/devices »). Rien de ce qu'elle contient n'est sûr.</summary>
public static class ZigbeeList
{
    public const int MaxDevices = 300;
    public const int MaxName = 200;
    private const int MaxText = 60;
    private const int MaxSwitches = 8;

    private static readonly string[] Forbidden = ["lock", "alarm_control_panel"];

    /// <summary>Ses noms de mesures, quand ils ne sont pas déjà ceux de Kiwibi.</summary>
    private static readonly Dictionary<string, string> Measures = new()
    {
        ["illuminance"] = "light", ["illuminance_lux"] = "light", ["noise"] = "sound", ["device_temperature"] = "chip_temperature",
    };

    private static readonly Dictionary<string, ValueUse> States = new()
    {
        ["contact"] = ValueUse.Opening, ["occupancy"] = ValueUse.Presence, ["presence"] = ValueUse.Presence,
        ["water_leak"] = ValueUse.Alarm, ["smoke"] = ValueUse.Alarm, ["gas"] = ValueUse.Alarm, ["carbon_monoxide"] = ValueUse.Alarm,
        ["tamper"] = ValueUse.Alarm, ["battery_low"] = ValueUse.Alarm, ["vibration"] = ValueUse.Alarm,
    };

    private static readonly Dictionary<string, Text> Names = new()
    {
        ["water_leak"] = T("Fuite d'eau"), ["smoke"] = T("Fumée"), ["gas"] = T("Gaz"), ["carbon_monoxide"] = T("Monoxyde de carbone"),
        ["tamper"] = T("Boîtier ouvert"), ["battery_low"] = T("Pile faible"), ["vibration"] = T("Vibration"),
    };

    /// <summary>Le nom d'une alerte : « water_leak_zone_1 » est une fuite d'eau. Null : ce n'en est pas une.</summary>
    public static Text? AlarmName(string path) => Names.FirstOrDefault(n => path == n.Key || path.StartsWith(n.Key + '_')).Value;

    /// <summary>Null : ce n'est pas une liste. Un appareil illisible est seulement laissé de côté.</summary>
    public static List<ZigbeeDevice>? Read(ReadOnlyMemory<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            return [.. document.RootElement.EnumerateArray().Select(ReadOne).OfType<ZigbeeDevice>().DistinctBy(d => d.Ieee).Take(MaxDevices)];
        }
        // InvalidOperationException : un texte contient une séquence Unicode impossible.
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>« 0x00158d0001a2b3c4 », et rien d'autre : cette adresse sert ensuite à écrire celle d'une commande.</summary>
    public static bool IsIeee(string? text) => text is { Length: 18 } && text.StartsWith("0x") && text.AsSpan(2).IndexOfAnyExcept("0123456789abcdef") < 0;

    private static ZigbeeDevice? ReadOne(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || Word(item, "type") == "Coordinator") return null;
        if (Word(item, "ieee_address") is not { } ieee || !IsIeee(ieee) || Word(item, "friendly_name", MaxName) is not { } name) return null;
        var definition = item.TryGetProperty("definition", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;
        var (vendor, model) = (Word(definition, "vendor"), Word(definition, "model"));
        ZigbeeDevice Without(ZigbeeLimit limit) => new(ieee, name, vendor, model, limit, [], []);

        if (!IsTrue(item, "supported") || definition.ValueKind != JsonValueKind.Object) return Without(ZigbeeLimit.Unsupported);
        var exposes = Items(definition, "exposes").ToList();
        if (exposes.Any(e => Forbidden.Contains(Word(e, "type")))) return Without(ZigbeeLimit.Refused);

        var switches = exposes.Select(Switch).OfType<ZigbeeSwitch>().DistinctBy(s => s.State).Take(MaxSwitches).ToArray();
        var values = exposes.Select(Value).OfType<ValueRule>().DistinctBy(v => v.Path).ToList();
        // La pile en pourcentage dit déjà qu'elle est faible.
        if (values.Any(v => v.Measure == "battery")) values.RemoveAll(v => v.Path == "battery_low");
        // « voltage » est celle de la pile quand il y en a une, celle du secteur sinon.
        if (values.Any(v => v.Measure == "battery"))
            values = [.. values.Select(v => v.Measure == "voltage" ? v with { Measure = "battery_voltage" } : v)];
        // Seulement sa pile : on ne saurait rien en faire d'utile.
        return switches.Length == 0 && values.All(v => v.Measure is "battery" or "battery_voltage" || v.Path is "battery_low" or "tamper")
            ? Without(ZigbeeLimit.Unknown) : new(ieee, name, vendor, model, ZigbeeLimit.None, [.. values.Take(SensorRule.MaxRead)], switches);
    }

    private static ZigbeeSwitch? Switch(JsonElement expose)
    {
        var type = Word(expose, "type");
        if (type is not ("light" or "switch")) return null;
        var features = Items(expose, "features").Where(f => (Access(f) & 3) == 3).ToList();   // se lit et se commande
        JsonElement Find(params string[] names) => features.FirstOrDefault(f => names.Contains(Word(f, "name")));
        var state = Find("state");
        if (Word(state, "property") is not { } property || Raw(state, "value_on") is not { } on || Raw(state, "value_off") is not { } off) return null;
        var found = new ZigbeeSwitch(type == "light", Word(expose, "endpoint"), property, on, off);
        if (!found.IsLight) return found;

        var (bright, white, color) = (Find("brightness"), Find("color_temp"), Find("color_xy", "color_hs"));
        if (Word(bright, "property") is { } brightness && Whole(bright, "value_max") is > 0 and var top) found = found with { Brightness = brightness, MaxBrightness = top };
        if (Word(white, "property") is { } temperature && Whole(white, "value_min") is > 0 and var low && Whole(white, "value_max") is { } high && high > low)
            found = found with { White = temperature, MinMired = low, MaxMired = high };
        return Word(color, "property") is { } tint ? found with { Color = tint } : found;
    }

    private static ValueRule? Value(JsonElement expose)
    {
        if ((Access(expose) & 1) == 0 || Word(expose, "category") == "config" || Word(expose, "property") is not { } path) return null;
        if (Word(expose, "name") is not { } name) return null;
        var part = Word(expose, "endpoint");
        switch (Word(expose, "type"))
        {
            case "numeric" when SensorMeasures.Find(Measures.GetValueOrDefault(name, name)) is { } known:
                var unit = Word(expose, "unit")?.Replace("lx", "lux");
                return known.Units.Any(u => u.Unit == unit) ? new("", path, ValueUse.Measure, known.Code, part, unit, known.Decimals) : null;
            case "binary" when States.TryGetValue(name, out var use) && Raw(expose, "value_on") is { } on && Raw(expose, "value_off") is { } off:
                var label = Names.GetValueOrDefault(name)?.ToString();
                return new("", path, use, Name: part is null ? label : $"{label ?? SensorStates.Of(use).Name.ToString()} {part}", On: on, Off: off);
            default: return null;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object) : [];

    private static bool IsTrue(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    private static int Access(JsonElement expose) => Whole(expose, "access") ?? 0;

    private static int? Whole(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static string? Word(JsonElement parent, string name, int max = MaxText) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { Length: > 0 } text && text.Length <= max && !text.Any(char.IsControl) ? text : null;

    /// <summary>« ON », ou « true » : tel que les messages l'écriront.</summary>
    private static string? Raw(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetRawText() : Word(parent, name);
}
