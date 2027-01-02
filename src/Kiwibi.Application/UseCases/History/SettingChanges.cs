using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.History;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;
using static Kiwibi.Core.Languages.Text;

namespace Kiwibi.Application.History;

/// <summary>Une ligne de l'historique, prête à lire dans la langue de la demande.</summary>
/// <param name="Author">« Camille », « Camille, via Kiwa », « Assistance Kiwibi · Léa », « Kiwibi ».</param>
/// <param name="Changes">« Seuil : 30 → 35 », un par champ modifié.</param>
public sealed record SettingChangeView(
    Guid Id, DateTimeOffset At, ChangeSubject Subject, ChangeAction Action, Text SubjectName, Text ActionName,
    string TargetId, string TargetName, ChangeOrigin Origin, Guid? AuthorId, Text Author, Text[] Changes);

/// <param name="Target">Un seul élément : un appareil, pour son journal.</param>
public sealed record ListSettingChanges(ChangeSubject? Subject, Guid? Author, Period Period, int Page, string? Target = null);

/// <summary>
/// L'historique des réglages, avec les droits de la page : tout le compte pour le super administrateur, ce qui touche
/// ses lieux pour un administrateur. Null pour un simple utilisateur, qui ne règle rien.
/// </summary>
public sealed class ListSettingChangesHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs)
    : IQueryHandler<ListSettingChanges, Page<SettingChangeView>?>
{
    /// <summary>Ce qui regarde tout le compte : le super administrateur seul le voit.</summary>
    private static readonly ChangeSubject[] AccountWide = [ChangeSubject.Account, ChangeSubject.AiKey, ChangeSubject.OwnAi, ChangeSubject.Assistance];

    public async Task<Page<SettingChangeView>?> HandleAsync(ListSettingChanges query, CancellationToken stop)
    {
        if (Filtered(db, current, query) is not { } found) return null;
        var page = await found.OrderByDescending(c => c.At).ThenByDescending(c => c.Id).ToPageAsync(await found.CountAsync(stop), query.Page, stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        return new Page<SettingChangeView>([.. page.Items.Select(c => View(c, catalog))], page.Total, page.Number, page.Size);
    }

    /// <summary>Les lignes que la demande désigne, avec les droits de la page ; null pour un simple utilisateur.</summary>
    public static IQueryable<SettingChange>? Filtered(KiwibiDbContext db, CurrentAccount current, ListSettingChanges query)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var found = db.SettingChanges.AsNoTracking();
        if (current.Places is { } places)
            found = found.Where(c => !AccountWide.Contains(c.Subject) && c.PlaceIds.Any(p => places.Contains(p)));
        if (query.Subject is { } subject) found = found.Where(c => c.Subject == subject);
        if (query.Author is { } author) found = found.Where(c => c.AuthorId == author);
        if (query.Target is { } target) found = found.Where(c => c.TargetId == target);
        if (query.Period.From is { } from) found = found.Where(c => c.At >= from);
        if (query.Period.To is { } to) found = found.Where(c => c.At < to);
        return found;
    }

    public static SettingChangeView View(SettingChange c, Catalog catalog) => new(
        c.Id, c.At, c.Subject, c.Action, SettingHistory.Of(c.Subject), SettingHistory.Of(c.Action), c.TargetId, c.TargetName,
        c.Origin, c.AuthorId, Author(c), [.. c.Fields.Select(f => SettingHistory.Describe(c.Subject, f, (kind, code) => Name(catalog, kind, code)))]);

    public static Text Author(SettingChange c) => c.Origin switch
    {
        ChangeOrigin.Kiwibi => T("Kiwibi"),
        ChangeOrigin.Assistance => T($"Assistance Kiwibi · {c.AuthorName ?? ""}"),
        ChangeOrigin.Assistant => T($"{c.AuthorName ?? ""}, via Kiwa"),
        _ => Ready(c.AuthorName ?? ""),
    };

    /// <summary>Le nom d'une mesure, d'un ordre ou d'une catégorie, dans la langue du catalogue.</summary>
    private static Text? Name(Catalog catalog, FieldKind kind, string code) => kind switch
    {
        FieldKind.Signal => (catalog.Find(code, SignalKind.Measure) ?? catalog.Find(code, SignalKind.Event))?.Name is { } name ? Ready(name) : null,
        // Ces deux-là ne sont au catalogue d'aucune carte.
        FieldKind.Order when code == RoomLights.Order => T("Lumières d'une pièce"),
        FieldKind.Order when code == SceneSteps.Order => T("Ambiance"),
        FieldKind.Order => catalog.FindOrder(code)?.Name is { } name ? Ready(name) : null,
        FieldKind.Category => Categories.Find(code)?.Name,
        _ => null,
    };
}
