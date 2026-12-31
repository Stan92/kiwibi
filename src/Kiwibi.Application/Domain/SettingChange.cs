using Kiwibi.Core.History;

namespace Kiwibi.Application.Domain;

/// <summary>Qui a fait un changement.</summary>
public enum ChangeOrigin
{
    /// <summary>Un membre, depuis une page.</summary>
    Person,
    /// <summary>Un membre, en acceptant une proposition de Kiwa.</summary>
    Assistant,
    /// <summary>Un collaborateur de Kiwibi, pendant un accès d'assistance.</summary>
    Assistance,
    /// <summary>Le service lui-même : corbeille vidée après 30 jours, webhook mis en pause, scénario suspendu.</summary>
    Kiwibi,
}

/// <summary>
/// Une ligne de l'historique des réglages : qui a changé quoi, et quand. Découpée par mois selon <see cref="At"/>,
/// effacée par pg_partman après <c>Kiwibi:SettingChangeRetentionMonths</c>. Rien de secret n'y est jamais écrit.
/// </summary>
public sealed class SettingChange : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public ChangeSubject Subject { get; set; }
    public ChangeAction Action { get; set; }
    /// <summary>L'identifiant de ce qui a changé, en texte : un lieu, un appareil, une personne…</summary>
    public required string TargetId { get; set; }
    /// <summary>Son nom au moment du changement : il reste lisible s'il est renommé ou supprimé ensuite.</summary>
    public required string TargetName { get; set; }
    /// <summary>Les lieux concernés : un administrateur voit la ligne s'il a l'un d'eux. Vide : tout le compte.</summary>
    public Guid[] PlaceIds { get; set; } = [];
    public ChangeOrigin Origin { get; set; }
    public Guid? AuthorId { get; set; }
    /// <summary>Le nom de qui l'a fait, gardé s'il quitte le compte ; pour l'assistance, le prénom du collaborateur.</summary>
    public string? AuthorName { get; set; }
    public FieldChange[] Fields { get; set; } = [];
}
