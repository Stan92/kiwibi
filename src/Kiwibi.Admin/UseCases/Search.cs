using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Search;
using Microsoft.EntityFrameworkCore;
using static Kiwibi.Core.Languages.Text;

namespace Kiwibi.Admin.UseCases;

/// <summary>Un résultat de la recherche globale de l'administration.</summary>
public sealed record AdminSearchResult(string Key, Text Group, string Icon, string Name, string? Detail, string Link, Dictionary<string, string>? Query = null);

/// <summary>
/// La recherche globale : comptes, utilisateurs des clients, appareils, collaborateurs (super administrateurs), annonces et catalogue.
/// Jamais les noms des lieux ni des appareils, que l'administration ne voit pas.
/// </summary>
public sealed record SearchAdmin(string? Query);

public sealed class SearchAdminHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<SearchAdmin, IReadOnlyList<AdminSearchResult>>
{
    private const int Size = SearchText.PerGroup;

    public async Task<IReadOnlyList<AdminSearchResult>> HandleAsync(SearchAdmin query, CancellationToken stop)
    {
        if (SearchText.Clean(query.Query) is not { } q) return [];
        var like = Paging.Containing(q)!;
        var start = Paging.StartingWith(q)!;
        var results = new List<AdminSearchResult>();

        // Les comptes : par leur nom, ou par le début de leur identifiant (le numéro montré dans le journal).
        var accounts = await db.Accounts
            .Where(a => EF.Functions.ILike(EF.Functions.Unaccent(a.Name), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.ILike(a.Id.ToString(), start, Paging.Escape))
            .OrderBy(a => a.Name).Take(Size).Select(a => new { a.Id, a.Name, a.Devices }).ToListAsync(stop);
        results.AddRange(accounts.Select(a => new AdminSearchResult($"account:{a.Id}", T("Comptes"), "bi-building", a.Name,
            $"{a.Id.ToString("N")[..8]} · {(a.Devices == 1 ? T("1 appareil") : T($"{a.Devices} appareils"))}", $"/accounts/{a.Id}")));

        // Les utilisateurs des clients : leur fiche est l'onglet « Utilisateurs » du compte, filtré sur eux.
        var members = await db.Members
            .Where(m => EF.Functions.ILike(EF.Functions.Unaccent(m.DisplayName), EF.Functions.Unaccent(like), Paging.Escape)
                || EF.Functions.ILike(m.Email!, like, Paging.Escape))
            .OrderBy(m => m.DisplayName).Take(Size)
            .Select(m => new { m.UserId, m.AccountId, m.DisplayName, m.Email, Account = db.Accounts.Where(a => a.Id == m.AccountId).Select(a => a.Name).FirstOrDefault() })
            .ToListAsync(stop);
        results.AddRange(members.Select(m => new AdminSearchResult($"member:{m.AccountId}:{m.UserId}", T("Utilisateurs"), "bi-person", m.DisplayName,
            $"{m.Email} · {m.Account}", $"/accounts/{m.AccountId}", new() { ["tab"] = "members", ["q"] = m.Email ?? m.DisplayName })));

        // Les appareils : par le début de leur identifiant seulement.
        var devices = await db.Devices.Where(d => EF.Functions.ILike(d.Id, start, Paging.Escape))
            .OrderBy(d => d.Id).Take(Size)
            .Select(d => new { d.Id, d.AccountId, d.Model, Account = db.Accounts.Where(a => a.Id == d.AccountId).Select(a => a.Name).FirstOrDefault() })
            .ToListAsync(stop);
        results.AddRange(devices.Select(d => new AdminSearchResult($"device:{d.Id}", T("Appareils"), "bi-cpu", d.Id,
            d.Model is null ? d.Account : $"{d.Model} · {d.Account}", $"/accounts/{d.AccountId}", new() { ["tab"] = "devices", ["q"] = d.Id })));

        // Les collaborateurs : seuls les super administrateurs voient leur liste.
        if (current.Role == OperatorRole.SuperAdministrator)
        {
            var operators = await db.Users.AsNoTracking()
                .Where(o => EF.Functions.ILike(EF.Functions.Unaccent(o.DisplayName), EF.Functions.Unaccent(like), Paging.Escape)
                    || EF.Functions.ILike(o.Email!, like, Paging.Escape))
                .OrderBy(o => o.DisplayName).Take(Size).Select(o => new { o.Id, o.DisplayName, o.Email }).ToListAsync(stop);
            results.AddRange(operators.Select(o => new AdminSearchResult($"operator:{o.Id}", T("Collaborateurs"), "bi-person-badge", o.DisplayName, o.Email, "/operators")));
        }

        var announcements = await db.Announcements.AsNoTracking()
            .Where(a => EF.Functions.ILike(EF.Functions.Unaccent(a.Text), EF.Functions.Unaccent(like), Paging.Escape))
            .OrderByDescending(a => a.StartsAt).Take(Size).Select(a => new { a.Id, a.Text, a.StartsAt }).ToListAsync(stop);
        results.AddRange(announcements.Select(a => new AdminSearchResult($"announcement:{a.Id}", T("Annonces"), "bi-megaphone",
            a.Text.Length > 80 ? $"{a.Text[..80]}…" : a.Text, null, "/announcements")));

        // Le catalogue : par le code, le nom français ou le nom anglais.
        var english = await db.CatalogNames.AsNoTracking()
            .Where(n => n.Language == "en" && (n.Key.StartsWith("signal:") || n.Key.StartsWith("order:"))
                && EF.Functions.ILike(EF.Functions.Unaccent(n.Text), EF.Functions.Unaccent(like), Paging.Escape))
            .Select(n => n.Key).ToListAsync(stop);
        var signalCodes = english.Where(k => k.StartsWith("signal:")).Select(k => k["signal:".Length..]).ToList();
        var orderCodes = english.Where(k => k.StartsWith("order:")).Select(k => k["order:".Length..]).ToList();
        var signals = await db.Signals.AsNoTracking()
            .Where(s => EF.Functions.ILike(s.Code, like, Paging.Escape) || signalCodes.Contains(s.Code)
                || EF.Functions.ILike(EF.Functions.Unaccent(s.Name), EF.Functions.Unaccent(like), Paging.Escape))
            .OrderBy(s => s.Name).Take(Size).Select(s => new { s.Code, s.Name, s.Kind }).ToListAsync(stop);
        var orders = await db.Orders.AsNoTracking().Where(o => !o.Internal)
            .Where(o => EF.Functions.ILike(o.Code, like, Paging.Escape) || orderCodes.Contains(o.Code)
                || EF.Functions.ILike(EF.Functions.Unaccent(o.Name), EF.Functions.Unaccent(like), Paging.Escape))
            .OrderBy(o => o.Name).Take(Size).Select(o => new { o.Code, o.Name }).ToListAsync(stop);
        results.AddRange(signals.Select(s => new AdminSearchResult($"signal:{s.Code}", T("Catalogue"),
            s.Kind == SignalKind.Event ? "bi-lightning" : "bi-thermometer-half", s.Name,
            $"{s.Code} · {(s.Kind == SignalKind.Event ? T("Événement") : T("Mesure"))}", "/catalog", new() { ["tab"] = s.Kind == SignalKind.Event ? "events" : "measures" })));
        results.AddRange(orders.Select(o => new AdminSearchResult($"order:{o.Code}", T("Catalogue"), "bi-sliders", o.Name,
            $"{o.Code} · {T("Ordre")}", "/catalog", new() { ["tab"] = "orders" })));
        return results;
    }
}

/// <summary>
/// Un résultat ouvert est noté au journal (qui, quoi, quand) : chercher une adresse est un accès à une donnée personnelle.
/// Ce qui est seulement tapé ne l'est pas, sinon le journal se remplirait de « du », « dup », « dupo ».
/// </summary>
public sealed record NoteSearchOpened(string Query, string Name, Visitor Visitor);

public sealed class NoteSearchOpenedHandler(AdminDbContext db, CurrentOperator current, Journal journal) : ICommandHandler<NoteSearchOpened, Done>
{
    public async Task<Result<Done>> HandleAsync(NoteSearchOpened command, CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(command.Name)) return Error.Invalid(T("Le résultat ouvert manque."));
        journal.Note(current, ActionKinds.SearchOpened, command.Visitor, command.Name.Trim(), $"« {command.Query.Trim()} »");
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
