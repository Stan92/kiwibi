namespace Kiwibi.Admin.Domain;

public enum NoteKind { Call, Email, Remark, Todo }

/// <summary>
/// Une note de travail sur un compte client : vue des collaborateurs seulement, jamais du client. Elle fait partie de
/// ses données : effacée avec le compte (signal de Kiwibi), et donnée par un super administrateur s'il la demande.
/// </summary>
public sealed class AccountNote
{
    public const int MaxText = 2000;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public NoteKind Kind { get; set; }
    public required string Text { get; set; }
    /// <summary>Une seule par compte : montrée sous l'en-tête de la fiche, quel que soit l'onglet.</summary>
    public bool Pinned { get; set; }
    /// <summary>Pour « À faire » : le jour du rappel, à l'heure de l'administration.</summary>
    public DateOnly? RemindOn { get; set; }
    public bool Done { get; set; }
    /// <summary>L'e-mail du rappel est parti.</summary>
    public DateTimeOffset? RemindedAt { get; set; }
    /// <summary>Null si son auteur a été retiré : la note reste.</summary>
    public Guid? AuthorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EditedAt { get; set; }
}
