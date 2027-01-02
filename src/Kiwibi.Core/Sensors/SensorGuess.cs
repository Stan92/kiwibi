using System.Text.RegularExpressions;
using Kiwibi.Core.Search;

namespace Kiwibi.Core.Sensors;

/// <summary>Une valeur vue dans les messages d'un capteur : où, et ce qu'elle a valu.</summary>
/// <param name="Texts">Différentes, la plus récente d'abord.</param>
/// <param name="Numbers">Dans l'ordre où elles sont arrivées ; vide si ce n'est pas un nombre.</param>
public sealed record SeenValue(string Topic, string Path, IReadOnlyList<string> Texts, IReadOnlyList<double> Numbers);

public enum GuessTrust
{
    /// <summary>Kiwibi ne sait pas : proposée à ignorer.</summary>
    None,
    Likely, Sure,
}

public sealed record SensorGuess(ValueRule Rule, GuessTrust Trust, Text? Why = null);

/// <summary>
/// Devine ce que veut dire chaque valeur d'après son nom, celui de ce qui l'entoure, et ce qu'elle vaut. Les mots viennent des
/// formats publiés par Shelly, Tasmota, Zigbee2MQTT et Dragino. Rien n'est enregistré sans qu'une personne confirme.
/// </summary>
public static partial class SensorGuesses
{
    private static readonly Dictionary<string, string> Measures = Words(
        ("temperature", "temperature temp tc tf tempc tempf temperaturec temperaturef celsius fahrenheit"),
        ("humidity", "humidity humidite hum rh relativehumidity"),
        ("battery", "battery batterie batterylevel batterypercent batterypercentage batt bat soc"),
        ("battery_voltage", "batteryvoltage batvoltage vbat batv battv batmv battmv batterymv"),
        ("power", "power apower activepower puissance watt watts"),
        ("energy", "energy energie aenergy kwh consumption consommation"),
        ("voltage", "voltage volt volts tension"),
        ("current", "current courant amperage amps intensite"),
        ("light", "lux illuminance illumination luminosity lightlevel"),
        ("pressure", "pressure pression barometer hpa"),
        ("co2", "co2 eco2 carbondioxide"),
        ("sound", "noise noiselevel bruit decibel db"));

    private static readonly Dictionary<string, string> States = Words(
        ("Opening", "contact door window porte fenetre opening ouverture open opened"),
        ("Presence", "motion occupancy presence mouvement pir occupied"),
        ("Running", "output relay state switch power etat on"),
        ("Alarm", "waterleak leak fuite flood smoke fumee alarm alarme gas tamper carbonmonoxide"));

    /// <summary>Ce qui parle du message ou du capteur, pas de ce qu'il mesure.</summary>
    private static readonly HashSet<string> Technical =
        [.. ("id ts time timestamp systimestamp timestart rssi linkquality lqi snr uptime seq counter count version ver mac ip ssid src dst method minutets channel bssid " +
             "totalstarttime dewpoint tempunit uptimesec heap sleep loadavg factor apparentpower reactivepower yesterday today freq frequency updateavailable online").Split(' ')];

    private static readonly (string On, string Off)[] Pairs =
        [("open", "closed"), ("open", "close"), ("opened", "closed"), ("ouvert", "fermé"), ("ouverte", "fermée"), ("on", "off"), ("true", "false"), ("1", "0"), ("yes", "no"),
         ("oui", "non"), ("detected", "clear"), ("motion", "no_motion"), ("alarm", "normal"), ("wet", "dry")];

    private static Dictionary<string, string> Words(params (string Meaning, string All)[] lists) =>
        lists.SelectMany(l => l.All.Split(' ').Select(w => (Word: w, l.Meaning))).ToDictionary(w => w.Word, w => w.Meaning);

