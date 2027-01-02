using System.Globalization;
using System.Text.Json;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Core.Modbus;

/// <summary>Une valeur qu'une fiche sait lire.</summary>
/// <param name="Name">Son nom dans la fiche, presque toujours en anglais.</param>
/// <param name="Group">« Measurements », « Energy »… Null : aucun.</param>
/// <param name="Rule">Comment la lire, et ce que Kiwibi en propose.</param>
/// <param name="Chosen">À cocher d'avance : une mesure courante, et la première de sa sorte.</param>
public sealed record ModelValue(string Name, string? Group, ValueRule Rule, bool Chosen);

/// <summary>
/// La fiche d'un modèle de machine, au format « .mbmap » version 2 : comment la joindre, et ce que veulent dire ses cases.
/// Écrite par d'autres : tout ce qui ne se comprend pas est laissé de côté.
/// </summary>
/// <param name="Controls">Ce que la fiche dit que l'on peut régler. Des propositions : la personne choisit, et donne ses limites.</param>
public sealed record MachineModel(string Name, int Unit, int Speed, string Parity, int StopBits, List<ModelValue> Values, List<MachineControl> Controls)
{
    private const int MaxName = 60;
    /// <summary>De quoi démarrer ; la personne en coche d'autres.</summary>
    private const int MaxChosen = 6;

