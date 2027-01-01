namespace Kiwibi.Intake;

/// <summary>Un accès : un capteur, ou un lot qui partage le même. <c>MaxConnections</c> : au-delà, la plus ancienne est fermée.</summary>
/// <param name="Stamp">Change avec le mot de passe et avec ses droits : une liaison ouverte avant n'est plus la bonne.</param>
/// <param name="Home">Un Zigbee2MQTT : il parle pour toute une maison.</param>
/// <param name="Commanded">Il peut recevoir, seulement ses commandes : un Zigbee2MQTT, ou une prise que l'on a permis de commander.</param>
public sealed record SensorAccess(string Id, int MaxConnections = 3, string Stamp = "", bool Home = false, bool Commanded = false);

/// <summary>
/// Ce qu'un capteur a envoyé, tel quel. Seul <c>AccessId</c> est prouvé, par le mot de passe : l'adresse et le nom que
/// le capteur se donne sont de simples indications.
/// </summary>
public sealed record RawMessage(string AccessId, string ClientName, string Topic, byte[] Payload, DateTimeOffset ReceivedAt);

public interface ISensorAccesses
{
    /// <summary>Null si le nom ou le mot de passe est faux, ou si l'accès est suspendu.</summary>
    Task<SensorAccess?> FindAsync(string name, byte[] password, CancellationToken stop);

    /// <summary>Le <c>Stamp</c> actuel de ces accès. Ceux qui manquent n'existent plus, ou sont suspendus.</summary>
    Task<IReadOnlyDictionary<string, string>> StampsAsync(IReadOnlyCollection<string> ids, CancellationToken stop);
}

public interface IRawMessages
{
    /// <summary>Le message est en lieu sûr quand elle se termine : le capteur peut alors l'oublier.</summary>
    Task KeepAsync(RawMessage message, CancellationToken stop);
}
