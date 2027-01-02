using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kiwibi.Core.Sensors;

/// <summary>Une valeur trouvée dans un message, avant de savoir ce qu'elle veut dire.</summary>
/// <param name="Number">Null si ce n'est pas un nombre.</param>
public sealed record FoundValue(string Path, string Text, double? Number);

/// <summary>Ce qu'un message a donné, une fois lu d'après la règle.</summary>
/// <param name="Measures">Par code, dans l'unité de Kiwibi.</param>
/// <param name="States">Par identifiant d'élément : « open », « on », ou un mot tel quel.</param>
/// <param name="At">L'heure de la mesure, si le message la donne.</param>
public sealed record SensorReadings(Dictionary<string, double> Measures, Dictionary<string, string> States, DateTimeOffset? At = null)
{
    public bool IsEmpty => Measures.Count == 0 && States.Count == 0;
}

/// <summary>Lit les messages d'un capteur du commerce : du JSON ou une valeur seule. Rien de ce qu'il envoie n'est sûr.</summary>
public static partial class SensorReading
{
    public const int MaxPath = 200;
    private const int MaxFound = 200;
    private const int MaxItems = 16;
    private const int MaxText = 60;

    /// <summary>Toutes les valeurs d'un message, aplaties : « capteur.temp », « phases[0].power ».</summary>
    public static List<FoundValue> Find(byte[] payload)
    {
        var found = new List<FoundValue>();
        var raw = RawText.Of(payload);
        if (raw.Form == RawForm.Binary) return found;
        if (raw.Form == RawForm.Text)
        {
            if (Plain("", raw.Text.Trim().Trim('"')) is { } only) found.Add(only);
            return found;
        }
        using var json = JsonDocument.Parse(payload);
        Walk(json.RootElement, "", found);
        return found;
    }

