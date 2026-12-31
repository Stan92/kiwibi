namespace Kiwibi.Core.Announcements;

/// <summary>La couleur du bandeau, et si on peut le masquer.</summary>
public enum AnnouncementKind { Information, Maintenance, Incident }

public enum AnnouncementState { Coming, Current, Ended }

/// <summary>Un message de l'équipe de Kiwibi, montré à tous les clients entre son début et sa fin.</summary>
public sealed record Announcement
{
    public Guid Id { get; init; }
    public AnnouncementKind Kind { get; init; }
    public string Text { get; init; } = "";
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    /// <summary>Un bandeau masqué revient quand l'annonce change.</summary>
    public DateTimeOffset ChangedAt { get; init; }

    public AnnouncementState StateAt(DateTimeOffset now) =>
        now >= EndsAt ? AnnouncementState.Ended : now < StartsAt ? AnnouncementState.Coming : AnnouncementState.Current;
}

public static class AnnouncementRules
{
    public const int MaxText = 300;
    /// <summary>Une annonce oubliée ne reste pas affichée.</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromDays(7);

    /// <summary>Erreur non nulle si l'annonce ne peut pas être publiée ainsi. « others » : les autres annonces connues.</summary>
    public static Text? Check(Announcement announcement, Announcement? before, IEnumerable<Announcement> others, DateTimeOffset now)
    {
        if (before?.StateAt(now) == AnnouncementState.Ended) return T("Cette annonce est terminée : elle ne se modifie plus.");
        if (announcement.Text.Trim().Length is 0) return T("Écrivez le texte de l'annonce.");
        if (announcement.Text.Length > MaxText) return T($"Le texte fait {MaxText} caractères au plus.");
        if (!Enum.IsDefined(announcement.Kind)) return T("Cette sorte d'annonce n'existe pas.");
        if (announcement.EndsAt <= now) return T("La fin doit être à venir.");
        if (announcement.EndsAt <= announcement.StartsAt) return T("La fin doit suivre le début.");
        if (announcement.EndsAt - announcement.StartsAt > MaxLength) return T("Une annonce dure une semaine au plus.");
        var overlap = others.FirstOrDefault(o => o.Id != announcement.Id && o.StateAt(now) != AnnouncementState.Ended
            && o.StartsAt < announcement.EndsAt && announcement.StartsAt < o.EndsAt);
        return overlap is null ? null : T($"Elle tomberait en même temps que l'annonce « {Short(overlap.Text)} ».");
    }

    /// <summary>L'annonce à montrer maintenant, s'il y en a une.</summary>
    public static Announcement? Current(IEnumerable<Announcement> all, DateTimeOffset now) =>
        all.Where(a => a.StateAt(now) == AnnouncementState.Current).OrderBy(a => a.StartsAt).FirstOrDefault();

    /// <summary>Le prochain moment où l'annonce montrée change : un début ou une fin.</summary>
    public static DateTimeOffset? NextChange(IEnumerable<Announcement> all, DateTimeOffset now) =>
        all.SelectMany(a => new[] { a.StartsAt, a.EndsAt }).Where(t => t > now).DefaultIfEmpty().Min() is var next && next > now ? next : null;

    private static string Short(string text) => text.Length > 40 ? $"{text[..40].TrimEnd()}…" : text;
}
