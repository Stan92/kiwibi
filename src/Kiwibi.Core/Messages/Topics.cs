namespace Kiwibi.Core.Messages;

public enum MessageKind { Telemetry, Event, Photo, Status, Reply, Ack, Command, Contract, Elements }

/// <summary>Une adresse MQTT décomposée. <c>Id</c> est celui du message ou de l'ordre, s'il y en a un.</summary>
public sealed record Topic(string DeviceId, MessageKind Kind, string? Id);

/// <summary>Les adresses MQTT : <c>{racine}/v1/{appareil}/{sorte}[/{id}]</c>.</summary>
public sealed class Topics
{
    private readonly string _prefix;

    public Topics(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || root.AsSpan().ContainsAny("+#/ "))
            throw new ArgumentException("La racine des adresses MQTT est un mot sans espace ni « + », « # » ou « / ».", nameof(root));
        _prefix = $"{root}/v1/";
    }

    /// <summary>Toutes les adresses d'un appareil, dans les deux sens.</summary>
    public string All(string device) => $"{_prefix}{device}/#";
    public string Telemetry(string device) => $"{_prefix}{device}/telemetry";
    public string Event(string device) => $"{_prefix}{device}/events";
    public string Photo(string device) => $"{_prefix}{device}/photos";
    public string Status(string device) => $"{_prefix}{device}/status";
    /// <summary>Ce que la carte annonce d'elle-même. Conservé, comme son état.</summary>
    public string Contract(string device) => $"{_prefix}{device}/contract";
    /// <summary>La liste des objets derrière la carte (ses ampoules), avec leur état. Conservée.</summary>
    public string Elements(string device) => $"{_prefix}{device}/elements";
    public string Reply(string device, string id) => $"{_prefix}{device}/replies/{id}";
    public string Ack(string device, string id) => $"{_prefix}{device}/acks/{id}";
    public string Command(string device, string id) => $"{_prefix}{device}/commands/{id}";

    /// <summary>Ce que le serveur écoute, pour tous les appareils (« + » remplace un morceau d'adresse).</summary>
    public string[] ServerSubscriptions => [Telemetry("+"), Event("+"), Photo("+"), Status("+"), Contract("+"), Elements("+"), Reply("+", "+")];

    /// <summary>Ce qu'un appareil écoute.</summary>
    public string[] DeviceSubscriptions(string device) => [Ack(device, "+"), Command(device, "+")];

    /// <summary>Ce qu'un appareil a le droit d'écrire : chez lui, et seulement ce qui vient d'un appareil.</summary>
    public string[] DevicePublications(string device) =>
        [Telemetry(device), Event(device), Photo(device), Status(device), Contract(device), Elements(device), Reply(device, "+")];

    /// <summary>À augmenter quand les droits d'un appareil changent : ceux des appareils déjà reliés sont alors réécrits.</summary>
    public const int DeviceRights = 2;

    /// <summary>Ce que le serveur a le droit d'écrire.</summary>
    public string ServerPublications => $"{_prefix}#";

    /// <summary>Null si l'adresse n'a pas la forme attendue.</summary>
    public Topic? Parse(string topic)
    {
        if (!topic.StartsWith(_prefix, StringComparison.Ordinal)) return null;
        var parts = topic[_prefix.Length..].Split('/');
        if (parts.Length is < 2 or > 3 || !DeviceId.IsValid(parts[0])) return null;

        var id = parts.Length == 3 ? parts[2] : null;
        MessageKind? kind = (parts[1], id) switch
        {
            ("telemetry", null) => MessageKind.Telemetry,
            ("events", null) => MessageKind.Event,
            ("photos", null) => MessageKind.Photo,
            ("status", null) => MessageKind.Status,
            ("contract", null) => MessageKind.Contract,
            ("elements", null) => MessageKind.Elements,
            ("replies", not null) => MessageKind.Reply,
            ("acks", not null) => MessageKind.Ack,
            ("commands", not null) => MessageKind.Command,
            _ => null,
        };
        if (kind is null || (id is not null && !MessageId.IsValid(id))) return null;
        return new Topic(parts[0], kind.Value, id);
    }
}

/// <summary>Un identifiant de message, choisi par l'émetteur ; il peut servir dans une adresse MQTT.</summary>
public static class MessageId
{
    public static bool IsValid(string? value) =>
        value is { Length: >= 1 and <= 64 }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
