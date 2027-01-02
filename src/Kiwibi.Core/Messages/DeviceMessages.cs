using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kiwibi.Core.Messages;

public sealed record Telemetry(string Id, DateTimeOffset? At, IReadOnlyDictionary<string, double> Values);

/// <summary>Quelque chose qui vient d'arriver : un mouvement, une alarme. <c>Data</c> le précise, en texte.</summary>
public sealed record Report(string Id, DateTimeOffset? At, string Type, IReadOnlyDictionary<string, string> Data)
{
    /// <summary>L'image prise à cet instant (JPEG). Vide s'il n'y en a pas.</summary>
    [JsonIgnore] public ReadOnlyMemory<byte> Jpeg { get; init; }
}

/// <param name="Version">Celle du programme de la carte, telle qu'elle l'écrit (« 1.2.0 » attendu, rien d'imposé).</param>
/// <param name="Described">La carte publie aussi son contrat. Faux : elle n'en a pas, ou plus.</param>
/// <param name="Sdk">La version du SDK de Kiwibi qu'utilise ce programme, s'il la donne (0.7.0 et suivants).</param>
/// <param name="Health">Ce que la carte dit de sa santé (0.9.0 et suivants), ou rien.</param>
/// <param name="Hardware">Sa puce et ce qui a compilé son programme (0.11.0 et suivants), ou rien.</param>
public sealed record DeviceStatus(
    bool Online, string? Version, IReadOnlyList<string> Capabilities, IReadOnlyDictionary<string, string> State, bool Described = false,
    string? Sdk = null, DeviceHealth? Health = null, DeviceHardware? Hardware = null)
{
    /// <summary>Ce que l'appareil a dû jeter pendant une coupure, heure par heure : sa mémoire était pleine.</summary>
    public IReadOnlyDictionary<DateTimeOffset, int> Lost { get; init; } = new Dictionary<DateTimeOffset, int>();
}

/// <param name="Wifi">Le signal Wi-Fi, en dBm.</param>
/// <param name="Uptime">Le temps depuis le démarrage, en secondes.</param>
/// <param name="LowestHeap">La mémoire libre la plus basse depuis le démarrage, en octets.</param>
/// <param name="LastError">Pourquoi la carte n'a pas pu se connecter avant cette liaison (SDK 0.10.0), une seule fois.</param>
public sealed record DeviceHealth(int? Wifi, long? Uptime, long? LowestHeap, CardError? LastError = null);

/// <param name="Code">Un code de <see cref="Kiwibi.Core.Diagnosis.CardErrors"/>.</param>
/// <param name="Count">Combien de fois depuis la liaison précédente.</param>
/// <param name="At">La dernière fois, si la carte connaissait l'heure.</param>
public sealed record CardError(string Code, int Count, DateTimeOffset? At);

/// <param name="Data">Ce que Kiwibi avait demandé, pour une question plutôt qu'un ordre.</param>
public sealed record Reply(bool Ok, string? Error, string? Data = null);

public sealed record Ack(string Status, string? Reason = null)
{
    public static readonly Ack Stored = new("stored");
    public static Ack Rejected(string reason) => new("rejected", reason);

    [JsonIgnore] public bool IsStored => Status == "stored";
}

/// <summary>
/// Le résultat de la lecture d'un message : sa valeur, ou la raison du refus. <c>Id</c> est donné dès
/// qu'il a pu être lu, pour que l'appareil sache quel message est refusé et cesse de l'envoyer.
/// </summary>
public sealed record Parsed<T>(T? Value, string? Error, string? Id = null) where T : class;

