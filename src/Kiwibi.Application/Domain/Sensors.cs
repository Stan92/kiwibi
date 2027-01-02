using Kiwibi.Core.Sensors;

namespace Kiwibi.Application.Domain;

/// <summary>
/// Un capteur du commerce : son accès, et ce que veulent dire ses messages. Tant que personne ne l'a dit, ce n'est pas un
/// appareil : ni l'accueil, ni les alertes, ni les automatismes ne le connaissent. Ensuite, l'appareil porte le même
/// identifiant, et cette ligne reste pour l'accès et la règle.
/// </summary>
public sealed class Sensor : IAccountOwned
{
    /// <summary>Sans aucun message après ce délai, son accès est signalé.</summary>
    public static readonly TimeSpan Unused = TimeSpan.FromDays(30);

    public required string Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public required string Name { get; set; }
    /// <summary>Ce qui le désigne quand il se connecte. Ni son adresse MQTT ni le nom qu'il se donne ne comptent.</summary>
    public required string UserName { get; set; }
    public required byte[] PasswordHash { get; set; }
    /// <summary>L'empreinte de la clé écrite dans son adresse web, pour un appareil qui ne sait pas s'identifier. Null : pas permis.</summary>
    public byte[]? KeyHash { get; set; }
    /// <summary>Un Zigbee2MQTT : il parle pour toute une maison (<see cref="ZigbeeThing"/>), et peut recevoir ses commandes.</summary>
    public bool Home { get; set; }
    /// <summary>Le début d'adresse choisi dans ce Zigbee2MQTT (« zigbee2mqtt »), lu dans ses messages. Une commande s'écrit dessous.</summary>
    public string? HomeTopic { get; set; }
    /// <summary>Un serveur LoRaWAN : il transmet les messages de plusieurs capteurs. Chacun a sa propre ligne, créée à son premier message.</summary>
    public bool Relay { get; set; }
    /// <summary>Le serveur LoRaWAN qui transmet ses messages : il n'a alors pas d'accès à lui. Null aussi quand ce serveur a été supprimé.</summary>
    public string? SourceId { get; set; }
    /// <summary>Son numéro (DevEUI) chez ce serveur. Un autre serveur relié au même lieu reprend le capteur par ce numéro.</summary>
    public string? Serial { get; set; }
    /// <summary>Le modèle que lui donne ce serveur, lu dans ses messages.</summary>
    public string? Announced { get; set; }
    /// <summary>Entré tout seul (<see cref="AutoModels"/>), et ses responsables ne le savent pas encore.</summary>
    public bool AutoUntold { get; set; }
    /// <summary>Pour un serveur LoRaWAN : les modèles dont les nouveaux capteurs se qualifient tout seuls, comme le dernier qualifié.</summary>
    public List<string> AutoModels { get; set; } = [];
    /// <summary>Quand ses responsables ont été prévenus des derniers entrés tout seuls. Une fois par heure au plus.</summary>
    public DateTimeOffset? AutoToldAt { get; set; }
    /// <summary>Une prise que l'on a permis de commander (<see cref="PlugOutputs"/>) : elle peut recevoir, seulement ses commandes.</summary>
    public bool Commanded { get; set; }
    /// <summary>Suspendu : sa liaison est coupée, son accès gardé.</summary>
    public bool Suspended { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    // Tenus par la fonction « intake.keep », la seule chose que la porte puisse faire dans la base.
    public DateTimeOffset? LastMessageAt { get; set; }
    public long MessageCount { get; set; }
    /// <summary>Le dernier message reçu mais pas gardé.</summary>
    public DateTimeOffset? SkippedAt { get; set; }
    /// <summary>Depuis quand, aujourd'hui, il envoie trop : un message par minute et par adresse est gardé jusqu'à demain.</summary>
    public DateTimeOffset? ThinnedAt { get; set; }
    /// <summary>Quand ses responsables en ont été prévenus. Une fois par jour au plus.</summary>
    public DateTimeOffset? ChattyToldAt { get; set; }
    /// <summary>Le jour (UTC) des deux compteurs qui suivent.</summary>
    public DateOnly? KeptDay { get; set; }
    public int KeptCount { get; set; }
    public int KeptBytes { get; set; }

    /// <summary>Ce que veulent dire ses valeurs. Null : à qualifier.</summary>
    public SensorRule? Rule { get; set; }
    /// <summary>Quand cette règle a été enregistrée. Sert aussi à voir qu'elle a changé pendant une lecture.</summary>
    public DateTimeOffset? QualifiedAt { get; set; }
    /// <summary>Le nombre de messages reçus à ce moment : jusque-là, ils sont relus pour la courbe seulement.</summary>
    public long QualifiedCount { get; set; }
    /// <summary>Le dernier message lu d'après cette règle (<see cref="SensorMessage.Number"/>).</summary>
    public long ReadCount { get; set; }
    /// <summary>L'heure du dernier état lu : un état plus ancien, arrivé après, ne le remplace pas.</summary>
    public DateTimeOffset? StatesAt { get; set; }
    /// <summary>Le silence, en minutes, après lequel il est dit silencieux. Null : d'après son rythme.</summary>
    public int? SilentMinutes { get; set; }
    /// <summary>Le même, calculé d'après son rythme.</summary>
    public int UsualMinutes { get; set; } = SensorRhythm.Unknown;
}

/// <summary>Un message d'un capteur, tel quel. Table découpée par jour, gardée 7 jours.</summary>
public sealed class SensorMessage : IAccountOwned
{
    public const int MaxTopic = 500;
    public const int MaxClient = 200;

    /// <summary>Combien de messages tirés de ses derniers messages restent, une fois le capteur qualifié.</summary>
    public const int KeptOnceRead = 500;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Son rang parmi ceux du capteur, donné par la base : aucun trou, aucun ex æquo. Zéro pour un exemple collé.</summary>
    public long Number { get; set; }
    /// <summary>Quand Kiwibi l'a reçu.</summary>
    public DateTimeOffset At { get; set; }
    /// <summary>L'heure de la mesure, quand l'envoi la donne à part. Null : celle de la réception.</summary>
    public DateTimeOffset? MeasuredAt { get; set; }
    public Guid AccountId { get; set; }
    public required string SensorId { get; set; }
    /// <summary>L'adresse MQTT choisie par le capteur : une indication.</summary>
    public required string Topic { get; set; }
    /// <summary>Le nom que le capteur se donne : une indication aussi.</summary>
    public string Client { get; set; } = "";
    public required byte[] Payload { get; set; }
    /// <summary>Un exemple collé à l'écran, pas envoyé par le capteur.</summary>
    public bool Pasted { get; set; }
}
