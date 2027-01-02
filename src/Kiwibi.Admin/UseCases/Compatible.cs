using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Compatibility;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Machines;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Compatibility;
using Kiwibi.Core.Search;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>Une liste qui sert ou a servi. <paramref name="Id"/> null : celle livrée avec Kiwibi.</summary>
public sealed record ReleaseView(Guid? Id, string Version, int Count, DateTimeOffset? ServedAt, string? ServedBy);

/// <param name="Changes">Combien de changements, par sorte.</param>
public sealed record ReadyView(Guid Id, string Version, DateTimeOffset FoundAt, Dictionary<ChangeSort, int> Changes);

/// <param name="Message">Ce que la personne doit savoir ; null si tout s'est bien passé.</param>
public sealed record CheckView(DateTimeOffset At, CheckOutcome Outcome, string? Message);

/// <param name="CanCheck">Faux : aucune source n'est réglée sur ce serveur.</param>
public sealed record CompatibleListsView(
    ReleaseView InService, int Machines, int Tried, List<ReleaseView> Before, ReadyView? Ready, CheckView? LastCheck, DateTimeOffset? NextCheckAt, bool CanCheck, bool Busy);

public sealed record ChangeView(string Name, string Kind, ChangeSort Sort, bool Works, string? About, List<string> Lost, List<string> Gained);

/// <summary>Les listes gardées dans la base, et celle livrée avec Kiwibi.</summary>
internal static class CompatibleShelf
{
    public const int Kept = 3;

    /// <param name="Id">Null : celle livrée avec Kiwibi.</param>
    public sealed record Served(Guid? Id, string Version, string[] Lines);

    public static async Task<Served> InServiceAsync(AdminDbContext db, CancellationToken stop) =>
        await db.CompatibleReleases.AsNoTracking().SingleOrDefaultAsync(r => r.State == ReleaseState.Current, stop) is { } r && CompatibleFile.Serves(r.Version, r.Pinned)
            ? new(r.Id, r.Version, CompatibleFile.Unpack(r.Content)) : new(null, CompatibleFile.BuiltInVersion, CompatibleFile.BuiltIn());

    /// <summary>La liste à relire, comparée à celle en service. Null : aucune n'attend.</summary>
    public static async Task<(CompatibleRelease Release, ZigbeeProposal Proposal)?> ProposalAsync(AdminDbContext db, CancellationToken stop) =>
        await db.CompatibleReleases.AsNoTracking().SingleOrDefaultAsync(r => r.State == ReleaseState.Ready, stop) is { } ready
            ? (ready, ZigbeeUpdate.Compare((await InServiceAsync(db, stop)).Lines, CompatibleFile.Unpack(ready.Content))) : null;

    /// <summary>Pour le journal.</summary>
    public static string Describe(IEnumerable<CompatibleChange> changes) =>
        string.Join(", ", changes.CountBy(c => c.Sort).Select(c => $"{c.Key} : {c.Value}"));
}

public sealed record GetCompatibleLists;

public sealed class GetCompatibleListsHandler(AdminDbContext db, CompatibleWatcher watcher) : IQueryHandler<GetCompatibleLists, CompatibleListsView>
{
    private static readonly Lazy<int> BuiltInCount = new(() => CompatibleFile.BuiltIn().Length);

    public async Task<CompatibleListsView> HandleAsync(GetCompatibleLists query, CancellationToken stop)
    {
        // Sans leur contenu : seule celle à relire est ouverte.
        var all = await db.CompatibleReleases.AsNoTracking().Where(r => r.State != ReleaseState.Ready)
            .OrderByDescending(r => r.ServedAt).Select(r => new { r.State, r.Pinned, View = new ReleaseView(r.Id, r.Version, r.Count, r.ServedAt, r.ServedBy) }).ToListAsync(stop);
        var builtIn = new ReleaseView(null, CompatibleFile.BuiltInVersion, BuiltInCount.Value, null, null);
        var service = all.SingleOrDefault(r => r.State == ReleaseState.Current && CompatibleFile.Serves(r.View.Version, r.Pinned))?.View ?? builtIn;
        var check = await db.CompatibleChecks.AsNoTracking().SingleOrDefaultAsync(stop);
        var ready = await CompatibleShelf.ProposalAsync(db, stop);
        return new(service, ModelLibrary.Known.Count, OwnCompatible.All.Count(d => d.Answer == Answer.Tried) + ZigbeeCompatible.TriedCount,
            [.. all.Select(r => r.View).Append(builtIn).Where(r => r.Id != service.Id)],
            ready is { } r ? new(r.Release.Id, r.Release.Version, r.Release.FoundAt, r.Proposal.Changes.CountBy(c => c.Sort).ToDictionary()) : null,
            check is null ? null : new(check.At, check.Outcome, Say(check)), watcher.NextAt(check), watcher.Enabled, watcher.Busy);
    }

    private static string? Say(CompatibleCheck c) => (c.Outcome switch
    {
        CheckOutcome.Unreachable => T("La source de la liste n'a pas répondu comme prévu. Kiwibi réessaiera demain."),
        CheckOutcome.Unreadable => T("Kiwibi n'a pas su lire la nouvelle liste. Si cela se répète le mois prochain, il faut adapter le programme."),
        CheckOutcome.Shrunk => T($"La nouvelle liste a perdu {c.Gone} des {c.Known} appareils connus : elle a sans doute changé de forme."),
        _ => null,
    })?.ToString();
}

/// <summary>Ce qui change avec la liste à relire, une sorte à la fois.</summary>
public sealed record ListCompatibleChanges(ChangeSort Sort, string? Search, int Page);

