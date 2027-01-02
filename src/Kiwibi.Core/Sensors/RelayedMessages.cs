using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Kiwibi.Core.Sensors;

/// <summary>Ce qu'un serveur LoRaWAN transmet d'un de ses capteurs, débarrassé de son enveloppe.</summary>
/// <param name="Number">Le numéro du capteur (DevEUI) : son identité.</param>
/// <param name="Name">Le nom qu'il porte dans ce serveur.</param>
/// <param name="Topic">La sorte de message : « up » pour ses mesures, « status » pour sa pile.</param>
/// <param name="Payload">Ses valeurs décodées par le serveur, en JSON ; à défaut, les octets du capteur.</param>
/// <param name="At">Quand le réseau l'a reçu.</param>
/// <param name="SendNumber">Ce qui distingue cet envoi d'un autre. Le même, reçu deux fois, ne compte qu'une fois.</param>
/// <param name="Model">Le modèle que ce serveur lui donne : des capteurs du même modèle se qualifient ensemble.</param>
public sealed record RelayedMessage(string Number, string? Name, string Topic, byte[] Payload, DateTimeOffset? At, string? SendNumber, string? Model = null);

/// <summary>
/// Reconnaît les envois de ChirpStack 4, de The Things Stack 3 et d'Actility ThingPark X, d'après leurs documentations. Rien à
/// régler : chacun a une forme que les autres n'ont pas.
/// </summary>
public static class RelayedMessages
{
    public const int MaxNumber = 64;
    public const int MaxName = 60;
    private const string Up = "up";