    /// <summary>Null si ce texte n'est pas une fiche.</summary>
    public static MachineModel? Read(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "model") is not { } model || !root.TryGetProperty("registers", out var registers)) return null;
            var (values, controls) = (new List<ModelValue>(), new List<MachineControl>());
            foreach (var register in registers.EnumerateArray())
            {
                if (ReadValue(root, register) is { } value && values.All(v => v.Rule.Path != value.Rule.Path)) values.Add(value);
                if (ReadControl(root, register) is { } control && controls.All(c => c.Spot != control.Spot)) controls.Add(control);
            }
            return new MachineModel(model!.StartsWith(Text(root, "vendor") ?? "", StringComparison.OrdinalIgnoreCase) ? model : $"{Text(root, "vendor")} {model}", Within(Whole(root, "unit_id") ?? 1, 1, MachineSheet.MaxUnit),
                Whole(root, "baudrate") is { } speed && MachineSheet.Speeds.Contains(speed) ? speed : 9600,
                Text(root, "parity") is { } parity && MachineSheet.Parities.Contains(parity) ? parity : "E", Whole(root, "stopbits") == 2 ? 2 : 1, Choose(values), controls);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static List<ModelValue> Choose(List<ModelValue> values)
    {
        var chosen = new HashSet<string>();
        // Seule de sa sorte, « Température » suffit : le nom anglais de la fiche n'apprendrait rien de plus.
        var alone = values.Where(v => v.Chosen).GroupBy(v => v.Rule.Measure!).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        return
        [
            .. values.Select(v => v with
            {
                Chosen = v.Chosen && chosen.Count < MaxChosen && chosen.Add(v.Rule.Measure!),
                Rule = v.Chosen && alone.Contains(v.Rule.Measure!) ? v.Rule with { Name = null } : v.Rule,
            }),
        ];
    }

    private static (string Name, RegisterSpot Spot)? ReadSpot(JsonElement root, JsonElement register)
    {
        if (Text(register, "name") is not { } name || Whole(register, "address") is not { } address) return null;
        // Un texte, un morceau de case ou une puissance de dix rangée ailleurs : Kiwibi ne sait pas encore les lire.
        if (register.TryGetProperty("bits", out _) || register.TryGetProperty("scale_factor", out _)) return null;
        if (Area(Text(register, "area")) is not { } area || Shape(Text(register, "type")) is not { } shape) return null;
        var spot = new RegisterSpot(area, address - (Whole(root, "address_base") ?? 0), shape, Order(root, register, shape), shape == RegisterShape.Bit ? Whole(register, "bit") ?? 0 : 0);
        return RegisterSpot.Parse(spot.ToString()) == spot ? (name.Length > MaxName ? name[..MaxName] : name, spot) : null;
    }

    private static MachineControl? ReadControl(JsonElement root, JsonElement register)
    {
        if (Text(register, "access") is not ("W" or "RW") || ReadSpot(root, register) is not var (name, spot)) return null;
        // La changer ferait disparaître la machine : elle répondrait à une autre adresse, ou à une autre vitesse.
        if (Has(name, "address", "baud", "parity", "stop bit", "slave", "unit id", "station", "modbus", "communication")) return null;
        if (spot.Area == RegisterArea.Coil) return new(spot.ToString(), name, ControlKind.Switch);
        if (spot.Area != RegisterArea.Holding || spot.Shape == RegisterShape.Bit) return null;
        var (factor, add) = (Number(register, "scale") ?? 1, Number(register, "offset") ?? 0);
        if (!double.IsFinite(factor) || factor == 0 || !double.IsFinite(add)) return null;
        var unit = Text(register, "unit") is { Length: <= 12 } given ? Same(given) : null;
        var (min, max) = Limits(Number(register, "write_min"), Number(register, "write_max"), factor, add);
        return new(spot.ToString(), name, ControlKind.Number, unit, factor, add, min, max);
    }

    /// <summary>Les fiches ne disent pas si leurs limites sont celles de la case ou de la valeur : Kiwibi propose les plus étroites.</summary>
    private static (double? Min, double? Max) Limits(double? min, double? max, double factor, double add)
    {
        if (min is not { } low || max is not { } high || !(low < high)) return (null, null);
        var (one, other) = (Math.Round(low * factor + add, 6), Math.Round(high * factor + add, 6));
        var cells = (Min: Math.Min(one, other), Max: Math.Max(one, other));
        return cells.Max - cells.Min < high - low ? cells : (low, high);
    }

    private static ModelValue? ReadValue(JsonElement root, JsonElement register)
    {
        if (Text(register, "access") == "W" || ReadSpot(root, register) is not var (name, spot)) return null;
        var shape = spot.Shape;
        var group = Text(register, "group");
        if (shape == RegisterShape.Bit)
        {
            var use = Has(name, "alarm", "fault", "error", "failure", "trip") ? ValueUse.Alarm : ValueUse.Running;
            return new(name, group, new ValueRule("", spot.ToString(), use, Name: name, On: "1", Off: "0"), false);
        }
        var (factor, add) = (Number(register, "scale") ?? 1, Number(register, "offset") ?? 0);
        if (!double.IsFinite(factor) || factor == 0 || !double.IsFinite(add)) return null;
        var unit = Text(register, "unit") is { Length: <= 12 } given ? given : null;
        var measure = MeasureOf(name, unit);
        var rule = new ValueRule("", spot.ToString(), ValueUse.Measure, measure?.Code, name, measure is null ? unit : Same(unit!), Decimals(shape, factor), factor, add, Sentinel(root, Text(register, "type")!));
        // Une valeur que l'on peut écrire est plus souvent un réglage qu'une mesure.
        return new(name, group, rule, measure is not null && Text(register, "access") != "RW");
    }

    /// <summary>L'unité dit presque tout ; le nom départage les « % » et les pressions, dont beaucoup ne sont pas celle de l'air.</summary>
    private static SensorMeasure? MeasureOf(string name, string? unit)
    {
        var code = Same(unit ?? "") switch
        {
            "°C" or "°F" or "K" => "temperature",
            "W" or "kW" => "power",
            "kWh" or "Wh" => "energy",
            "V" or "mV" => Has(name, "battery") ? "battery_voltage" : "voltage",
            "A" or "mA" => "current",
            "lux" => "light",
            "%" => Has(name, "humid", "rh") ? "humidity" : Has(name, "battery", "soc") ? "battery" : null,
            "ppm" => Has(name, "co2", "co₂", "carbon dioxide") ? "co2" : null,
            "dB" => Has(name, "noise", "sound") ? "sound" : null,
            "hPa" or "Pa" or "kPa" or "mmHg" => Has(name, "barom", "atmosph") ? "pressure" : null,
            _ => null,
        };
        return SensorMeasures.Find(code) is { } known && known.Units.Any(u => u.Unit == Same(unit!)) ? known : null;
    }

    private static string Same(string unit) => unit switch { "lx" or "Lux" => "lux", "dB(A)" or "dBA" => "dB", "%RH" => "%", "degC" or "℃" => "°C", "degF" or "℉" => "°F", _ => unit };

    private static bool Has(string name, params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>0,01 donne deux décimales ; un nombre à virgule n'en dit rien.</summary>
    private static int Decimals(RegisterShape shape, double factor) =>
        shape is RegisterShape.Float32 or RegisterShape.Float64 ? 2 : Math.Abs(factor) >= 1 ? 0 : Math.Min(3, (int)Math.Ceiling(-Math.Log10(Math.Abs(factor)) - 1e-9));

    /// <summary>Ce qu'écrit la machine quand elle n'a rien mesuré.</summary>
    private static double? Sentinel(JsonElement root, string type)
    {
        if (!root.TryGetProperty("sentinels", out var all) || all.ValueKind != JsonValueKind.Object || !all.TryGetProperty(type, out var table)) return null;
        foreach (var entry in table.EnumerateObject())
        {
            if (Long(entry.Name) is not { } raw) continue;
            // « 0x7FFF » s'écrit comme les cases ; un nombre négatif aussi, en complément à deux.
            return type switch { "int16" => unchecked((short)raw), "int32" => unchecked((int)raw), _ => raw };
        }
        return null;
    }

    private static RegisterArea? Area(string? word) => word switch
    {
        "input" => RegisterArea.Input, "holding" => RegisterArea.Holding, "coil" => RegisterArea.Coil, "discrete" => RegisterArea.Discrete, _ => null,
    };

    private static RegisterShape? Shape(string? word) => word switch
    {
        "bool" => RegisterShape.Bit,
        "int16" => RegisterShape.Int16, "uint16" => RegisterShape.UInt16,
        "int32" => RegisterShape.Int32, "uint32" => RegisterShape.UInt32, "float32" => RegisterShape.Float32,
        "int64" => RegisterShape.Int64, "uint64" => RegisterShape.UInt64, "float64" => RegisterShape.Float64,
        _ => null,
    };

    private static RegisterOrder Order(JsonElement root, JsonElement register, RegisterShape shape)
    {
        if (shape == RegisterShape.Bit) return RegisterOrder.Usual;
        var bytes = (Text(register, "byte_order") ?? Text(root, "byte_order")) == "little";
        var words = shape is not (RegisterShape.Int16 or RegisterShape.UInt16) && (Text(register, "word_order") ?? Text(root, "word_order")) == "little";
        return (words, bytes) switch { (true, true) => RegisterOrder.Both, (true, _) => RegisterOrder.Words, (_, true) => RegisterOrder.Bytes, _ => RegisterOrder.Usual };
    }

    private static int Within(int value, int min, int max) => value < min || value > max ? min : value;

    private static string? Text(JsonElement from, string key) =>
        from.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text ? text : null;

    private static double? Number(JsonElement from, string key) => from.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    /// <summary>Un entier s'écrit 1040, « 1040 » ou « 0x0410 ».</summary>
    private static int? Whole(JsonElement from, string key) => !from.TryGetProperty(key, out var value) ? null
        : value.ValueKind == JsonValueKind.Number ? value.TryGetInt32(out var number) ? number : null
        : value.ValueKind == JsonValueKind.String && Long(value.GetString()!) is { } read and >= int.MinValue and <= int.MaxValue ? (int)read : null;

    private static long? Long(string text) =>
        text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? unchecked((long)hex) : null
        : long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;
}