/// <summary>
/// Lit les messages des appareils. Tout est vérifié ici : rien de ce qui vient du réseau n'est sûr.
/// </summary>
public static class DeviceMessages
{
    public const int MaxPayloadBytes = 16 * 1024;
    /// <summary>Une perte plus ancienne n'est plus annoncée.</summary>
    public const int MaxLostDays = 30;
    public const int MaxPhotoBytes = 256 * 1024;
    private const int MaxValues = 32;
    /// <summary>Les ordres et les réglages annoncés par une carte.</summary>
    private const int MaxSettings = 64;
    private const int MaxNameLength = 40;
    private const int MaxTextLength = 200;
    /// <summary>Une liste de stations de radio est le plus long des réglages.</summary>
    private const int MaxStateLength = 4000;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Parsed<Telemetry> ReadTelemetry(ReadOnlyMemory<byte> payload) => Read(payload, root =>
    {
        var id = Text(root, "id");
        if (!MessageId.IsValid(id)) return new Parsed<Telemetry>(null, "identifiant de message absent ou invalide");

        if (!TryReadDate(root, out var at)) return new(null, "date invalide", id);

        if (!root.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
            return new(null, "mesures absentes", id);

        var read = new Dictionary<string, double>();
        foreach (var property in values.EnumerateObject())
        {
            if (read.Count == MaxValues) return new(null, $"plus de {MaxValues} mesures", id);
            if (!IsSignal(property.Name)) return new(null, "nom de mesure invalide", id);
            if (property.Value.ValueKind != JsonValueKind.Number
                || !property.Value.TryGetDouble(out var number) || !double.IsFinite(number))
                return new(null, $"la mesure « {property.Name} » n'est pas un nombre", id);
            read[property.Name] = number;
        }
        return read.Count == 0 ? new(null, "mesures absentes", id) : new(new Telemetry(id!, at, read), null, id);
    });

    public static Parsed<Report> ReadReport(ReadOnlyMemory<byte> payload) => Read(payload, root =>
    {
        var id = Text(root, "id");
        if (!MessageId.IsValid(id)) return new Parsed<Report>(null, "identifiant de message absent ou invalide");
        if (!TryReadDate(root, out var at)) return new(null, "date invalide", id);
        if (Text(root, "type") is not { } type || !IsSignal(type)) return new(null, "type d'événement absent ou invalide", id);

        var data = new Dictionary<string, string>();
        if (root.TryGetProperty("data", out var details) && details.ValueKind == JsonValueKind.Object)
            foreach (var property in details.EnumerateObject())
            {
                if (data.Count == MaxValues || !IsName(property.Name)) return new(null, "détails invalides", id);
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null)
                    return new(null, $"le détail « {property.Name} » n'est pas une valeur simple", id);
                data[property.Name] = Short(property.Value.ToString())!;
            }
        return new(new Report(id!, at, type, data), null, id);
    });

    /// <summary>
    /// Un événement et son image, dans le même message : la description en JSON, un retour à la ligne, puis l'image
    /// telle quelle. Ensemble, l'une n'arrive jamais sans l'autre, et un seul accusé suffit.
    /// </summary>
    public static Parsed<Report> ReadPhoto(ReadOnlyMemory<byte> payload)
    {
        var end = payload.Span.IndexOf((byte)'\n');
        if (end < 0) return new(null, "image absente");
        var read = ReadReport(payload[..end]);
        if (read.Value is not { } report) return read;
        var jpeg = payload[(end + 1)..];
        if (jpeg.Length > MaxPhotoBytes) return new(null, "image trop grande", read.Id);
        return IsJpeg(jpeg.Span)
            ? read with { Value = report with { Jpeg = jpeg } }
            : new(null, "l'image n'est pas au format JPEG", read.Id);
    }

    /// <summary>D'après ses premiers octets : le contenu lui-même n'est pas vérifié.</summary>
    public static bool IsJpeg(ReadOnlySpan<byte> content) => content.StartsWith<byte>([0xFF, 0xD8, 0xFF]);

    /// <summary>L'inverse de <see cref="ReadPhoto"/>.</summary>
    public static byte[] WritePhoto(Report report) =>
        [.. JsonSerializer.SerializeToUtf8Bytes(report, Json), (byte)'\n', .. report.Jpeg.Span];

