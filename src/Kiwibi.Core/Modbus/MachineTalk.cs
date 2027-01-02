using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kiwibi.Core.Modbus;

/// <summary>Une ligne du boîtier : un adaptateur RS485, ou une machine du réseau local.</summary>
public sealed record MachineLine(string Id, bool Wired);

/// <summary>
/// Ce que Kiwibi demande à un boîtier, sans le ranger parmi les commandes de la personne. Le premier mot est aussi ce qu'un
/// boîtier annonce quand il sait lire des machines. Aucune de ces demandes n'écrit dans une machine : voir <see cref="MachineControl"/>.
/// </summary>
public static class MachineTalk
{
    /// <summary>Lire des cases tout de suite ; chercher quelles adresses répondent ; suivre une machine ; l'oublier.</summary>
    public const string Read = "machine_read", Find = "machine_find", Keep = "machine_keep", Forget = "machine_forget";
    public const string Line = "line", Unit = "unit", Speed = "speed", Parity = "parity", StopBits = "stop_bits";
    /// <summary>Les cases à lire, et la dernière adresse à essayer.</summary>
    public const string Blocks = "blocks", Until = "until";
    /// <summary>L'appareil Kiwibi de la machine, son code de connexion et sa description.</summary>
    public const string Device = "device", Code = "code", Sheet = "sheet";
    /// <summary>Dans l'état du boîtier : ses lignes.</summary>
    public const string Lines = "lines";
    /// <summary>De même : « on » s'il peut aussi écrire dans les machines. Réglé sur place ; Kiwibi ne fait que le lire.</summary>
    public const string Writes = "writes";
    /// <summary>De même : combien de mesures il garde par machine pendant une coupure.</summary>
    public const string Kept = "kept";
    /// <summary>Sept jours à une lecture toutes les 30 secondes, un peu plus d'une journée à 5 secondes.</summary>
    public const int MaxKept = 20_160;
    /// <summary>Ce que garde un boîtier qui n'en dit rien : sa version est antérieure à la 1.4.0.</summary>
    public const int OldKept = 2_880;

    /// <summary>Les adresses essayées par une même demande : elle doit finir avant que Kiwibi ne cesse d'attendre.</summary>
    public const int MaxFind = 10;
    /// <summary>De même pour les questions d'une lecture, posées l'une après l'autre.</summary>
    public const int MaxBlocks = 20;

    /// <summary>Le refus d'une machine, qui a donc répondu : « cette case n'existe pas ».</summary>
    public const string Refused = "refused";
    /// <summary>Personne n'a répondu à cette adresse.</summary>
    public const string Silent = "silent";

    // Les noms, pas les numéros : un boîtier plus ancien que Kiwibi lirait sinon autre chose.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    public static string WriteJson<T>(T value) where T : class => JsonSerializer.Serialize(value, Json);

    /// <summary>Null si ce texte ne se lit pas.</summary>
    public static T? ReadJson<T>(string? text) where T : class
    {
        try { return string.IsNullOrEmpty(text) ? null : JsonSerializer.Deserialize<T>(text, Json); }
        catch (JsonException) { return null; }
    }

    public static string Write(IEnumerable<MachineLine> lines) => string.Join('\n', lines.Select(l => $"{(l.Wired ? "wire" : "net")} {l.Id}"));

    public static List<MachineLine> ReadLines(string? text) =>
    [
        .. (text ?? "").Split('\n').Select(l => l.Split(' ', 2)).Where(l => l is ["wire" or "net", { Length: > 0 and <= 100 }]).Select(l => new MachineLine(l[1], l[0] == "wire")),
    ];

    /// <summary>« input:1:2 holding:257:1 ».</summary>
    public static string Write(IEnumerable<RegisterBlock> blocks) => string.Join(' ', blocks.Select(b => $"{new RegisterSpot(b.Area, b.Start, RegisterShape.Bit).ToString().Split(':')[0]}:{b.Start}:{b.Count}"));

    /// <summary>Null si l'une d'elles ne se lit pas, ou s'il y en a trop.</summary>
    public static List<RegisterBlock>? ReadBlocks(string? text)
    {
        var blocks = new List<RegisterBlock>();
        foreach (var part in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Split(':') is not [var area, var start, var count] || RegisterSpot.Parse($"{area}:{start}:bit") is not { } first
                || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var many) || many is < 1 or > RegisterBlock.MaxCount
                || first.Address + many - 1 > RegisterSpot.MaxAddress || blocks.Count == MaxBlocks) return null;
            blocks.Add(new(first.Area, first.Address, many));
        }
        return blocks.Count == 0 ? null : blocks;
    }

    /// <summary>Une ligne par question, dans le même ordre ; <see cref="Refused"/> pour celle que la machine refuse.</summary>
    public static string Write(IEnumerable<ushort[]?> answers) => string.Join('\n', answers.Select(a => a is null ? Refused : Write(a)));

    public static List<ushort[]?> ReadAnswers(string? text) => [.. (text ?? "").Split('\n').Select(l => l == Refused ? null : ReadWords(l))];

    public static string Write(IEnumerable<ushort> words) => string.Join(' ', words.Select(w => w.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Null si le boîtier a répondu autre chose que des cases.</summary>
    public static ushort[]? ReadWords(string? text)
    {
        var words = new List<ushort>();
        foreach (var part in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!ushort.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var word)) return null;
            words.Add(word);
        }
        return [.. words];
    }
}
