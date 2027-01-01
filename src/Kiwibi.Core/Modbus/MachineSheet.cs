using System.Globalization;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Core.Modbus;

/// <summary>Comment joindre une machine, et ce que veulent dire ses cases. Une description, jamais un programme.</summary>
/// <param name="Line">La ligne du boîtier où elle est branchée, parmi celles qu'il annonce : un adaptateur, ou une adresse du réseau local.</param>
/// <param name="Unit">Son adresse sur cette ligne : plusieurs machines peuvent partager les mêmes fils.</param>
/// <param name="Speed">En bauds. Sans effet sur le réseau.</param>
/// <param name="Parity">« N », « E » ou « O ». Sans effet sur le réseau.</param>
/// <param name="Every">Le temps entre deux lectures, en secondes.</param>
/// <param name="Rule">Ses valeurs, comme celles d'un capteur du commerce ; <see cref="ValueRule.Path"/> est une <see cref="RegisterSpot"/>.</param>
public sealed record MachineSheet(string Line, int Unit, int Speed, string Parity, int StopBits, int Every, SensorRule Rule)
{
    public const int MinEvery = 5, MaxEvery = 3600;
    /// <summary>La norme réserve les autres.</summary>
    public const int MaxUnit = 247;
    public static readonly int[] Speeds = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];
    public static readonly string[] Parities = ["N", "E", "O"];

    /// <summary>Vérifie ce qui vient de l'écran, et donne un code à chaque valeur.</summary>
    /// <param name="before">La description remplacée : une valeur gardée garde sa courbe.</param>
    public static (MachineSheet? Sheet, Text? Error) Check(MachineSheet? given, MachineSheet? before, IReadOnlySet<string> reserved)
    {
        if (given?.Rule is null || string.IsNullOrEmpty(given.Line) || given.Line.Length > 100) return (null, T("Choisissez où la machine est branchée."));
        if (CheckReach(given.Unit, given.Speed, given.Parity, given.StopBits) is { } wrong) return (null, wrong);
        if (given.Every is < MinEvery or > MaxEvery) return (null, T($"Donnez un rythme de {MinEvery} à {MaxEvery} secondes."));
        if (given.Rule.Values is not { } values || values.Any(v => v is null || v.Topic != "" || RegisterSpot.Parse(v.Path) is null))
            return (null, T("Ces valeurs ne se lisent pas."));
        var (rule, error) = SensorRule.Check(given.Rule.Model, values, before?.Rule, reserved);
        return rule is null ? (null, error) : (given with { Rule = rule }, null);
    }

    /// <summary>Ce qu'il faut pour lui poser une question ; null si tout convient.</summary>
    public static Text? CheckReach(int unit, int speed, string? parity, int stopBits) =>
        unit is < 1 or > MaxUnit ? T($"L'adresse d'une machine va de 1 à {MaxUnit}.")
        : !Speeds.Contains(speed) || !Parities.Contains(parity) || stopBits is not (1 or 2) ? T("Ces réglages de liaison n'existent pas.")
        : null;

    /// <summary>Ce que la machine annonce à Kiwibi, comme une carte.</summary>
    public DeviceContract ToContract()
    {
        var contract = SensorContract.Of(Rule, new HashSet<string>());
        if (Rule.Model is not null) return contract with { Model = Model };
        var texts = contract.Texts!["en"];
        texts[TextKeys.Name] = T("Machine").In("en");
        return contract with { Model = Model, Name = T("Machine").In(Language.French) };
    }

    /// <summary>Le modèle écrit dans le contrat de toute machine.</summary>
    public const string Model = "machine";

    private IEnumerable<(ValueRule Value, RegisterSpot Spot)> Wanted =>
        Rule.Values.Where(v => v.Use != ValueUse.Ignore).Select(v => (v, RegisterSpot.Parse(v.Path)!));

    /// <summary>Les questions à lui poser à chaque passage.</summary>
    public List<RegisterBlock> Blocks() => RegisterBlock.Of(Wanted.Select(w => w.Spot));

    /// <summary>Les mêmes, une par valeur : quand la machine refuse une question à cause d'une seule de ses cases.</summary>
    public List<RegisterBlock> Spots() => [.. Wanted.Select(w => new RegisterBlock(w.Spot.Area, w.Spot.Address, w.Spot.Count)).Distinct()];

    /// <summary>Ce que ses réponses apprennent. Une question restée sans réponse ne dit rien de ses valeurs.</summary>
    public SensorReadings Read(IReadOnlyDictionary<RegisterBlock, ushort[]> answers)
    {
        var read = new SensorReadings([], []);
        foreach (var (value, spot) in Wanted)
        {
            var (block, words) = answers.FirstOrDefault(a => a.Key.Area == spot.Area && spot.Address >= a.Key.Start && spot.Address + spot.Count <= a.Key.Start + a.Value.Length);
            if (block is null || spot.Read(words.AsSpan(spot.Address - block.Start)) is not { } number) continue;
            SensorReading.Take(read, value, new FoundValue(value.Path, number.ToString(CultureInfo.InvariantCulture), number));
        }
        return read;
    }

    /// <summary>Ses états, comme les éléments d'une carte.</summary>
    public Element[] Elements(SensorReadings read) =>
    [
        .. Rule.Values.Where(v => v.IsState).Select(v => (Value: v, State: SensorStates.Of(v.Use))).Select(v => new Element(v.Value.Code!, v.State.Kind, v.Value.Name!,
            State: read.States.TryGetValue(v.Value.Code!, out var now) ? new() { [v.State.State] = now } : null)),
    ];
}