    /// <returns>
    /// Connu sans message : rien à garder (une arrivée sur le réseau, un accusé). Inconnu : aucun de ces trois serveurs n'écrit cela.
    /// </returns>
    public static (bool Known, RelayedMessage? Message) Read(byte[] payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return default;
            if (Object(root, "deviceInfo") is { } info && Number(info, "devEui") is { } chirp) return (true, ChirpStack(root, info, chirp));
            if (Object(root, "end_device_ids") is { } ids && (Number(ids, "dev_eui") ?? Number(ids, "device_id")) is { } things) return (true, TheThings(root, ids, things));
            if (Object(root, "DevEUI_uplink") is { } uplink && Number(uplink, "DevEUI") is { } actility) return (true, Actility(uplink, actility));
            // Ses autres documents : commande envoyée, position, alarme…
            return (root.EnumerateObject().Any(p => p.Name.StartsWith("DevEUI_", StringComparison.Ordinal) && p.Name != "DevEUI_uplink"), null);
        }
        catch (JsonException) { return default; }
    }

    private static RelayedMessage? ChirpStack(JsonElement root, JsonElement info, string number)
    {
        // « integration » a aussi des valeurs décodées, mais ne vient pas du capteur.
        if (root.TryGetProperty("integrationName", out _)) return null;
        var (topic, values) = (Up, Values(root, "object") ?? Base64(root, "data"));
        // Le niveau de pile, annoncé à part. Zéro avec « externalPowerSource » veut dire branché, pas vide.
        if (values is null && root.TryGetProperty("batteryLevel", out var level) && level.ValueKind == JsonValueKind.Number && !IsTrue(root, "externalPowerSource") && !IsTrue(root, "batteryLevelUnavailable"))
            (topic, values) = ("status", Encoding.UTF8.GetBytes($$"""{"batteryLevel":{{level.GetRawText()}}}"""));
        return values is null ? null : new(number, Name(info, "deviceName"), topic, values, Time(root, "time"), Text(root, "deduplicationId"), Name(info, "deviceProfileName"));
    }

    private static RelayedMessage? TheThings(JsonElement root, JsonElement ids, string number)
    {
        if (Object(root, "uplink_message") is not { } uplink || (Values(uplink, "decoded_payload") ?? Base64(uplink, "frm_payload")) is not { } values) return null;
        // Pas de numéro d'envoi chez eux : l'heure de réception, au milliardième de seconde, en tient lieu avec le compteur.
        var at = Text(uplink, "received_at") ?? Text(root, "received_at");
        return new(number, Name(ids, "device_id"), Up, values, ReadTime(at), at is null ? null : $"{at}/{Raw(uplink, "f_cnt")}", Model(Object(uplink, "version_ids"), "brand_id", "model_id"));
    }

    private static RelayedMessage? Actility(JsonElement uplink, string number)
    {
        if ((Values(uplink, "payload") ?? Hex(uplink, "payload_hex")) is not { } values) return null;
        // Le compteur repart de zéro quand le capteur se relie de nouveau au réseau : seul, il ne suffit pas.
        var at = Text(uplink, "Time");
        return new(number, Object(uplink, "CustomerData") is { } customer ? Name(customer, "name") : null, Up, values, ReadTime(at),
            at is null ? null : $"{at}/{Raw(uplink, "FCntUp")}", Object(uplink, "DriverCfg") is { } driver ? Model(Object(driver, "mod") ?? Object(driver, "app"), "pId", "mId") : null);
    }

    /// <summary>La marque, puis le modèle.</summary>
    private static string? Model(JsonElement? node, string brand, string model)
    {
        if (node is not { } given || Name(given, model) is not { } name) return null;
        var full = Name(given, brand) is { } maker ? $"{maker} {name}" : name;
        return full.Length > MaxName ? full[..MaxName].TrimEnd() : full;
    }

    /// <summary>Une heure écrite par un appareil ou par un serveur : « 2027-01-02T10:00:00Z », ou des secondes ou des millisecondes depuis 1970. Sans fuseau : UTC.</summary>
    public static DateTimeOffset? ReadTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            // Entre 2001 et 2286, en secondes puis en millisecondes : ni une année, ni une durée.
            return number is >= 1e9 and < 1e10 ? DateTimeOffset.UnixEpoch.AddSeconds(number) : number is >= 1e12 and < 1e13 ? DateTimeOffset.UnixEpoch.AddMilliseconds(number) : null;
        return text.Length >= 10 && char.IsAsciiDigit(text[0]) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
    }

    private static DateTimeOffset? Time(JsonElement node, string name) => ReadTime(Text(node, name));

    private static JsonElement? Object(JsonElement node, string name) =>
        node.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.Object ? found : null;

    /// <summary>Un décodeur qui ne rend rien laisse un objet vide : autant garder les octets.</summary>
    private static byte[]? Values(JsonElement node, string name) =>
        Object(node, name) is { } found && found.EnumerateObject().Any() ? Encoding.UTF8.GetBytes(found.GetRawText()) : null;

    private static byte[]? Base64(JsonElement node, string name) =>
        node.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String && found.TryGetBytesFromBase64(out var bytes) && bytes.Length > 0 ? bytes : null;

    private static byte[]? Hex(JsonElement node, string name)
    {
        try { return Text(node, name) is { } text ? Convert.FromHexString(text) : null; }
        catch (FormatException) { return null; }
    }

    private static bool IsTrue(JsonElement node, string name) => node.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.True;
    private static string? Raw(JsonElement node, string name) => node.TryGetProperty(name, out var found) && found.ValueKind is JsonValueKind.Number or JsonValueKind.String ? found.ToString() : null;

    private static string? Text(JsonElement node, string name)
    {
        // Une séquence Unicode impossible fait échouer la lecture du texte, pas celle du document.
        try { return node.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String && found.GetString() is { Length: > 0 and <= 200 } text ? text : null; }
        catch (InvalidOperationException) { return null; }
    }

    private static string? Number(JsonElement node, string name) =>
        Text(node, name) is { Length: <= MaxNumber } text && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':' or '.') ? text.ToUpperInvariant() : null;

    private static string? Name(JsonElement node, string name)
    {
        var text = new string([.. (Text(node, name) ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c))]).Trim();
        return text.Length == 0 ? null : text.Length > MaxName ? text[..MaxName].TrimEnd() : text;
    }
}
