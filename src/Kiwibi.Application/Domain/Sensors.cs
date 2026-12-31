namespace Kiwibi.Application.Domain;

/// <summary>
/// Un capteur du commerce pas encore qualifié : il a son accès et envoie des messages que Kiwibi ne sait pas encore lire. Ce
/// n'est pas un appareil : ni l'accueil, ni les alertes, ni les automatismes ne le connaissent. Son identifiant est celui
/// de l'appareil qu'il deviendra.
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
    /// <summary>Suspendu : sa liaison est coupée, son accès gardé.</summary>
    public bool Suspended { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    // Tenus par la fonction « intake.keep_message », la seule chose que la porte puisse faire dans la base.
    public DateTimeOffset? LastMessageAt { get; set; }
    public long MessageCount { get; set; }
    /// <summary>Le dernier message reçu mais pas gardé : la place d'une journée était prise.</summary>
    public DateTimeOffset? SkippedAt { get; set; }
    /// <summary>Le jour (UTC) des deux compteurs qui suivent.</summary>
    public DateOnly? KeptDay { get; set; }
    public int KeptCount { get; set; }
    public int KeptBytes { get; set; }
}

/// <summary>Un message d'un capteur, tel quel. Table découpée par jour, gardée 7 jours.</summary>
public sealed class SensorMessage : IAccountOwned
{
    public const int MaxTopic = 500;
    public const int MaxClient = 200;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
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
