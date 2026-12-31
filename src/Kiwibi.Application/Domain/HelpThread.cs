namespace Kiwibi.Application.Domain;

/// <summary>De quoi parle une demande d'aide.</summary>
public enum HelpSubject
{
    /// <summary>Une carte ne se connecte pas.</summary>
    Connection,
    /// <summary>Une alerte, un e-mail ou une notification.</summary>
    Alerts,
    /// <summary>Le compte, les membres, la connexion.</summary>
    Account,
    Other,
}

public enum HelpState
{
    /// <summary>Le client attend une réponse du support.</summary>
    Waiting,
    /// <summary>Le support a répondu : c'est au client.</summary>
    Answered,
    Closed,
}

/// <summary>
/// Une demande d'aide écrite depuis Kiwibi : un sujet, un fil de messages entre son auteur et l'équipe Kiwibi, et ce
/// que Kiwibi savait au moment de l'envoi (<see cref="HelpContext"/>). L'administration la lit par des vues ; elle y
/// répond par une demande à Kiwibi (<see cref="SupportKind.HelpReply"/>), sans jamais écrire dans ces tables.
/// </summary>
public sealed class HelpThread : IAccountOwned
{
    public const int MaxText = 2000;
    /// <summary>Demandes ouvertes (pas fermées) d'un même compte.</summary>
    public const int MaxOpen = 5;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid AuthorId { get; set; }
    /// <summary>Son nom au moment de l'envoi : il reste lisible s'il quitte le compte.</summary>
    public required string AuthorName { get; set; }
    public HelpSubject Subject { get; set; }
    /// <summary>L'appareil concerné, s'il en a choisi un ; null aussi s'il a été supprimé depuis.</summary>
    public string? DeviceId { get; set; }
    public required HelpContext Context { get; set; }
    public HelpState State { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Le dernier message, de l'un ou de l'autre.</summary>
    public DateTimeOffset LastAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public List<HelpMessage> Messages { get; set; } = [];
}

/// <summary>Un message d'une demande d'aide, du client ou de l'équipe Kiwibi.</summary>
public sealed class HelpMessage : IAccountOwned
{
    /// <summary>Une capture d'écran, recadrée et réduite par le navigateur.</summary>
    public const int MaxImage = 1024 * 1024;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid ThreadId { get; set; }
    public DateTimeOffset At { get; set; }
    /// <summary>Écrit par l'équipe Kiwibi.</summary>
    public bool FromSupport { get; set; }
    /// <summary>Le nom du membre, ou le prénom du collaborateur : jamais son adresse.</summary>
    public required string AuthorName { get; set; }
    public required string Text { get; set; }
    /// <summary>Un JPEG, gardé tel que le client l'a envoyé : il l'a choisi en sachant qu'il part à l'équipe Kiwibi.</summary>
    public byte[]? Image { get; set; }
}

/// <summary>
/// Ce que Kiwibi joint d'office à une demande, montré au client avant l'envoi. Jamais de mesures, de positions, de noms
/// de lieux ni de photos : les règles de l'administration.
/// </summary>
/// <param name="Browser">Le navigateur tel qu'il se présente.</param>
/// <param name="Page">La page d'où la personne écrit, sans ce qui suit « ? » ni « # ».</param>
public sealed record HelpContext(string App, string? Browser, string Language, string? Page, string Role, HelpDeviceContext? Device);

/// <summary>Ce qu'on sait de l'appareil choisi, en français pour l'équipe Kiwibi.</summary>
/// <param name="Cause">Pourquoi Kiwibi le croit hors ligne, s'il l'est.</param>
/// <param name="CardError">La dernière erreur de connexion annoncée par la carte.</param>
public sealed record HelpDeviceContext(
    string Id, string? Model, string? Category, string? Version, string? Sdk, bool Online, DateTimeOffset? LastSeenAt,
    string? Cause, string? CardError, int? CardErrorCount, int? Wifi);