    private static void Walk(JsonElement node, string path, List<FoundValue> found)
    {
        if (found.Count >= MaxFound || path.Length > MaxPath) return;
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var item in node.EnumerateObject()) Walk(item.Value, path.Length == 0 ? item.Name : $"{path}.{item.Name}", found);
                break;
            case JsonValueKind.Array:
                foreach (var (item, i) in node.EnumerateArray().Take(MaxItems).Select((item, i) => (item, i))) Walk(item, $"{path}[{i}]", found);
                break;
            case JsonValueKind.Number when node.TryGetDouble(out var number) && double.IsFinite(number):
                found.Add(new(path, node.GetRawText(), number));
                break;
            case JsonValueKind.True or JsonValueKind.False:
                found.Add(new(path, node.GetRawText(), null));
                break;
            case JsonValueKind.String when Text(node) is { } text && Plain(path, text.Trim()) is { } read:
                found.Add(read);
                break;
        }
    }

    /// <summary>Null : le texte contient une séquence Unicode impossible.</summary>
    private static string? Text(JsonElement node)
    {
        try { return node.GetString(); }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Un texte court. « 21.4 », « 21,4 » et « 21.4 °C » sont aussi des nombres ; « 3f2a » n'en est pas un.</summary>
    private static FoundValue? Plain(string path, string text)
    {
        if (text.Length is 0 or > MaxText || text.Contains('\0')) return null;
        var match = Number().Match(text);
        return new(path, text, match.Success
            && double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number : null);
    }

    [GeneratedRegex(@"^([+-]?\d+(?:[.,]\d+)?(?:[eE][+-]?\d+)?)(?:\s*(?:°\s?[CF]|[CFKWVA%]|k[Ww]h?|Wh|m[VA]|ppm|lux|lx|[hk]?Pa|d[Bb]))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>Ce que ce message apprend. Une valeur absente n'est pas une erreur : un capteur écrit souvent en plusieurs fois.</summary>
    public static SensorReadings Read(SensorRule rule, string topic, byte[] payload)
    {
        var read = new SensorReadings([], []);
        var wanted = rule.Values.Where(v => v.IsRead && v.Topic == topic).ToList();
        // Une prise dit l'état de sa sortie dans plusieurs messages : tous comptent, pas seulement celui qui a été choisi.
        var outputs = rule.Values.Where(v => v.Topic != topic).Select(v => (v.Code, Output: PlugOutputs.Of(v))).Where(v => v.Output is not null).ToList();
        if (wanted.Count == 0 && outputs.Count == 0) return read;
        // Deux fois la même clé dans un objet : la dernière, comme presque partout.
        var found = new Dictionary<string, FoundValue>();
        foreach (var one in Find(payload)) found[one.Path] = one;
        if (outputs.Count > 0)
        {
            var said = PlugOutputs.Read(topic, found.Values);
            foreach (var (code, output) in outputs)
                if (said.TryGetValue(output!.Topic, out var on)) read.States[code!] = on ? "on" : "off";
        }
        foreach (var value in wanted)
        {
            if (found.TryGetValue(value.Path, out var given)) Take(read, value, given);
        }
        return rule.Values.FirstOrDefault(v => v.Use == ValueUse.Moment && v.Topic == topic) is { } moment && found.TryGetValue(moment.Path, out var written)
            ? read with { At = RelayedMessages.ReadTime(written.Text) } : read;
    }

    /// <summary>Range cette valeur d'après sa règle, qui a un code ; sans effet si elle ne dit rien.</summary>
    public static void Take(SensorReadings read, ValueRule value, FoundValue given)
    {
        if (value.Use == ValueUse.Measure)
        {
            if (given.Number is { } number && Convert(value, number) is { } measured) read.Measures[value.Code!] = measured;
        }
        else if (StateOf(value, given.Text) is { } state) read.States[value.Code!] = state;
    }

    /// <summary>Dans l'unité de Kiwibi ; null si le capteur n'avait rien mesuré, ou se trompe.</summary>
    public static double? Convert(ValueRule value, double number)
    {
        if (number == value.Skip) return null;
        var known = SensorMeasures.Find(value.Measure);
        var unit = known?.Units.FirstOrDefault(u => u.Unit == value.Unit) ?? new MeasureUnit("");
        // Sans cela, 214 × 0,1 donnerait 21,400000000000002.
        var result = Math.Round(number * value.Factor * unit.Scale + unit.Shift + value.Add, 6);
        return double.IsFinite(result) && !(result < known?.Min) && !(result > known?.Max) ? result : null;
    }

    private static string? StateOf(ValueRule value, string text)
    {
        if (value.Use == ValueUse.Text) return text;
        var state = SensorStates.Of(value.Use);
        // Un mot que personne n'a expliqué ne dit rien : l'état d'avant reste.
        return SameWord(text, value.On) ? state.On : SameWord(text, value.Off) ? state.Off : null;
    }

    public static bool SameWord(string? a, string? b) => a is not null && b is not null && a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Le rythme d'un capteur : quand son silence devient anormal.</summary>
public static class SensorRhythm
{
    public const int Shortest = 15, Longest = 7 * 24 * 60;
    /// <summary>Tant qu'on ne le connaît pas : une journée.</summary>
    public const int Unknown = 24 * 60;

    /// <summary>Les silences que l'on peut choisir, en minutes.</summary>
    public static bool IsValid(int minutes) => minutes is >= Shortest and <= Longest;

    /// <summary>En minutes : deux fois son plus long silence récent. Trop peu de messages : <see cref="Unknown"/>.</summary>
    /// <param name="times">L'heure de ses derniers messages.</param>
    public static int Limit(IReadOnlyCollection<DateTimeOffset> times)
    {
        // Plusieurs messages à la suite n'en font qu'un : un Shelly en écrit un par mesure.
        var heard = new List<DateTimeOffset>();
        foreach (var at in times.Order())
            if (heard.Count == 0 || at - heard[^1] >= TimeSpan.FromSeconds(30)) heard.Add(at);
        if (heard.Count < 4) return Unknown;
        var longest = heard.Zip(heard.Skip(1), (a, b) => (b - a).TotalMinutes).Max();
        return Math.Clamp((int)Math.Ceiling(longest * 2), Shortest, 3 * 24 * 60);
    }
}
