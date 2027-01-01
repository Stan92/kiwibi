using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Core.Zigbee;

/// <summary>Traduit entre les mots de Zigbee2MQTT et ceux de Kiwibi : « brightness: 127 » est une luminosité de 50 %.</summary>
public static class ZigbeeWords
{
    private const string On = "on", Brightness = "brightness", White = "white", Color = "color", Value = "value";
    private const string Light = "light", Plug = "switch";
    /// <summary>Le temps laissé à un appareil pour annoncer qu'il a obéi.</summary>
    private const int Lifetime = 90;

    /// <summary>« light_1 », « switch_2 » : ses ampoules et ses prises, dans l'ordre de la liste.</summary>
    public static List<(string Id, ZigbeeSwitch Switch)> Named(IEnumerable<ZigbeeSwitch> switches) =>
        [.. switches.GroupBy(s => s.IsLight).SelectMany(g => g.Select((s, i) => ($"{(g.Key ? Light : Plug)}_{i + 1}", s)))];

    /// <summary>Le même contrat que celui d'une carte : le reste de Kiwibi n'a rien à apprendre.</summary>
    public static DeviceContract Contract(ZigbeeDevice device, SensorRule rule, IReadOnlySet<string> common)
    {
        var contract = SensorContract.Of(rule, common);
        var name = string.Join(' ', new[] { device.Vendor, device.Model }.OfType<string>());
        var (kinds, texts) = (new List<ElementKind>(contract.Kinds ?? []), new Dictionary<string, string>(contract.Texts?.GetValueOrDefault("en") ?? []));
        foreach (var group in device.Switches.GroupBy(s => s.IsLight))
        {
            var (code, word) = group.Key ? (Light, T("Ampoule")) : (Plug, T("Prise"));
            var orders = new List<Order> { Setting(On, T("Allumée"), new(Value, "", ParameterKind.Switch, true, null, null, [])) };
            if (group.Any(s => s.Brightness is not null)) orders.Add(Setting(Brightness, T("Luminosité"), new(Value, "", ParameterKind.Number, true, 1, 100, [], "%")));
            var whites = group.Where(s => s.White is not null).ToList();
            if (whites.Count > 0)
                orders.Add(Setting(White, T("Blanc"), new(Value, "", ParameterKind.Number, true,
                    Math.Ceiling(1e6 / whites.Max(s => s.MaxMired)), Math.Floor(1e6 / whites.Min(s => s.MinMired)), [], "K")));
            if (group.Any(s => s.Color is not null)) orders.Add(Setting(Color, T("Couleur"), new(Value, "", ParameterKind.Color, true, null, null, [])));
            kinds.Add(new ElementKind(code, word.In(Language.French), null, [.. orders], Category: group.Key ? Categories.Light : "plug"));
            texts[TextKeys.OfKind(code)] = word.In("en");

            Order Setting(string order, Text title, OrderParameter parameter)
            {
                texts[CatalogNames.OfOrder(Elements.OrderCode(code, order))] = title.In("en");
                return new Order(order, title.In(Language.French), Lifetime, false, [parameter with { Name = title.In(Language.French) }]);
            }
        }
        return contract with
        {
            Model = "zigbee", Name = name.Length == 0 ? T("Appareil Zigbee").In(Language.French) : name, Maker = device.Vendor,
            Kinds = kinds.Count == 0 ? null : [.. kinds],
            Category = device.Switches.Length == 0 ? contract.Category : device.Switches.Any(s => s.IsLight) ? Categories.Light : "plug",
            Texts = texts.Count == 0 ? null : new() { ["en"] = texts },
        };
    }

