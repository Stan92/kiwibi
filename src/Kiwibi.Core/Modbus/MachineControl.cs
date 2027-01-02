using System.Globalization;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Search;

namespace Kiwibi.Core.Modbus;

/// <summary>Un interrupteur, un bouton, ou un nombre à régler.</summary>
public enum ControlKind { Switch, Button, Number }

/// <summary>
/// Ce que l'on a permis d'écrire dans une machine : une seule case, et les seules valeurs qu'elle peut recevoir. Le boîtier
/// refait chaque vérification : Kiwibi ne peut rien écrire d'autre.
/// </summary>
/// <param name="Spot">Une <see cref="RegisterSpot"/> des tables « contacts » ou « réglages » : les deux autres ne s'écrivent pas.</param>
/// <param name="Factor">Comme pour une mesure : 0,1 si la machine écrit 45 pour 4,5.</param>
/// <param name="Min">Obligatoire pour un nombre, comme <paramref name="Max"/>.</param>
/// <param name="On">Ce qu'attend la machine pour « en marche », ou pour un appui.</param>
/// <param name="Automated">Les automatismes peuvent s'en servir.</param>
/// <param name="Assisted">Kiwa peut la proposer. La personne donne toujours son accord.</param>
/// <param name="Code">Donné par Kiwibi, et gardé ensuite.</param>
public sealed record MachineControl(
    string Spot, string Name, ControlKind Kind, string? Unit = null, double Factor = 1, double Add = 0, double? Min = null, double? Max = null,
    int On = 1, int Off = 0, bool Automated = false, bool Assisted = false, string? Code = null)
{
    public const int Most = 20;
    private const int MaxName = 60;
    /// <summary>Au-delà, la commande est perdue : une machine ne doit pas bouger longtemps après qu'on l'a demandé.</summary>
    private const int Lifetime = 90;
    /// <summary>Le nom du seul paramètre de ces ordres.</summary>
    public const string Value = "value";

    private RegisterSpot At => RegisterSpot.Parse(Spot)!;

    /// <summary>Vérifie ce qui vient de l'écran, et donne un code à chaque commande. Une case gardée garde le sien.</summary>
    public static (MachineControl[]? Controls, Text? Error) Check(IReadOnlyList<MachineControl>? given, IReadOnlyList<MachineControl>? before)
    {
        if (given is null) return ([], null);
        if (given.Count > Most) return (null, T($"{Most} commandes au plus par machine."));
        if (given.Any(c => c?.Spot is null || !Enum.IsDefined(c.Kind))) return (null, T("Cette commande ne se lit pas."));
        if (given.DistinctBy(c => c.Spot).Count() != given.Count) return (null, T("Une même case ne se commande pas de deux façons."));
        var taken = new HashSet<string>();
        var kept = new List<MachineControl>();
        foreach (var one in given)
        {
            var (clean, error) = one.Clean();
            if (clean is null) return (null, error);
            var old = before?.FirstOrDefault(b => b.Spot == clean.Spot && b.Kind == clean.Kind)?.Code;
            kept.Add(clean with { Code = old is not null && taken.Add(old) ? old : null });
        }
        return ([.. kept.Select(c => c.Code is not null ? c : c with { Code = NewCode(c.Name, taken) })], null);
    }

    private (MachineControl? Control, Text? Error) Clean()
    {
        var name = new string([.. (Name ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c))]).Trim();
        if (name.Length is 0 or > MaxName) return (null, T("Donnez un nom à chaque commande."));
        if (RegisterSpot.Parse(Spot) is not { } spot) return (null, T("Cette commande ne se lit pas."));
        // Un seul bit d'une case : l'écrire demanderait de réécrire les quinze autres, que la machine change peut-être au même instant.
        if (spot.Area is not (RegisterArea.Coil or RegisterArea.Holding) || spot is { Area: RegisterArea.Holding, Shape: RegisterShape.Bit })
            return (null, T($"« {name} » : cette case ne s'écrit pas."));
        if (Kind != ControlKind.Number)
        {
            var bare = new MachineControl(Spot, name, Kind, On: On, Off: Off, Automated: Automated, Assisted: Assisted);
            if (spot.Write(On) is null || Kind == ControlKind.Switch && spot.Write(Off) is null) return (null, T($"« {name} » : cette case ne peut pas contenir cette valeur."));
            return Kind == ControlKind.Switch && On == Off ? (null, T($"« {name} » : marche et arrêt ne peuvent pas s'écrire pareil.")) : (bare, null);
        }
        if (spot.Area == RegisterArea.Coil) return (null, T($"« {name} » : cette case ne connaît que marche et arrêt."));
        if (!double.IsFinite(Factor) || Factor == 0 || !double.IsFinite(Add)) return (null, T("Un nombre de la correction ne convient pas."));
        if (Min is not { } min || Max is not { } max || !double.IsFinite(min) || !double.IsFinite(max)) return (null, T($"« {name} » : donnez ses deux limites."));
        if (min >= max) return (null, T($"« {name} » : le minimum doit être plus petit que le maximum."));
        if (spot.Write(Raw(min)) is null || spot.Write(Raw(max)) is null) return (null, T($"« {name} » : cette case ne peut pas contenir ces limites."));
        var unit = Unit?.Trim();
        if (unit?.Length > 12) return (null, T("L'unité dépasse 12 caractères."));
        return (new(Spot, name, Kind, unit?.Length > 0 ? unit : null, Factor, Add, min, max, Automated: Automated, Assisted: Assisted), null);
    }

    private double Raw(double value) => At.Shape is RegisterShape.Float32 or RegisterShape.Float64 ? (value - Add) / Factor : Math.Round((value - Add) / Factor, MidpointRounding.AwayFromZero);

    private double Real(double raw) => Math.Round(raw * Factor + Add, 6);

    /// <summary>Ce qu'il faut écrire pour cette demande. Null : elle est refusée.</summary>
    /// <param name="given">« on », « off », ou un nombre. Ignoré pour un bouton.</param>
    public ushort[]? Write(string? given)
    {
        switch (Kind)
        {
            case ControlKind.Button: return At.Write(On);
            case ControlKind.Switch: return given switch { "on" => At.Write(On), "off" => At.Write(Off), _ => null };
            default:
                if (!double.TryParse(given, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !(value >= Min && value <= Max)) return null;
                // L'arrondi à ce que sait écrire la machine ne doit pas faire sortir des limites.
                var raw = Raw(value);
                return Real(raw) >= Min - 1e-6 && Real(raw) <= Max + 1e-6 ? At.Write(raw) : null;
        }
    }

    /// <summary>La valeur du moment, comme l'écrit une commande. Null : la case contient autre chose, ou c'est un bouton.</summary>
    public string? Show(ReadOnlySpan<ushort> words) => Kind == ControlKind.Button || At.Read(words) is not { } raw ? null
        : Kind == ControlKind.Number ? Real(raw).ToString(CultureInfo.InvariantCulture)
        : raw == On ? "on" : raw == Off ? "off" : null;

    /// <summary>Comme l'ordre d'une carte.</summary>
    internal Order ToOrder() => new(Code!, Name, Lifetime, false,
        Kind == ControlKind.Button ? [] : [new OrderParameter(Value, Name, Kind == ControlKind.Number ? ParameterKind.Number : ParameterKind.Switch, true, Min, Max, [], Unit)],
        Warning.In(Language.French), Group.In(Language.French))
    { Manual = !Automated, Unassisted = !Assisted };

    internal static readonly Text Warning = T("la machine va changer de réglage. Assurez-vous que personne n'y travaille.");
    internal static readonly Text Group = T("Commandes de la machine");

    /// <summary>« Température voulue » donne « set_temperature_voulue ».</summary>
    private static string NewCode(string name, HashSet<string> taken)
    {
        var word = new string([.. SearchText.Fold(name).Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) ? c : '_')]).Trim('_');
        while (word.Contains("__")) word = word.Replace("__", "_");
        var wanted = word.Length == 0 ? "set" : $"set_{(word.Length > 30 ? word[..30].Trim('_') : word)}";
        var code = wanted;
        for (var n = 2; !taken.Add(code); n++) code = $"{wanted}_{n}";
        return code;
    }
}
