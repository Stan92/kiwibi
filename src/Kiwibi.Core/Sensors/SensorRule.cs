using System.Text.Json.Serialization;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Search;

namespace Kiwibi.Core.Sensors;

/// <summary>Ce que Kiwibi fait d'une valeur : un nombre devient une mesure, le reste un état (« porte ouverte »).</summary>
public enum ValueUse
{
    Ignore, Measure,
    /// <summary>Ouvert ou fermé.</summary>
    Opening,
    /// <summary>Quelqu'un, ou personne.</summary>
    Presence,
    /// <summary>En marche, ou à l'arrêt.</summary>
    Running,
    /// <summary>Un problème, ou rien : une fuite d'eau, de la fumée.</summary>
    Alarm,
    /// <summary>Un mot montré tel quel.</summary>
    Text,
    /// <summary>L'heure de la mesure : elle range les autres valeurs du même message.</summary>
    Moment,
}

/// <summary>Ce que veut dire une valeur d'un capteur du commerce. Une description, jamais un programme.</summary>
/// <param name="Topic">L'adresse MQTT du message où elle se trouve.</param>
/// <param name="Path">Son chemin dans le message (« capteur.temp ») ; vide si le message n'est que cette valeur.</param>
/// <param name="Measure">Pour une mesure : un code de <see cref="SensorMeasures"/> ; null, une mesure propre à ce capteur.</param>
/// <param name="Name">Pour une mesure connue, de quoi la distinguer d'une autre (« Frigo ») ; sinon, son nom.</param>
/// <param name="Unit">L'unité dans laquelle le capteur l'écrit.</param>
/// <param name="Factor">Multiplie ce qu'écrit le capteur, avant de changer d'unité : 0,1 s'il écrit 214 pour 21,4.</param>
/// <param name="Add">S'ajoute au résultat : de quoi corriger un capteur qui se trompe toujours d'autant.</param>
/// <param name="Skip">Ce qu'il écrit quand il n'a rien mesuré : -999.</param>
/// <param name="On">Ce qu'il écrit pour « ouvert », « oui », « en marche ».</param>
/// <param name="Off">Ce qu'il écrit pour le contraire.</param>
/// <param name="Code">Donné par Kiwibi, et gardé ensuite : le code de la mesure, ou l'identifiant de l'état.</param>
public sealed record ValueRule(
    string Topic, string Path, ValueUse Use, string? Measure = null, string? Name = null, string? Unit = null, int Decimals = 1,
    double Factor = 1, double Add = 0, double? Skip = null, string? On = null, string? Off = null, string? Code = null)
{
    [JsonIgnore] public bool IsState => IsRead && Use != ValueUse.Measure;
    /// <summary>Elle donne une mesure ou un état.</summary>
    [JsonIgnore] public bool IsRead => Use is not (ValueUse.Ignore or ValueUse.Moment);
    /// <summary>La même valeur du même message, quoi qu'on en fasse.</summary>
    public bool Same(ValueRule other) => Topic == other.Topic && Path == other.Path;
}

/// <summary>Tout ce que Kiwibi sait lire d'un capteur du commerce, avec ce qu'une personne lui a dit d'ignorer.</summary>
/// <param name="Model">Le nom donné à ce modèle. Null : aucun.</param>
public sealed record SensorRule(string? Model, ValueRule[] Values)
{
    public const int MaxRead = 32;
    public const int MaxValues = 200;
    private const int MaxText = 60;

    /// <summary>
    /// Vérifie ce qui vient de l'écran, et donne un code à chaque valeur. Une valeur gardée avec le même sens garde le
    /// sien : sa courbe continue.
    /// </summary>
    /// <param name="reserved">Les codes du vocabulaire commun : une mesure propre à ce capteur n'en prend pas un.</param>
    public static (SensorRule? Rule, Text? Error) Check(string? model, IReadOnlyList<ValueRule>? given, SensorRule? before, IReadOnlySet<string> reserved)
    {
        if (given is null || given.Count > MaxValues || given.Any(v => v.Topic is null || v.Path is null || v.Topic.Length > 500 || v.Path.Length > SensorReading.MaxPath))
            return (null, T("Ces valeurs ne se lisent pas."));
        if (given.DistinctBy(v => (v.Topic, v.Path)).Count() != given.Count) return (null, T("Une valeur est donnée deux fois."));
        if (given.All(v => !v.IsRead)) return (null, T("Dites ce que veut dire au moins une valeur."));
        if (given.Count(v => v.IsRead) > MaxRead) return (null, T($"{MaxRead} valeurs au plus par capteur : ignorez les moins utiles."));
        if (given.Where(v => v.Use == ValueUse.Moment).GroupBy(v => v.Topic).Any(g => g.Count() > 1)) return (null, T("Une seule heure par message."));

        var taken = new HashSet<string>();
        var cleaned = new List<ValueRule>();
        foreach (var value in given)
        {
            var (clean, error) = Clean(value);
            if (error is not null) return (null, error);
            // Le code d'avant, si cette valeur a toujours le même sens et le même nom.
            var old = before?.Values.FirstOrDefault(b => b.Same(clean!) && b.Use == clean!.Use && b.Measure == clean.Measure && b.Name == clean.Name)?.Code;
            if (old is not null) taken.Add(old);
            cleaned.Add(clean! with { Code = old });
        }
        return (new SensorRule(Line(model), [.. cleaned.Select(v => !v.IsRead || v.Code is not null ? v : v with { Code = NewCode(v, taken, reserved) })]), null);
    }

