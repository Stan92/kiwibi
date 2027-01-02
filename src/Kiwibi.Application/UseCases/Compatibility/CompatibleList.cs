using Kiwibi.Application.Machines;
using Kiwibi.Core.Compatibility;
using Kiwibi.Core.Search;

namespace Kiwibi.Application.Compatibility;

/// <summary>
/// Le catalogue « Est-ce que ça marche avec Kiwibi ? », gardé dans le programme : notre petite liste, les appareils Zigbee
/// (liste tirée de zigbee-herdsman-converters, licence MIT, tenue à jour par l'administration) et les machines Modbus que
/// ce serveur sait ouvrir.
/// </summary>
public sealed class CompatibleList(IReadOnlyList<ModelFound> machines)
{
    /// <param name="Name">Sa marque et son modèle, sans accents ni majuscules.</param>
    /// <param name="All">Tout ce qui permet de le trouver, en français et en anglais.</param>
    private sealed record Line(CompatibleDevice Device, string Name, string Model, string All);

    /// <summary>Remplacée d'un coup : une recherche en cours finit avec la liste où elle a commencé.</summary>
    private volatile Lazy<List<Line>> _lines = new(() => Build(CompatibleFile.BuiltIn(), machines));

    public int Count => _lines.Value.Count;

    public IEnumerable<CompatibleDevice> All => _lines.Value.Select(l => l.Device);

    /// <summary>Prend cette liste d'appareils Zigbee ; null : celle livrée avec Kiwibi. Illisible, elle est refusée.</summary>
    public void Use(string[]? zigbee)
    {
        var built = Build(zigbee ?? CompatibleFile.BuiltIn(), machines);
        _lines = new(built);
    }

    private static List<Line> Build(string[] zigbee, IReadOnlyList<ModelFound> machines) =>
        [.. OwnCompatible.All.Concat(zigbee.Select(ZigbeeCompatible.Read)).Concat(Modbus(machines)).Select(Index)];

    public CompatibleDevice? Find(string? id) => All.FirstOrDefault(d => d.Id == id);

    /// <summary>Chaque mot tapé s'y trouve. La référence exacte d'abord, puis ceux dont le nom répond, puis les autres.</summary>
    public List<CompatibleDevice> Search(string text)
    {
        var words = SearchText.Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? [] :
        [
            .. _lines.Value.Where(l => words.All(l.All.Contains))
                .OrderBy(l => words.Contains(l.Model) ? 0 : words.All(l.Name.Contains) ? 1 : 2).Select(l => l.Device),
        ];
    }

    private static Line Index(CompatibleDevice d)
    {
        var said = new[] { d.Kind.Name, d.Kind.Words }.OfType<Text>().SelectMany(t => new[] { t.In(Language.French), t.In(Language.English) });
        var name = SearchText.Fold($"{d.Brand} {d.Model}");
        return new(d, name, SearchText.Fold(d.Model), SearchText.Fold($"{name} {d.About} {d.Entry} {string.Join(' ', said)}"));
    }

    private static IEnumerable<CompatibleDevice> Modbus(IReadOnlyList<ModelFound> machines)
    {
        var why = T("Il parle Modbus : un petit ordinateur, avec un adaptateur RS485 ou par le réseau, lit ses valeurs.");
        Text[] does = [T("Les valeurs de sa notice, déjà décrites")];
        return machines.Select(m => new CompatibleDevice($"modbus|{m.Id}", m.Vendor, m.Model, m.About, CompatibleKinds.Machine, Answer.Computer, Entry.Machine, does, why, []));
    }
}
