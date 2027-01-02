namespace Kiwibi.Core.Sensors;

/// <summary>Un capteur, et tout ce que contiennent ses messages gardés.</summary>
public sealed record SensorSample(string Id, string Name, IReadOnlyList<SeenValue> Seen);

/// <summary>Une valeur que plusieurs capteurs envoient, ce que Kiwibi y reconnaît, et des exemples pris chez quelques-uns.</summary>
public sealed record SharedValue(ValueRule Rule, GuessTrust Trust, Text? Why, List<(string Sensor, string Text)> Samples);

/// <summary>Ce qui fait que des capteurs se ressemblent, et comment la règle de l'un s'écrit pour un autre.</summary>
public static class SensorLikeness
{
    private const int MaxSamples = 3;

    private sealed record Said(SeenValue First, List<(SensorSample Sensor, SeenValue Value, SensorGuess Guess)> By);

    /// <summary>Seul le nom du capteur change dans ses adresses : « tele/cave/SENSOR » et « tele/bureau/SENSOR ».</summary>
    private static bool SameShape(string a, string b)
    {
        var (left, right) = (a.Split('/'), b.Split('/'));
        return left.Length == right.Length && left.Zip(right).Count(p => p.First != p.Second) <= 1;
    }

    /// <summary>La même clé : les mêmes valeurs, aux mêmes endroits. Null : rien à lire chez lui.</summary>
    public static string? KeyOf(IReadOnlyList<SeenValue> seen) =>
        seen.Count == 0 ? null : string.Join('\n', seen.Select(v => $"{v.Topic.Split('/').Length} {v.Path}").Distinct().Order(StringComparer.Ordinal));

    /// <summary>Les valeurs d'un groupe. Le sens proposé est celui que le plus de capteurs suggèrent.</summary>
    public static List<SharedValue> Values(IReadOnlyList<SensorSample> sensors) =>
        [.. Gather(sensors).Take(SensorRule.MaxValues).Select(s =>
        {
            var guess = s.By.GroupBy(b => (b.Guess.Rule.Use, b.Guess.Rule.Measure)).MaxBy(g => g.Count())!.First().Guess;
            // Le premier, celui du milieu et le dernier : des endroits différents, donc des valeurs différentes.
            var samples = Enumerable.Range(0, Math.Min(MaxSamples, s.By.Count)).Select(i => s.By[s.By.Count <= MaxSamples ? i : i * (s.By.Count - 1) / (MaxSamples - 1)]);
            return new SharedValue(guess.Rule with { Topic = s.First.Topic }, guess.Trust, guess.Why, [.. samples.Select(b => (b.Sensor.Name, b.Value.Texts[0]))]);
        })];

    /// <summary>
    /// Ce qu'un capteur a de plus que les autres : une valeur que Kiwibi reconnaît chez lui, que la règle ignore ou ne connaît pas, et
    /// que la plupart des autres n'ont pas. Une sonde branchée, par exemple.
    /// </summary>
    public static Dictionary<string, SeenValue> Extras(IReadOnlyList<SensorSample> sensors, IReadOnlyList<ValueRule> rules)
    {
        var extras = new Dictionary<string, SeenValue>();
        foreach (var said in Gather(sensors))
        {
            var rule = Find(rules, said.First.Topic, said.First.Path, r => (r.Topic, r.Path));
            var known = said.By.Where(b => b.Guess.Rule.IsRead).ToList();
            if (rule is null ? known.Count == 0 : rule.Use != ValueUse.Ignore || known.Count * 2 > said.By.Count) continue;
            foreach (var one in known) extras.TryAdd(one.Sensor.Id, one.Value);
        }
        return extras;
    }

    /// <summary>La règle du groupe, aux adresses de ce capteur.</summary>
    /// <param name="relayed">Derrière un serveur LoRaWAN, tous ont les mêmes adresses : une valeur pas encore reçue se lira quand elle viendra.</param>
    public static List<ValueRule> For(IEnumerable<ValueRule> rules, IReadOnlyList<SeenValue> seen, bool relayed) =>
        [.. rules.Select(r => Find(seen, r.Topic, r.Path, v => (v.Topic, v.Path)) is { } here ? r with { Topic = here.Topic, Code = null } : relayed ? r with { Code = null } : null).OfType<ValueRule>()
            .DistinctBy(r => (r.Topic, r.Path))];

    /// <summary>Tout ce que lit cette règle se trouve chez ce capteur.</summary>
    public static bool Fits(SensorRule rule, IReadOnlyList<SeenValue> seen) =>
        rule.Values.All(r => !r.IsRead || Find(seen, r.Topic, r.Path, v => (v.Topic, v.Path)) is not null);

    /// <summary>Ils lisent exactement la même chose, de la même façon.</summary>
    public static bool SameReading(SensorRule a, SensorRule b)
    {
        var (left, right) = (Read(a), Read(b));
        return left.Count == right.Count && left.All(v => Find(right, v.Topic, v.Path, r => (r.Topic, r.Path)) is { } other && v == other with { Topic = v.Topic, Code = v.Code });

        static List<ValueRule> Read(SensorRule rule) => [.. rule.Values.Where(v => v.Use != ValueUse.Ignore)];
    }

    /// <summary>La même adresse d'abord ; sinon, la seule de même forme. Plusieurs possibles : aucune.</summary>
    private static T? Find<T>(IReadOnlyList<T> among, string topic, string path, Func<T, (string Topic, string Path)> of) where T : class
    {
        var here = among.Where(a => of(a).Path == path).ToList();
        if (here.FirstOrDefault(a => of(a).Topic == topic) is { } exact) return exact;
        var alike = here.Where(a => SameShape(of(a).Topic, topic)).Take(2).ToList();
        return alike.Count == 1 ? alike[0] : null;
    }

    private static List<Said> Gather(IReadOnlyList<SensorSample> sensors)
    {
        var all = new List<Said>();
        foreach (var sensor in sensors)
        {
            var mine = new HashSet<Said>();
            foreach (var (value, guess) in sensor.Seen.Zip(SensorGuesses.Of(sensor.Seen)))
            {
                // Une prise à deux sorties écrit deux fois « output » : chacune a sa ligne.
                var said = all.Find(s => s.First.Path == value.Path && s.First.Topic == value.Topic)
                    ?? all.Find(s => s.First.Path == value.Path && !mine.Contains(s) && SameShape(s.First.Topic, value.Topic));
                if (said is null) all.Add(said = new(value, []));
                mine.Add(said);
                said.By.Add((sensor, value, guess));
            }
        }
        return all;
    }
}