    private static (ValueRule? Value, Text? Error) Clean(ValueRule value)
    {
        var bare = new ValueRule(value.Topic, value.Path, value.Use);
        var name = Line(value.Name);
        if (!Enum.IsDefined(value.Use)) return (null, T("Ces valeurs ne se lisent pas."));
        if (!value.IsRead) return (bare, null);
        if (value.IsState)
        {
            bare = bare with { Name = name ?? SensorStates.Of(value.Use).Name.ToString() };
            if (value.Use == ValueUse.Text) return (bare, null);
            var (on, off) = (Line(value.On), Line(value.Off));
            if (on is null) return (null, T($"« {bare.Name} » : dites ce qu'écrit le capteur."));
            return SensorReading.SameWord(on, off) ? (null, T($"« {bare.Name} » : les deux états ne peuvent pas s'écrire pareil.")) : (bare with { On = on, Off = off }, null);
        }
        if (!double.IsFinite(value.Factor) || value.Factor == 0 || !double.IsFinite(value.Add) || value.Skip is { } skip && !double.IsFinite(skip))
            return (null, T("Un nombre de la correction ne convient pas."));
        bare = bare with { Factor = value.Factor, Add = value.Add, Skip = value.Skip, Name = name };
        if (value.Measure is { } code)
        {
            if (SensorMeasures.Find(code) is not { } known) return (null, T("Mesure inconnue."));
            return known.Units.Any(u => u.Unit == value.Unit) ? (bare with { Measure = code, Unit = value.Unit, Decimals = known.Decimals }, null)
                : (null, T($"« {known.Name} » : choisissez une unité."));
        }
        if (name is null) return (null, T("Donnez un nom à chaque mesure."));
        var unit = Line(value.Unit);
        if (unit?.Length > 12) return (null, T("L'unité dépasse 12 caractères."));
        return value.Decimals is < 0 or > 6 ? (null, T("Donnez de 0 à 6 décimales.")) : (bare with { Unit = unit, Decimals = value.Decimals }, null);
    }

    /// <summary>« temperature », puis « temperature.frigo » pour la seconde : elles partagent alors leur nom et leur unité.</summary>
    private static string NewCode(ValueRule value, HashSet<string> taken, IReadOnlySet<string> reserved)
    {
        var word = Word(value.Name);
        var wanted = value.IsState ? $"{SensorStates.Of(value.Use).Kind}_1"
            : value.Measure is not { } known ? reserved.Contains(word ?? "value") || SensorMeasures.Find(word) is not null ? $"own_{word}" : word ?? "value"
            : word is null ? known : $"{known}.{word}";
        for (var n = 2; !taken.Add(wanted); n++)
            wanted = value.IsState ? $"{SensorStates.Of(value.Use).Kind}_{n}" : value.Measure is { } measure ? $"{measure}.{word ?? "n"}{n}" : $"{word ?? "value"}_{n}";
        return wanted;
    }

    /// <summary>« Frigo du bas » donne « frigo_du_bas » : court, pour tenir après « battery_voltage. ».</summary>
    private static string? Word(string? name)
    {
        var word = new string([.. SearchText.Fold(name ?? "").Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) ? c : '_')]).Trim('_');
        while (word.Contains("__")) word = word.Replace("__", "_");
        if (word.Length > 16) word = word[..16].Trim('_');
        return word.Length == 0 ? null : DeviceMessages.IsName(word) ? word : $"n{word}";
    }

    /// <summary>Une ligne, sans caractère de commande ; vide : null.</summary>
    private static string? Line(string? text)
    {
        var line = new string([.. (text ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c))]).Trim();
        return line.Length == 0 ? null : line.Length > MaxText ? line[..MaxText] : line;
    }
}
