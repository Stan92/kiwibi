using System.Globalization;
using System.Text.Json;

namespace Kiwibi.Core.Ai;

/// <param name="Facts">Ce qui vaut pour toute la liste (période, total…), écrit au-dessus du tableau.</param>
/// <param name="Rows">Une cellule par colonne : texte, nombre, booléen, ou null si la ligne n'a pas cette valeur.</param>
public sealed record ExportTable(List<(string Label, object? Value)> Facts, List<string> Headers, List<object?[]> Rows);

/// <summary>
/// Ce qu'une lecture de Kiwa devient dans une feuille : sa plus longue liste d'objets fait le tableau, ses valeurs seules
/// passent au-dessus. Un objet dans une ligne donne une colonne par valeur (« lieu.nom ») ; une liste, une seule case.
/// </summary>
public static class ExportTables
{
    /// <summary>Le nombre de lignes d'une feuille : au-delà, Excel lui-même devient lent à ouvrir.</summary>
    public const int MaxRows = 50_000;

    /// <summary>Le titre d'une colonne : celui donné par Kiwa, ou la clé rendue lisible (« lastSeen » : « Last seen »).</summary>
    public static ExportTable From(JsonElement result, IReadOnlyDictionary<string, string>? labels = null)
    {
        var facts = new List<(string, object?)>();
        JsonElement? list = null;
        if (result.ValueKind == JsonValueKind.Array) list = result;
        else if (result.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in result.EnumerateObject())
            {
                if (IsTable(property.Value))
                {
                    if (list is null || property.Value.GetArrayLength() > list.Value.GetArrayLength()) list = property.Value;
                }
                else if (property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null))
                    facts.Add((Label(property.Name, labels), Value(property.Value)));
            }
        }

        var headers = new List<string>();
        var rows = new List<Dictionary<string, object?>>();
        foreach (var item in list?.EnumerateArray() ?? default)
        {
            if (rows.Count == MaxRows) break;
            var row = new Dictionary<string, object?>();
            Flatten(item, "", row);
            foreach (var key in row.Keys) if (!headers.Contains(key)) headers.Add(key);
            rows.Add(row);
        }
        return new ExportTable(facts, [.. headers.Select(h => Label(h, labels))],
            [.. rows.Select(r => headers.Select(h => r.GetValueOrDefault(h)).ToArray())]);
    }

    private static bool IsTable(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(i => i.ValueKind == JsonValueKind.Object);

    private static void Flatten(JsonElement value, string prefix, Dictionary<string, object?> row)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            row[prefix.Length == 0 ? "value" : prefix] = Value(value);
            return;
        }
        foreach (var property in value.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
            if (property.Value.ValueKind == JsonValueKind.Object) Flatten(property.Value, key, row);
            else if (property.Value.ValueKind != JsonValueKind.Null) row[key] = Value(property.Value);
        }
    }

    private static object? Value(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.TryGetInt64(out var whole) ? whole : value.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => string.Join(" ; ", value.EnumerateArray().Select(Text)),
        JsonValueKind.Object => Text(value),
        _ => null,
    };

    /// <summary>Une valeur dans une seule case : « nom : Serre, valeur : 21,5 » pour un objet.</summary>
    private static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => string.Join(", ", value.EnumerateObject()
            .Where(p => p.Value.ValueKind != JsonValueKind.Null).Select(p => $"{p.Name}: {Text(p.Value)}")),
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(Text)),
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetDouble().ToString(CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static string Label(string key, IReadOnlyDictionary<string, string>? labels)
    {
        if (labels?.TryGetValue(key, out var given) == true && given.Trim() is { Length: > 0 } label) return label;
        // « lastSeen.at » : « Last seen at ».
        var words = new List<char>();
        foreach (var c in key.Replace('.', ' '))
        {
            if (char.IsUpper(c) && words.Count > 0 && words[^1] != ' ') words.Add(' ');
            words.Add(words.Count == 0 ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
        }
        return new string([.. words]);
    }

    /// <summary>Un nom de feuille qu'Excel accepte : 31 caractères, sans [ ] : * ? / \, et pas deux fois le même.</summary>
    public static string SheetName(string? wanted, ICollection<string> taken)
    {
        var name = new string([.. (wanted ?? "").Where(c => !"[]:*?/\\".Contains(c) && !char.IsControl(c))]).Trim().Trim('\'');
        if (name.Length == 0) name = "Feuille";
        if (name.Length > 31) name = name[..31].TrimEnd();
        var unique = name;
        for (var n = 2; taken.Any(t => t.Equals(unique, StringComparison.OrdinalIgnoreCase)); n++)
            unique = $"{(name.Length > 27 ? name[..27] : name)} ({n})";
        taken.Add(unique);
        return unique;
    }
}