public sealed class ListCompatibleChangesHandler(AdminDbContext db) : IQueryHandler<ListCompatibleChanges, Page<ChangeView>>
{
    public async Task<Page<ChangeView>> HandleAsync(ListCompatibleChanges query, CancellationToken stop)
    {
        var words = SearchText.Fold(query.Search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = (await CompatibleShelf.ProposalAsync(db, stop))?.Proposal.Changes
            .Where(c => c.Sort == query.Sort && words.All(SearchText.Fold($"{c.Device.Name} {c.Device.About}").Contains)).ToList() ?? [];
        return found.Select(c => new ChangeView(
            c.Device.Name, c.Device.Kind.Name.ToString(), c.Sort, c.Device.Answer != Answer.No, c.Device.About,
            [.. c.Lost.Select(t => t.ToString())], [.. c.Gained.Select(t => t.ToString())])).ToList().ToPage(query.Page);
    }
}

/// <summary>
/// Met une liste en service : celle à relire, une ancienne, ou celle livrée avec Kiwibi (« Id » null). Kiwibi la prend
/// aussitôt, sans redémarrer.
/// </summary>
public sealed record ServeCompatible(Guid? Id, Visitor Visitor);

public sealed class ServeCompatibleHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock) : ICommandHandler<ServeCompatible, Done>
{
    public async Task<Result<Done>> HandleAsync(ServeCompatible command, CancellationToken stop)
    {
        var chosen = command.Id is { } id ? await db.CompatibleReleases.SingleOrDefaultAsync(r => r.Id == id, stop) : null;
        if (command.Id is not null && chosen is null) return Error.NotFound;
        var before = await CompatibleShelf.InServiceAsync(db, stop);
        if (chosen?.Id == before.Id) return Error.Invalid(T("Cette liste est déjà en service."));
        var fresh = chosen?.State == ReleaseState.Ready;
        string? detail = null;
        if (chosen is not null)
        {
            if (fresh)
            {
                // Comparée à celle du moment : les disparus y restent.
                var proposal = ZigbeeUpdate.Compare(before.Lines, CompatibleFile.Unpack(chosen.Content));
                if (proposal.Refused is not null) return Error.Invalid(T("Cette liste ne convient plus : cherchez-en une nouvelle."));
                (chosen.Content, chosen.Count, detail) = (CompatibleFile.Pack(proposal.Lines), proposal.Lines.Length, CompatibleShelf.Describe(proposal.Changes));
            }
            (chosen.ServedAt, chosen.ServedBy, chosen.Pinned) = (clock.GetUtcNow(), current.Email, !fresh);
        }

        await using var all = await db.Database.BeginTransactionAsync(stop);
        // L'ancienne d'abord : la base n'en accepte qu'une en service.
        await db.CompatibleReleases.Where(r => r.State == ReleaseState.Current).ExecuteUpdateAsync(r => r.SetProperty(x => x.State, ReleaseState.Former), stop);
        if (chosen is not null) chosen.State = ReleaseState.Current;
        journal.Note(current, fresh ? ActionKinds.CompatibleServed : ActionKinds.CompatibleRestored, command.Visitor,
            chosen?.Version ?? CompatibleFile.BuiltInVersion, $"{before.Version} → {chosen?.Version ?? CompatibleFile.BuiltInVersion}{(detail is null ? "" : $" ({detail})")}");
        await db.SaveChangesAsync(stop);
        var kept = await db.CompatibleReleases.Where(r => r.State == ReleaseState.Former).OrderByDescending(r => r.ServedAt).Take(CompatibleShelf.Kept).Select(r => r.Id).ToListAsync(stop);
        await db.CompatibleReleases.Where(r => r.State == ReleaseState.Former && !kept.Contains(r.Id)).ExecuteDeleteAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Compatible, [chosen?.Version ?? ""], stop);
        await all.CommitAsync(stop);
        return new Done();
    }
}

/// <summary>Écarte la liste à relire : cette version n'est plus proposée.</summary>
public sealed record IgnoreCompatible(Guid Id, Visitor Visitor);

public sealed class IgnoreCompatibleHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock) : ICommandHandler<IgnoreCompatible, Done>
{
    public async Task<Result<Done>> HandleAsync(IgnoreCompatible command, CancellationToken stop)
    {
        if (await db.CompatibleReleases.SingleOrDefaultAsync(r => r.Id == command.Id && r.State == ReleaseState.Ready, stop) is not { } ready) return Error.NotFound;
        var check = await db.CompatibleChecks.SingleOrDefaultAsync(stop);
        if (check is null) db.CompatibleChecks.Add(check = new CompatibleCheck { At = clock.GetUtcNow() });
        check.IgnoredVersion = ready.Version;
        db.CompatibleReleases.Remove(ready);
        journal.Note(current, ActionKinds.CompatibleIgnored, command.Visitor, ready.Version);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Cherche une nouvelle liste sans attendre le mois prochain.</summary>
public sealed record CheckCompatible(Visitor Visitor);

public sealed class CheckCompatibleHandler(AdminDbContext db, CompatibleWatcher watcher, CurrentOperator current, Journal journal) : ICommandHandler<CheckCompatible, Done>
{
    public async Task<Result<Done>> HandleAsync(CheckCompatible command, CancellationToken stop)
    {
        if (!watcher.Enabled) return Error.Invalid(T("Aucune source n'est réglée sur ce serveur."));
        if (watcher.Busy) return new Done();
        journal.Note(current, ActionKinds.CompatibleChecked, command.Visitor);
        await db.SaveChangesAsync(stop);
        watcher.Ask();
        return new Done();
    }
}
