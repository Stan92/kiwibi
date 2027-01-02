using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;

namespace Kiwibi.Application.Domain;

/// <summary>
/// Un appareil de la liste d'un Zigbee2MQTT. Tant que personne ne l'a ajouté (<see cref="DeviceId"/> vide), il attend dans cette
/// liste : ni l'accueil, ni les alertes, ni les automatismes ne le connaissent.
/// </summary>
public sealed class ZigbeeThing : IAccountOwned
{
    public Guid AccountId { get; set; }
    /// <summary>L'accès de son Zigbee2MQTT (<see cref="Sensor"/>), qui est aussi l'appareil qui le représente.</summary>
    public required string HomeId { get; set; }
    /// <summary>Son adresse Zigbee : son identité. Renommé dans Zigbee2MQTT, c'est toujours lui.</summary>
    public required string Ieee { get; set; }
    /// <summary>Le nom donné dans Zigbee2MQTT : ses messages arrivent à cette adresse.</summary>
    public required string Name { get; set; }
    public required ZigbeeDevice Said { get; set; }
    /// <summary>Comment lire ses mesures et ses états. Null : pas encore ajouté.</summary>
    public SensorRule? Rule { get; set; }
    public string? DeviceId { get; set; }
    /// <summary>Il n'est plus dans la liste. Son appareil reste, avec son passé.</summary>
    public bool Gone { get; set; }
    /// <summary>Joignable, d'après Zigbee2MQTT. Null : il ne le dit pas.</summary>
    public bool? Available { get; set; }
    public DateTimeOffset ListedAt { get; set; }
    /// <summary>Son dernier message : ajouté plus tard, il a tout de suite ses valeurs.</summary>
    public byte[]? Last { get; set; }
    public DateTimeOffset? LastAt { get; set; }
}

/// <summary>
/// Une commande prête à partir vers une maison ou une prise. Kiwibi l'écrit, la porte la réserve, l'envoie, puis l'efface.
/// Jamais partie, elle attend le retour de l'appareil, tant qu'elle est valable ; dans le doute, elle ne repart pas.
/// </summary>
public sealed class HomeOrder : IAccountOwned
{
    /// <summary>Celui de la commande (<see cref="DeviceCommand"/>).</summary>
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public required string HomeId { get; set; }
    public required string Topic { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Réservée par la porte : un autre envoi ne la prendra pas.</summary>
    public DateTimeOffset? TakenAt { get; set; }
}