    public static List<SensorGuess> Of(IReadOnlyList<SeenValue> seen)
    {
        var guesses = seen.Select(v => One(v, seen)).ToList();
        var known = new HashSet<string>();
        for (var i = 0; i < guesses.Count; i++)
        {
            var (rule, _, _) = guesses[i];
            if (rule.Use == ValueUse.Ignore) continue;
            // Un Shelly envoie chaque valeur deux fois : sur l'adresse de la mesure, et dans un message général.
            if (!known.Add(PlugOutputs.Of(rule)?.Topic ?? $"{rule.Measure ?? rule.Use.ToString()} {TwoLast(seen[i])}"))
                guesses[i] = Ignored(seen[i], T("La même valeur arrive déjà ailleurs"));
        }
        // « Marche » ne dit pas de quoi : une sortie que l'on sait commander est une prise, numérotée s'il y en a plusieurs.
        var outputs = Enumerable.Range(0, guesses.Count).Where(i => PlugOutputs.Of(guesses[i].Rule) is not null).ToList();
        foreach (var (i, number) in outputs.Select((i, n) => (i, n + 1)))
            guesses[i] = guesses[i] with { Rule = guesses[i].Rule with { Name = outputs.Count > 1 ? $"{T("Prise")} {number}" : T("Prise").ToString() } };
        // Deux températures : chacune prend le nom de ce qui l'entoure.
        foreach (var twins in guesses.Select((g, i) => (Guess: g, Index: i)).Where(g => g.Guess.Rule.Use == ValueUse.Measure)
                     .GroupBy(g => g.Guess.Rule.Measure).Where(g => g.Count() > 1).ToList())
            foreach (var (guess, i) in twins.Skip(1))
                guesses[i] = guess with { Rule = guess.Rule with { Name = Around(seen[i]) } };
        return guesses;
    }

    private static SensorGuess Ignored(SeenValue seen, Text? why = null) => new(new ValueRule(seen.Topic, seen.Path, ValueUse.Ignore), why is null ? GuessTrust.None : GuessTrust.Sure, why);

    private static SensorGuess One(SeenValue seen, IReadOnlyList<SeenValue> all)
    {
        var keys = Keys(seen);
        if (keys.Count == 0) return Ignored(seen);
        var key = keys[^1];
        // « value » ne dit rien : c'est ce qui le contient qui compte.
        var around = keys.Count > 1 ? keys[^2] : "";
        if (key is "value" or "val" or "v" or "level" or "percent" or "total" or "" && around is not "") (key, around) = (around, key);
        if (Technical.Contains(key)) return Ignored(seen, T("Parle du message, pas de ce qu'il mesure"));
        return StateOf(seen, key) ?? MeasureOf(seen, key, around, keys, all) ?? Ignored(seen,
            seen.Numbers.Count >= 3 && seen.Numbers.Zip(seen.Numbers.Skip(1)).All(p => p.Second > p.First && p.First == Math.Floor(p.First))
                ? T("Augmente à chaque message : sans doute un compteur") : null);
    }

    private static SensorGuess? MeasureOf(SeenValue seen, string key, string around, List<string> keys, IReadOnlyList<SeenValue> all)
    {
        if (seen.Numbers.Count == 0) return null;
        var (value, trust) = (seen.Numbers[^1], GuessTrust.Sure);
        var measure = Measures.GetValueOrDefault(key);
        if (measure is null && key is "t" or "h") (measure, trust) = (key == "t" ? "temperature" : "humidity", GuessTrust.Likely);
        if (measure is null) return null;
        if (measure == "battery" && (around is "v" or "voltage" || value > 100)) measure = "battery_voltage";
        if (measure == "voltage" && keys.Any(k => Measures.GetValueOrDefault(k) == "battery")) measure = "battery_voltage";
        // La température d'une prise est celle de son électronique.
        if (measure == "temperature" && keys.Any(k => k is "switch" or "relay" or "esp" or "esp32" or "device")) measure = "chip_temperature";
        // Un même relevé, deux fois : en °C et en °F.
        if (key is "tf" or "tempf" or "temperaturef" or "fahrenheit" && all.Any(o => o != seen && o.Topic == seen.Topic && Parent(o.Path) == Parent(seen.Path)
                && Keys(o) is [.., "tc" or "tempc" or "temperaturec" or "celsius"]))
            return Ignored(seen, T("La même valeur arrive déjà ailleurs"));
        // Le plus grand nombre de 16 bits : ce qu'envoie un capteur dont la sonde extérieure n'est pas branchée.
        if (measure == "temperature" && seen.Numbers.All(n => n is 327.67 or 3276.7 or 32767)) return Ignored(seen, T("Valeur impossible : sans doute aucune sonde branchée"));
        var unit = measure switch
        {
            "temperature" or "chip_temperature" when key.EndsWith("tf") || key is "tempf" or "temperaturef" or "fahrenheit" || Says(seen, all, "tempunit", "F") => "°F",
            "battery_voltage" when value > 100 => "mV",
            "energy" when keys.Contains("aenergy") || keys.Any(k => k.EndsWith("wh") && k != "kwh") => "Wh",
            "pressure" when value > 2000 => "Pa",
            "pressure" when value is > 80 and < 120 => "kPa",
            _ => SensorMeasures.Find(measure)!.Units[0].Unit,
        };
        // Un nom connu, mais une valeur impossible : à regarder de près.
        var rule = new ValueRule(seen.Topic, seen.Path, ValueUse.Measure, measure, Unit: unit);
        return new(rule, SensorReading.Convert(rule, value) is null ? GuessTrust.Likely : trust);
    }

