using System.Text.Json;

namespace Kiwibi.Core.Messages;

/// <summary>
/// La puce d'une carte et ce qui a servi à compiler son programme (SDK 0.11.0). Seule l'administration de Kiwibi
/// les montre : rien ici ne va dans l'application des clients.
/// </summary>
/// <param name="Chip">« ESP32-C6 ».</param>
/// <param name="Idf">La version d'ESP-IDF, « v6.1.1 ».</param>
/// <param name="Built">Le jour de la compilation.</param>
public sealed record DeviceHardware(string? Chip, string? Revision, int? Cores, int? FlashMb, string? Idf, DateOnly? Built)
{
    private const int MaxLength = 40;

    /// <summary>Le bloc « hardware » de l'état. Une valeur illisible est écartée ; null s'il n'en reste aucune.</summary>
    public static DeviceHardware? Read(JsonElement status)
    {
        if (!status.TryGetProperty("hardware", out var hardware) || hardware.ValueKind != JsonValueKind.Object) return null;
        int? Whole(string name, int max) =>
            hardware.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
                && number > 0 && number <= max ? number : null;
        var read = new DeviceHardware(Clean(hardware, "chip"), Clean(hardware, "revision"), Whole("cores", 64), Whole("flash_mb", 1024),
            Clean(hardware, "idf"), DateOnly.TryParseExact(Clean(hardware, "built"), "yyyy-MM-dd", out var built) ? built : null);
        return read == new DeviceHardware(null, null, null, null, null, null) ? null : read;
    }

    /// <summary>Un texte court sur une ligne, ou null.</summary>
    internal static string? Clean(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var text = string.Concat(value.GetString()!.Where(c => !char.IsControl(c))).Trim();
        return text.Length == 0 ? null : text.Length > MaxLength ? text[..MaxLength] : text;
    }
}

/// <summary>Combien d'objets de cette marque et de ce modèle sont derrière la carte. Jamais lesquels, ni leur nom.</summary>
public sealed record DeviceSensor(string? Maker, string? Model, int Count)
{
    /// <summary>Les modèles que donne une liste d'éléments déjà vérifiée ; un objet qui n'en donne pas n'est pas compté.</summary>
    public static DeviceSensor[] Read(ReadOnlyMemory<byte> elements)
    {
        if (elements.IsEmpty) return [];
        using var document = JsonDocument.Parse(elements);
        return [.. document.RootElement.EnumerateArray()
            .Select(e => (Maker: DeviceHardware.Clean(e, "maker"), Model: DeviceHardware.Clean(e, "model")))
            .Where(m => m.Maker is not null || m.Model is not null)
            .GroupBy(m => m).Select(g => new DeviceSensor(g.Key.Maker, g.Key.Model, g.Count()))
            .OrderBy(s => s.Maker, StringComparer.Ordinal).ThenBy(s => s.Model, StringComparer.Ordinal)];
    }
}
