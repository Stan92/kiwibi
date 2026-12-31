using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Catalogs;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Kiwibi.Core.History;
using Kiwibi.Core.Search;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Search;

/// <summary>Un résultat de la recherche globale : la fenêtre du navigateur l'ajoute à ses pages et actions.</summary>
/// <param name="Key">Unique : reconnaît aussi une recherche récente.</param>
/// <param name="Link">La page à ouvrir ; <paramref name="Query"/>, ses paramètres.</param>
/// <summary>Un résultat ; sans lien, il ne fait que renseigner (un membre pour un simple utilisateur).</summary>
public sealed record SearchResult(string Key, Text Group, string Icon, string Name, string? Detail, string? Link, Dictionary<string, string>? Query = null);

/// <summary>
/// La recherche globale de Kiwibi, dans les seuls lieux que la personne voit (les filtres de la base) : appareils,
/// lieux, ampoules, réglages, règles d'alerte, scénarios, programmations, et membres pour un administrateur.
/// Jamais les mesures, le journal, les photos ni le texte des messages.
/// </summary>
public sealed record SearchAccount(string? Query);

public sealed class SearchAccountHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs)
    : IQueryHandler<SearchAccount, List<SearchResult>>
{
    private const int Size = SearchText.PerGroup;

    public async Task<List<SearchResult>> HandleAsync(SearchAccount query, CancellationToken stop)
    {
        if (SearchText.Clean(query.Query) is not { } q) return [];
        var like = Paging.Containing(q)!;
        var manager = current.Role != MemberRole.User;
        var results = new List<SearchResult>();

        // Les noms : sans accent ni majuscule, ou proches à une faute de frappe près (pg_trgm), les plus proches d'abord.
        var devices = await db.Devices.AsNoTracking()
            .Where(d => EF.Functions.ILike(EF.Functions.Unaccent(d.Name), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.ILike(d.Id, like, Paging.Escape)
                || EF.Functions.TrigramsAreWordSimilar(EF.Functions.Unaccent(q), EF.Functions.Unaccent(d.Name)))
            .OrderByDescending(d => EF.Functions.TrigramsWordSimilarity(EF.Functions.Unaccent(q), EF.Functions.Unaccent(d.Name))).ThenBy(d => d.Name)
            .Take(Size)
            .Select(d => new { d.Id, d.Name, Place = db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).FirstOrDefault() })
            .ToListAsync(stop);
        results.AddRange(devices.Select(d => new SearchResult($"device:{d.Id}", T("Appareils"), "bi-cpu", d.Name, d.Place, $"/devices/{d.Id}")));

        var places = await db.Places.AsNoTracking()
            .Where(p => EF.Functions.ILike(EF.Functions.Unaccent(p.Name), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.TrigramsAreWordSimilar(EF.Functions.Unaccent(q), EF.Functions.Unaccent(p.Name)))
            .OrderByDescending(p => EF.Functions.TrigramsWordSimilarity(EF.Functions.Unaccent(q), EF.Functions.Unaccent(p.Name))).ThenBy(p => p.Name)
            .Take(Size)
            .Select(p => new { p.Id, p.Name, Devices = db.Devices.Count(d => d.PlaceId == p.Id) })
            .ToListAsync(stop);
        results.AddRange(places.Select(p => new SearchResult($"place:{p.Id}", T("Lieux"), "bi-geo-alt", p.Name,
            p.Devices == 1 ? T("1 appareil").ToString() : T($"{p.Devices} appareils").ToString(), "/devices", new() { ["place"] = p.Id.ToString() })));

        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => EF.Functions.ILike(EF.Functions.Unaccent(r.Name), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.TrigramsAreWordSimilar(EF.Functions.Unaccent(q), EF.Functions.Unaccent(r.Name)))
            .OrderByDescending(r => EF.Functions.TrigramsWordSimilarity(EF.Functions.Unaccent(q), EF.Functions.Unaccent(r.Name))).ThenBy(r => r.Name)
            .Take(Size)
            .Select(r => new { r.Id, r.Name, Place = db.Places.Where(p => p.Id == r.PlaceId).Select(p => p.Name).FirstOrDefault() })
            .ToListAsync(stop);
        results.AddRange(rooms.Select(r => new SearchResult($"room:{r.Id}", T("Pièces"), "bi-door-open", r.Name, r.Place,
            "/devices", new() { ["room"] = r.Id.ToString() })));

        // Ce qui ne se cherche qu'en mémoire : les ampoules (dans l'appareil), les réglages et les programmations (noms du catalogue).
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var cards = await db.Devices.AsNoTracking().OrderBy(d => d.Name)
            .Select(d => new { d.Id, d.Name, d.Contract, d.Capabilities, d.Elements }).ToListAsync(stop);
        var names = cards.ToDictionary(c => c.Id, c => c.Name);
        var orders = cards.ToDictionary(c => c.Id, c => catalog.For(c.Contract));

        results.AddRange(cards
            .SelectMany(c => c.Elements.Where(e => SearchText.Matches(q, e.Name)).Select(e => (Card: c, Element: e)))
            .Take(Size)
            .Select(x => new SearchResult($"element:{x.Card.Id}:{x.Element.Id}", T("Ampoules"), "bi-lightbulb", x.Element.Name, x.Card.Name,
                $"/devices/{x.Card.Id}", new() { ["tab"] = "orders" })));

        results.AddRange(cards
            .SelectMany(c => c.Capabilities.Select(orders[c.Id].FindOrder).OfType<Order>()
                .Where(o => !o.Internal && SearchText.Matches(q, o.Name, o.Group))
                .Select(o => (Card: c, Order: o)))
            .Take(Size)
            .Select(x => new SearchResult($"setting:{x.Card.Id}:{x.Order.Code}", T("Réglages"), "bi-sliders", x.Order.Name,
                x.Order.Group is { } group ? $"{x.Card.Name} · {group}" : x.Card.Name, $"/devices/{x.Card.Id}", new() { ["tab"] = "orders" })));

        var rules = await db.AlertRules.AsNoTracking()
            .Where(r => EF.Functions.ILike(EF.Functions.Unaccent(r.Name), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.TrigramsAreWordSimilar(EF.Functions.Unaccent(q), EF.Functions.Unaccent(r.Name)))
            .OrderBy(r => r.Name).Take(Size)
            .Select(r => new { r.Id, r.Name, r.DeviceId,
                Place = db.Rooms.Where(o => o.Id == r.RoomId).Select(o => o.Name).FirstOrDefault() ?? db.Places.Where(p => p.Id == r.PlaceId).Select(p => p.Name).FirstOrDefault() })
            .ToListAsync(stop);
        results.AddRange(rules.Select(r => r.DeviceId is { } device && names.TryGetValue(device, out var name)
            ? new SearchResult($"rule:{r.Id}", T("Règles d'alerte"), "bi-bell", r.Name, name, $"/devices/{device}", new() { ["tab"] = "alerts" })
            : new SearchResult($"rule:{r.Id}", T("Règles d'alerte"), "bi-bell", r.Name, r.Place, "/alerts")));

        var scenarios = await db.Scenarios.AsNoTracking()
            .Where(s => EF.Functions.ILike(EF.Functions.Unaccent(s.Name), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.TrigramsAreWordSimilar(EF.Functions.Unaccent(q), EF.Functions.Unaccent(s.Name)))
            .OrderBy(s => s.Name).Take(Size).Select(s => new { s.Id, s.Name, s.DeviceId, Place = s.Place == null ? null : s.Place.Name }).ToListAsync(stop);
        // Seul un administrateur ouvre un scénario ; les autres voient la liste.
        results.AddRange(scenarios.Select(s => new SearchResult($"scenario:{s.Id}", T("Scénarios"), "bi-diagram-2", s.Name,
            s.DeviceId is null ? s.Place : names.GetValueOrDefault(s.DeviceId), manager ? $"/automations/{s.Id}" : "/automations")));

        var schedules = await db.Schedules.AsNoTracking().Where(s => s.DeviceId != null).Select(s => new { s.Id, DeviceId = s.DeviceId!, s.Type }).ToListAsync(stop);
        results.AddRange(schedules
            .Select(s => (Schedule: s, Order: orders.TryGetValue(s.DeviceId, out var own) ? own.FindOrder(s.Type) : null))
            .Where(x => x.Order is not null && SearchText.Matches(q, names[x.Schedule.DeviceId], x.Order.Name, x.Order.Group))
            .Take(Size)
            .Select(x => new SearchResult($"schedule:{x.Schedule.Id}", T("Programmations"), "bi-calendar-event",
                $"{names[x.Schedule.DeviceId]}, {x.Order!.Name}", x.Order.Group, $"/devices/{x.Schedule.DeviceId}", new() { ["tab"] = "automations" })));

        var lit = await db.Schedules.AsNoTracking().Where(s => s.PlaceId != null && s.SceneId == null).Select(s => new
        {
            s.Id, s.Type, s.Data, Place = s.Place!.Name, Room = db.Rooms.Where(r => r.Id == s.RoomId).Select(r => r.Name).FirstOrDefault(),
        }).ToListAsync(stop);
        results.AddRange(lit
            .Select(s => (Schedule: s, Name: RoomLights.Read(s.Type, s.Data) == true ? T("Allumer les lumières") : T("Éteindre les lumières")))
            .Where(x => SearchText.Matches(q, x.Schedule.Room ?? x.Schedule.Place, x.Name.ToString(), null))
            .Take(Size)
            .Select(x => new SearchResult($"schedule:{x.Schedule.Id}", T("Programmations"), "bi-calendar-event",
                $"{x.Name} : {x.Schedule.Room ?? x.Schedule.Place}", x.Schedule.Place, "/automations", new() { ["tab"] = "schedules" })));

        var launched = await db.Schedules.AsNoTracking().Where(s => s.SceneId != null).Select(s => new
        {
            s.Id, Place = s.Place!.Name, Name = db.Scenes.Where(x => x.Id == s.SceneId).Select(x => x.Name).FirstOrDefault(),
        }).ToListAsync(stop);
        results.AddRange(launched.Where(s => s.Name is not null && SearchText.Matches(q, s.Name, s.Place, null)).Take(Size)
            .Select(s => new SearchResult($"schedule:{s.Id}", T("Programmations"), "bi-calendar-event", s.Name!, s.Place, "/automations", new() { ["tab"] = "schedules" })));

        // Les membres, jamais pendant une assistance : un administrateur les trouve par nom ou adresse et ouvre « Utilisateurs » ;
        // un simple utilisateur, comme avec Kiwa, ne trouve que leur nom et leur rôle.
        if (current.Assistance is null)
        {
            var mine = db.Memberships.AsNoTracking().Where(m => m.AccountId == current.Id);
            mine = manager
                ? mine.Where(m => EF.Functions.ILike(EF.Functions.Unaccent(m.User!.DisplayName), EF.Functions.Unaccent(like), Paging.Escape)
                    || EF.Functions.ILike(m.User!.Email!, like, Paging.Escape))
                : mine.Where(m => EF.Functions.ILike(EF.Functions.Unaccent(m.User!.DisplayName), EF.Functions.Unaccent(like), Paging.Escape));
            var members = await mine.OrderBy(m => m.User!.DisplayName).Take(Size)
                .Select(m => new { m.UserId, m.User!.DisplayName, m.User.Email, m.Role }).ToListAsync(stop);
            results.AddRange(members.Select(m => manager
                ? new SearchResult($"member:{m.UserId}", T("Membres"), "bi-person", m.DisplayName, m.Email, "/users")
                : new SearchResult($"member:{m.UserId}", T("Membres"), "bi-person", m.DisplayName, SettingHistory.RoleName(m.Role.ToString()).ToString(), null)));
        }
        return results;
    }
}
