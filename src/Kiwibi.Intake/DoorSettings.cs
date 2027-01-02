using System.Net;

namespace Kiwibi.Intake;

/// <summary>Les limites de la porte des capteurs. Elle est ouverte sur Internet : tout y est compté.</summary>
public sealed record DoorSettings
{
    public IPEndPoint Listen { get; init; } = new(IPAddress.Any, 8884);

    /// <summary>Le plus grand message d'un capteur, adresse comprise.</summary>
    public int MaxPacket { get; init; } = 16 * 1024;
    /// <summary>Avant d'avoir donné son mot de passe, un inconnu ne peut presque rien envoyer.</summary>
    public int MaxFirstPacket { get; init; } = 2 * 1024;
    /// <summary>Le temps laissé pour chiffrer la liaison, puis pour se présenter.</summary>
    public TimeSpan Hello { get; init; } = TimeSpan.FromSeconds(15);
    /// <summary>Un capteur qui n'annonce aucun rythme est oublié après ce silence.</summary>
    public TimeSpan Silence { get; init; } = TimeSpan.FromHours(24);

    public int MaxConnections { get; init; } = 10_000;
    /// <summary>Liaisons pas encore présentées, toutes adresses ensemble.</summary>
    public int MaxStrangers { get; init; } = 500;
    public int MessagesPerMinute { get; init; } = 120;

    /// <summary>Le plus grand message d'une maison (Zigbee2MQTT) : la liste de ses appareils. Les autres restent à <see cref="MaxPacket"/>.</summary>
    public int MaxHomePacket { get; init; } = 1024 * 1024;
    /// <summary>Une maison parle pour tous ses appareils.</summary>
    public int HomeMessagesPerMinute { get; init; } = 1200;
    /// <summary>Le plus grand message d'un serveur LoRaWAN : ses valeurs, et une fiche par antenne qui l'a entendu. Seules les valeurs sont gardées.</summary>
    public int MaxRelayedPacket { get; init; } = 64 * 1024;

    /// <summary>Un envoi de plusieurs messages (HTTPS).</summary>
    public int MaxBatch { get; init; } = 1024 * 1024;
    public int MaxBatchMessages { get; init; } = 1000;
    public int BatchesPerMinute { get; init; } = 10;

    /// <summary>Le plus grand message d'un accès, hors des listes d'un Zigbee2MQTT.</summary>
    public int MaxMessage(SensorAccess access) => access.Relay ? MaxRelayedPacket : MaxPacket;

    /// <summary>
    /// Refus par minute pour un même nom depuis une même adresse IP. Par nom : un capteur mal réglé ne doit pas fermer
    /// la porte aux autres capteurs du même magasin, qui sortent par la même box.
    /// </summary>
    public int RefusalsPerMinute { get; init; } = 10;
}
