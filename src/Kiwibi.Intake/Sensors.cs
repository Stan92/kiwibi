using Kiwibi.Core.Sensors;

namespace Kiwibi.Intake;

/// <summary>Un accès : un capteur, ou un lot qui partage le même. <c>MaxConnections</c> : au-delà, la plus ancienne est fermée.</summary>
/// <param name="Stamp">Change avec le mot de passe et avec ses droits : une liaison ouverte avant n'est plus la bonne.</param>
/// <param name="Home">Un Zigbee2MQTT : il parle pour toute une maison.</param>
/// <param name="Relay">Un serveur LoRaWAN : il transmet les messages de plusieurs capteurs.</param>
/// <param name="Commanded">Il peut recevoir, seulement ses commandes : un Zigbee2MQTT, ou une prise que l'on a permis de commander.</param>
public sealed record SensorAccess(string Id, int MaxConnections = 3, string Stamp = "", bool Home = false, bool Commanded = false, bool Relay = false);

/// <summary>
/// Ce qu'un capteur a envoyé, tel quel. Seul <c>AccessId</c> est prouvé, par le mot de passe : l'adresse et le nom que
/// le capteur se donne sont de simples indications.
/// </summary>
/// <param name="MeasuredAt">L'heure de la mesure, quand l'envoi la donne à part.</param>
/// <param name="SendNumber">Le même numéro reçu deux fois ne compte qu'une fois.</param>
/// <param name="Number">Le capteur qui parle, derrière un serveur LoRaWAN.</param>
/// <param name="Name">Le nom qu'il porte dans ce serveur.</param>
/// <param name="Model">Le modèle que ce serveur lui donne.</param>
public sealed record RawMessage(
    string AccessId, string ClientName, string Topic, byte[] Payload, DateTimeOffset ReceivedAt,
    DateTimeOffset? MeasuredAt = null, string? SendNumber = null, string? Number = null, string? Name = null, string? Model = null)
{
    /// <summary>Derrière un serveur LoRaWAN, le message du capteur sans son enveloppe. Null : cet envoi ne vient d'aucun serveur connu.</summary>
    public RawMessage? Addressed(SensorAccess access)
    {
        if (!access.Relay) return this;
        var (known, found) = RelayedMessages.Read(Payload);
        if (!known) return null;
        // Une arrivée sur le réseau, un accusé : rien à garder, mais le serveur a parlé.
        return found is null ? this with { Topic = "", Payload = [], SendNumber = null }
            : this with { Topic = found.Topic, Payload = found.Payload, MeasuredAt = SensorClock.Check(found.At, ReceivedAt), SendNumber = found.SendNumber, Number = found.Number, Name = found.Name, Model = found.Model };
    }
}

/// <summary>Ce qu'est devenu un message.</summary>
public enum KeptAs
{
    /// <summary>En lieu sûr.</summary>
    Kept,
    /// <summary>Déjà reçu : rien de plus n'est compté.</summary>
    Already,
    /// <summary>Rien à garder : aucune mesure dedans, ou un capteur que l'on a choisi d'ignorer.</summary>
    Ignored,
    /// <summary>Pas gardé : ce capteur a rempli sa place de la journée, ou ce serveur LoRaWAN a déjà trop de capteurs.</summary>
    Full,
    /// <summary>L'accès n'existe plus, ou est suspendu.</summary>
    Gone,
}

public interface ISensorAccesses
{
    /// <summary>Null si le nom ou le mot de passe est faux, ou si l'accès est suspendu.</summary>
    Task<SensorAccess?> FindAsync(string name, byte[] password, CancellationToken stop);

    /// <summary>Par la clé écrite dans son adresse. Null si aucun accès ne l'a, ou s'il est suspendu.</summary>
    Task<SensorAccess?> FindByKeyAsync(string key, CancellationToken stop);

    /// <summary>Le <c>Stamp</c> actuel de ces accès. Ceux qui manquent n'existent plus, ou sont suspendus.</summary>
    Task<IReadOnlyDictionary<string, string>> StampsAsync(IReadOnlyCollection<string> ids, CancellationToken stop);
}

public interface IRawMessages
{
    /// <summary>Tous sont en lieu sûr quand elle se termine, ou aucun si elle échoue : le capteur peut alors les oublier. Une réponse par message, dans l'ordre.</summary>
    Task<KeptAs[]> KeepAsync(IReadOnlyList<RawMessage> messages, CancellationToken stop);
}