    /// <summary>Le contenu de la commande à écrire, ou null si cette ampoule ne sait pas le faire.</summary>
    public static string? Write(ZigbeeSwitch target, string code, string value)
    {
        var number = double.TryParse(value, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : (double?)null;
        var (key, content) = (code, number) switch
        {
            (On, _) when value is "on" or "off" => (target.State, Raw(value == "on" ? target.On : target.Off)),
            (Brightness, > 0 and <= 100) when target.Brightness is { } name => (name, (JsonNode)Math.Max(1, (int)Math.Round(number!.Value * target.MaxBrightness / 100))),
            (White, > 0) when target.White is { } name => (name, (JsonNode)Math.Clamp((int)Math.Round(1e6 / number!.Value), target.MinMired, target.MaxMired)),
            (Color, _) when target.Color is { } name && value.Length == 6 && value.All(char.IsAsciiHexDigit) => (name, new JsonObject { ["hex"] = $"#{value}" }),
            _ => ("", null),
        };
        return content is null ? null : new JsonObject { [key] = content }.ToJsonString();

        static JsonNode Raw(string word) => word switch { "true" => true, "false" => false, _ => word };
    }

    /// <summary>Les réglages qu'annonce ce message, sous les noms de Kiwibi. Null : il ne parle pas de cette ampoule.</summary>
    public static Dictionary<string, string>? Read(ZigbeeSwitch source, ReadOnlyMemory<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var state = new Dictionary<string, string>();
            if (root.TryGetProperty(source.State, out var on))
            {
                var word = on.ValueKind == JsonValueKind.String ? on.GetString() : on.GetRawText();
                if (word == source.On) state[On] = "on";
                else if (word == source.Off) state[On] = "off";
            }
            if (Number(root, source.Brightness) is { } level) state[Brightness] = Whole(Math.Clamp(level * 100 / source.MaxBrightness, 1, 100));
            // Blanc ou couleur, jamais les deux : Zigbee2MQTT donne aussi le blanc le plus proche d'une couleur.
            var mode = root.TryGetProperty("color_mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            if (source.Color is not null && mode is ("xy" or "hs") && root.TryGetProperty(source.Color, out var tint)
                && Number(tint, "x") is { } x && Number(tint, "y") is { } y) { if (Hex(x, y) is { } hex) state[Color] = hex; }
            else if (mode is null or "color_temp" && Number(root, source.White) is > 0 and var mired)
                state[White] = Whole(Math.Clamp(1e6 / mired, Math.Ceiling(1e6 / source.MaxMired), Math.Floor(1e6 / source.MinMired)));
            return state.Count == 0 ? null : state;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>L'appareil a-t-il fait ce qu'on lui demandait ? Ses unités ne sont pas les nôtres : à un arrondi près.</summary>
    public static bool Reached(string code, string wanted, IReadOnlyDictionary<string, string> state)
    {
        if (!state.TryGetValue(code, out var now)) return false;
        if (code == Color) return Convert.FromHexString(now).Zip(Convert.FromHexString(wanted)).All(c => Math.Abs(c.First - c.Second) <= 24);
        if (code is not (Brightness or White)) return now == wanted;
        var (a, b) = (double.Parse(now, CultureInfo.InvariantCulture), double.Parse(wanted, CultureInfo.InvariantCulture));
        return Math.Abs(a - b) <= (code == White ? b * 0.02 : 1);
    }

    private static string Whole(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

    private static double? Number(JsonElement parent, string? name) =>
        name is not null && parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;

    /// <summary>Une teinte « xy », à pleine intensité. Les mêmes coefficients que Zigbee2MQTT, à l'envers.</summary>
    private static string? Hex(double x, double y)
    {
        if (x is < 0 or > 1 || y is <= 0 or > 1) return null;
        var (bigX, bigZ) = (x / y, (1 - x - y) / y);
        double[] linear =
        [
            bigX * 1.656492 - 0.354851 - bigZ * 0.255038,
            -bigX * 0.707196 + 1.655397 + bigZ * 0.036152,
            bigX * 0.051713 - 0.121364 + bigZ * 1.011530,
        ];
        var top = linear.Max();
        if (!(top > 0)) return null;
        return string.Concat(linear.Select(c => Math.Max(0, c) / top).Select(c => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055)
            .Select(c => ((int)Math.Round(Math.Clamp(c, 0, 1) * 255)).ToString("x2")));
    }
}