    public static Parsed<DeviceStatus> ReadStatus(ReadOnlyMemory<byte> payload) => Read(payload, root =>
    {
        if (!root.TryGetProperty("online", out var online)
            || online.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return new Parsed<DeviceStatus>(null, "« online » absent");

        // Ce qui est mal formé est laissé de côté : l'essentiel est de savoir si l'appareil est en ligne.
        var capabilities = root.TryGetProperty("capabilities", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.String).Select(c => c.GetString()!)
                .Where(IsName).Distinct().Take(MaxSettings).ToArray()
            : [];
        var state = root.TryGetProperty("state", out var states) && states.ValueKind == JsonValueKind.Object
            ? states.EnumerateObject()
                .Where(p => IsName(p.Name) && p.Value.ValueKind == JsonValueKind.String
                            && p.Value.GetString()!.Length <= MaxStateLength)
                .DistinctBy(p => p.Name).Take(MaxSettings).ToDictionary(p => p.Name, p => p.Value.GetString()!)
            : [];
        return new(new DeviceStatus(online.GetBoolean(), Short(Text(root, "version")), capabilities, state,
            root.TryGetProperty("contract", out var contract) && contract.ValueKind == JsonValueKind.Number,
            Short(Text(root, "sdk")), ReadHealth(root), DeviceHardware.Read(root)) { Lost = LostSends.Read(root) }, null);
    });

    /// <summary>Une valeur hors des bornes est écartée : une carte se trompe plus souvent qu'elle ne ment.</summary>
    private static DeviceHealth? ReadHealth(JsonElement root)
    {
        if (!root.TryGetProperty("health", out var health) || health.ValueKind != JsonValueKind.Object) return null;
        long? Whole(string name, long min, long max) =>
            health.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
                && number >= min && number <= max ? number : null;
        var read = new DeviceHealth((int?)Whole("wifi", -127, 0), Whole("uptime", 0, 10L * 365 * 24 * 3600), Whole("lowest_heap", 0, 1L << 40),
            ReadCardError(health));
        return read is { Wifi: null, Uptime: null, LowestHeap: null, LastError: null } ? null : read;
    }

    /// <summary>Un code inconnu (SDK plus récent) est écarté.</summary>
    private static CardError? ReadCardError(JsonElement health)
    {
        if (!health.TryGetProperty("last_error", out var error) || error.ValueKind != JsonValueKind.Object) return null;
        if (Text(error, "code") is not { } code || !Kiwibi.Core.Diagnosis.CardErrors.IsKnown(code)) return null;
        var count = error.TryGetProperty("count", out var times) && times.ValueKind == JsonValueKind.Number && times.TryGetInt32(out var n) && n > 0 ? n : 1;
        // Entre 2023 et 2100 : avant, l'horloge de la carte n'était pas réglée.
        DateTimeOffset? at = error.TryGetProperty("at", out var when) && when.ValueKind == JsonValueKind.Number && when.TryGetInt64(out var seconds)
            && seconds is >= 1_672_531_200 and < 4_102_444_800 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        return new CardError(code, count, at);
    }

    public static Parsed<Reply> ReadReply(ReadOnlyMemory<byte> payload) => Read(payload, root =>
        Text(root, "status") switch
        {
            "done" => new Parsed<Reply>(new Reply(true, null, Text(root, "data") is { Length: <= MaxStateLength } data ? data : null), null),
            "failed" => new(new Reply(false, Short(Text(root, "error"))), null),
            _ => new(null, "« status » doit être « done » ou « failed »"),
        });

    /// <summary>Un nom court en minuscules : « temperature », « air_quality », « switch »…</summary>
    public static bool IsName(string value) =>
        value.Length is >= 1 and <= MaxNameLength && char.IsAsciiLetterLower(value[0])
        && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    /// <summary>Le nom d'un signal, avec s'il le faut un point et le nom du capteur : « temperature.outside ».</summary>
    public static bool IsSignal(string value) =>
        value.Length <= MaxNameLength && value.Split('.') is { Length: 1 or 2 } parts && parts.All(IsName);

    /// <summary>Une date absente est permise : toutes les cartes n'ont pas l'heure.</summary>
    private static bool TryReadDate(JsonElement root, out DateTimeOffset? at)
    {
        at = null;
        if (!root.TryGetProperty("at", out var date) || date.ValueKind == JsonValueKind.Null) return true;
        if (date.ValueKind != JsonValueKind.String || !date.TryGetDateTimeOffset(out var value)) return false;
        at = value.ToUniversalTime();
        return true;
    }

    private static Parsed<T> Read<T>(ReadOnlyMemory<byte> payload, Func<JsonElement, Parsed<T>> read) where T : class
    {
        if (payload.Length > MaxPayloadBytes) return new(null, "message trop long");
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? read(document.RootElement)
                : new(null, "un objet JSON est attendu");
        }
        // InvalidOperationException : un texte contient une séquence Unicode impossible.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return new(null, "JSON illisible");
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // PostgreSQL refuse le caractère nul dans un texte.
    private static string? Short(string? text)
    {
        text = text?.Replace("\0", "");
        return text?.Length > MaxTextLength ? text[..MaxTextLength] : text;
    }
}
