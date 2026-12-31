using Kiwibi.Application.Domain;
using Kiwibi.Core.Messages;

namespace Kiwibi.Admin.Domain;

// Les vues du schéma « support », créées par Kiwibi.Cloud : seulement les colonnes que l'administration a le droit de lire.

public sealed class SupportAccount
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SuspendedAt { get; set; }
    public int Places { get; set; }
    public int Users { get; set; }
    public int Devices { get; set; }
    public int Online { get; set; }
    public DateTimeOffset? LastActivityAt { get; set; }
    /// <summary>Ses appareils à la corbeille, qui ne comptent pas dans <see cref="Devices"/>.</summary>
    public int InTrash { get; set; }
    /// <summary>Ses webhooks, sans leurs adresses : elles peuvent contenir un jeton du client.</summary>
    public int Webhooks { get; set; }
    /// <summary>Ceux en échec ou mis en pause par Kiwibi.</summary>
    public int WebhooksFailing { get; set; }
    /// <summary>La première connexion d'une de ses cartes, même mise à la corbeille depuis.</summary>
    public DateTimeOffset? FirstCardAt { get; set; }
    /// <summary>L'envoi de l'e-mail d'aide ; null s'il n'est pas parti, ni pour les comptes d'avant cet e-mail.</summary>
    public DateTimeOffset? HelpMailAt { get; set; }
    /// <summary>Client, démonstration ou bac à sable.</summary>
    public Kiwibi.Core.Accounts.AccountKind Kind { get; set; }
    /// <summary>Un espace du bac à sable : quand il sera effacé.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
}

public sealed class SupportMember
{
    public Guid AccountId { get; set; }
    public Guid UserId { get; set; }
    public required string DisplayName { get; set; }
    /// <summary>Pour l'assistant de l'administration seulement : jamais montré.</summary>
    public required string Pseudonym { get; set; }
    public string? Email { get; set; }
    public MemberRole Role { get; set; }
    public bool TwoFactorEnabled { get; set; }
    /// <summary>Invitée, elle n'a pas encore choisi son mot de passe.</summary>
    public bool Invited { get; set; }
    public bool EmailConfirmed { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FirstSignInAt { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }
}

/// <summary>Sans son nom : seule la position est montrée.</summary>
public sealed class SupportPlace
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int Devices { get; set; }
}

/// <summary>Sans son nom ni ce qu'il mesure.</summary>
public sealed class SupportDevice
{
    public required string Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public string? Model { get; set; }
    public string? Maker { get; set; }
    public string? Category { get; set; }
    public string? Version { get; set; }
    public string? Sdk { get; set; }
    /// <summary>Sa puce et ce qui a compilé son programme, si son SDK le dit.</summary>
    public DeviceHardware? Hardware { get; set; }
    /// <summary>Les marques et modèles des capteurs derrière elle, et combien : jamais leur nom.</summary>
    public DeviceSensor[] Sensors { get; set; } = [];
    public bool Online { get; set; }
    /// <summary>La carte a une clé : elle peut se connecter.</summary>
    public bool Linked { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FirstSeenAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
}

public sealed class SupportAiMonth
{
    public Guid AccountId { get; set; }
    public int Calls { get; set; }
}

/// <summary>Combien de fois un code du catalogue sert, et où : seulement un nombre.</summary>
public sealed class SupportCatalogUse
{
    public required string Code { get; set; }
    /// <summary>« Signal » ou « Order ».</summary>
    public required string Kind { get; set; }
    /// <summary>« devices », « events », « rules », « scenarios », « schedules » ou « favorites ».</summary>
    public required string Source { get; set; }
    public int Uses { get; set; }
}

/// <summary>Un accès d'assistance ouvert par un client (vue <c>support.Grants</c>).</summary>
public sealed class SupportGrantRow
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public DateTimeOffset OpenedAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? Reason { get; set; }
    public bool Photos { get; set; }
    public bool Changes { get; set; }
}

/// <summary>Ce qui a été fait pendant un accès (vue <c>support.GrantEvents</c>).</summary>
public sealed class SupportGrantEventRow
{
    public Guid Id { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid? GrantId { get; set; }
    public Kiwibi.Application.Domain.SupportGrantEventKind Kind { get; set; }
    public string? By { get; set; }
    public string? Subject { get; set; }
}

/// <summary>
/// Un ticket d'entrée en assistance, tel que l'administration le dépose : sans la date d'usage, que Kiwibi seul écrit
/// (EF la relirait après l'ajout, et l'administration n'a pas le droit de lire cette table).
/// </summary>
public sealed class SupportTicketRow
{
    public required string Hash { get; set; }
    public Guid GrantId { get; set; }
    public Guid OperatorId { get; set; }
    public required string Operator { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>Une ligne de l'état du parc : un modèle et ses versions, tous comptes confondus, sans rien d'un compte.</summary>
public sealed class SupportFleetRow
{
    public string? Model { get; set; }
    public string? Version { get; set; }
    public string? Sdk { get; set; }
    public int Devices { get; set; }
    public int Accounts { get; set; }
    public int Online { get; set; }
    /// <summary>Passages hors ligne sur 7 jours, toutes cartes ensemble.</summary>
    public int Cuts { get; set; }
    /// <summary>Redémarrages subis sur 7 jours (plantage, programme bloqué, tension trop basse), toutes cartes ensemble.</summary>
    public int Crashes { get; set; }
}

/// <summary>Une demande d'aide d'un client, lue par la vue de Kiwibi.</summary>
public sealed class SupportHelpThread
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public required string AuthorName { get; set; }
    public HelpSubject Subject { get; set; }
    public string? DeviceId { get; set; }
    public required HelpContext Context { get; set; }
    public HelpState State { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public sealed class SupportHelpMessage
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid ThreadId { get; set; }
    public DateTimeOffset At { get; set; }
    public bool FromSupport { get; set; }
    public required string AuthorName { get; set; }
    public required string Text { get; set; }
    public bool HasImage { get; set; }
}

public sealed class SupportHelpImage
{
    public Guid Id { get; set; }
    public required byte[] Image { get; set; }
}

/// <summary>
/// Qui s'occupe d'une demande d'aide. Propre à l'administration (son schéma) : le client n'en sait rien. Supprimée
/// avec la demande par le nettoyage, ou laissée seule : elle ne vise alors plus rien.
/// </summary>
public sealed class HelpAssignment
{
    public Guid ThreadId { get; set; }
    public Guid OperatorId { get; set; }
    public DateTimeOffset At { get; set; }
}
