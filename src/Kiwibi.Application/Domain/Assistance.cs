namespace Kiwibi.Application.Domain;

/// <summary>
/// Un accès d'assistance, ouvert par le super administrateur d'un compte : pendant sa durée, un collaborateur de Kiwibi
/// voit le compte dans Kiwibi, et le modifie si c'est permis. Un seul ouvert à la fois par compte.
/// </summary>
public sealed class SupportGrant : IAccountOwned
{
    public const int MaxReason = 200;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid OpenedBy { get; set; }
    public DateTimeOffset OpenedAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    /// <summary>Fermé avant la fin par le client.</summary>
    public DateTimeOffset? ClosedAt { get; set; }
    public string? Reason { get; set; }
    public bool Photos { get; set; }
    public bool Changes { get; set; }
    /// <summary>Pour n'envoyer qu'une fois l'e-mail de la première session, de la première modification et de la fin.</summary>
    public DateTimeOffset? FirstSessionAt { get; set; }
    public DateTimeOffset? FirstChangeAt { get; set; }
    public DateTimeOffset? EndNoticedAt { get; set; }

    public bool IsOpenAt(DateTimeOffset now) => ClosedAt is null && EndsAt > now;
}

/// <summary>
/// Le passage de l'administration à Kiwibi : un code à usage unique, valable deux minutes, dont seule l'empreinte est
/// gardée. L'administration n'a que le droit d'en ajouter, et la base refuse un ticket pour un accès qui n'est pas ouvert.
/// </summary>
public sealed class SupportTicket
{
    public required string Hash { get; set; }
    public Guid GrantId { get; set; }
    public Guid OperatorId { get; set; }
    public required string Operator { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

public enum SupportGrantEventKind { Opened, Extended, Changed, Closed, Ended, Asked, SessionOpened, Viewed, Modified }

/// <summary>
/// Ce qui s'est passé pendant un accès d'assistance, montré au client et à l'administration. Table découpée par mois et
/// gérée par pg_partman.
/// </summary>
public sealed class SupportGrantEvent : IAccountOwned
{
    public const int MaxSubject = 300;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid? GrantId { get; set; }
    public SupportGrantEventKind Kind { get; set; }
    /// <summary>Le prénom du collaborateur, ou le nom du membre qui a ouvert, prolongé ou fermé l'accès.</summary>
    public string? By { get; set; }
    /// <summary>En mots : « Lampe du garage », « Commande envoyée · Lampe du garage ».</summary>
    public string? Subject { get; set; }
}