    /// <summary>Un réglage du même message : « TempUnit » vaut « F ».</summary>
    private static bool Says(SeenValue seen, IReadOnlyList<SeenValue> all, string key, string value) =>
        all.Any(o => o.Topic == seen.Topic && o.Texts.Contains(value) && Keys(o) is [.., var last] && last == key);

    private static SensorGuess? StateOf(SeenValue seen, string key)
    {
        var words = seen.Texts.Select(t => t.Trim().ToLowerInvariant()).ToList();
        var pair = Pairs.FirstOrDefault(p => words.All(w => w == p.On || w == p.Off));
        if (pair.On is null) return null;
        var opens = pair.On is "open" or "opened" or "ouvert" or "ouverte";
        var named = Enum.TryParse<ValueUse>(States.GetValueOrDefault(key), out var use);
        // « power: 0 » est une puissance nulle, pas un état.
        if (pair.On == "1" && (!named || Measures.ContainsKey(key))) return null;
        if (opens) use = ValueUse.Opening;
        else if (pair.On is "detected" or "motion" && !named) use = ValueUse.Presence;
        else if (!named) return null;
        // Chez Zigbee2MQTT, « contact: true » veut dire que les deux parties se touchent : la porte est fermée.
        var (on, off) = use == ValueUse.Opening && key == "contact" && !opens ? (pair.Off, pair.On) : pair;
        return new(new ValueRule(seen.Topic, seen.Path, use, On: Written(seen, on), Off: Written(seen, off)),
            opens || use != ValueUse.Running || seen.Texts[0] is "ON" or "OFF" || key is "output" or "relay" ? GuessTrust.Sure : GuessTrust.Likely);
    }

    /// <summary>Comme le capteur l'écrit, s'il l'a déjà écrit ; sinon dans la même casse.</summary>
    private static string Written(SeenValue seen, string word) => seen.Texts.FirstOrDefault(t => SensorReading.SameWord(t, word))
        ?? (seen.Texts[0].All(c => !char.IsLower(c)) ? word.ToUpperInvariant() : word);

    private static string Parent(string path) => path.LastIndexOf('.') is var dot and >= 0 ? path[..dot] : "";

    /// <summary>« sensors/cave » et « Battery.percent » : sensors, cave, battery, percent. Sans chiffres de canal ni ponctuation.</summary>
    private static List<string> Keys(SeenValue seen) =>
        [.. seen.Topic.Split('/').TakeLast(2).Concat(seen.Path.Length == 0 ? [] : seen.Path.Split('.')).Select(Key).Where(k => k.Length > 0)];

    private static string Key(string part) => Probe(part)?.Word ?? Fold(part);

    private static string Fold(string part) => new([.. SearchText.Fold(Channel().Replace(part, "")).Where(char.IsAsciiLetterOrDigit)]);

    /// <summary>« TempC_SHT » et « soil_temperature » : une température ou une humidité, et la sonde qui l'a prise. Rien pour « temperature_offset ».</summary>
    private static (string Word, string Name)? Probe(string part)
    {
        var words = part.Split('_', '-', ' ');
        if (words.Length != 2) return null;
        foreach (var (word, name) in new[] { (words[0], words[1]), (words[1], words[0]) })
            if (Measures.GetValueOrDefault(Fold(word)) is "temperature" or "humidity" && Probes().IsMatch(name)) return (Fold(word), name);
        return null;
    }

    [GeneratedRegex(@"^(sht\d*|ds(18b20)?|ext(ernal)?|int(ernal)?|probe|air|soil|water|ambient|indoor|outdoor|room)$", RegexOptions.IgnoreCase)]
    private static partial Regex Probes();

    [GeneratedRegex(@"[:\[]\d+\]?$")]
    private static partial Regex Channel();

    /// <summary>« temperature:0.tC », où qu'elle soit dans le message.</summary>
    private static string TwoLast(SeenValue seen) => string.Join('.', seen.Topic.Split('/').TakeLast(1).Concat(seen.Path.Split('.', StringSplitOptions.RemoveEmptyEntries)).TakeLast(2));

    /// <summary>« DS18B20 » pour « DS18B20.Temperature », « DS » pour « TempC_DS ».</summary>
    private static string? Around(SeenValue seen)
    {
        var parts = seen.Topic.Split('/').TakeLast(1).Concat(seen.Path.Split('.', StringSplitOptions.RemoveEmptyEntries)).ToList();
        return Probe(parts[^1])?.Name ?? (parts.Count > 1 ? parts[^2] : null);
    }
}
