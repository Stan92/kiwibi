using System.Text.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>Combien de fois un code sert, et où (« devices », « rules »…).</summary>
public sealed record CatalogUse(string Source, int Uses);

/// <param name="English">Son nom en anglais ; null : pas traduit, Kiwibi montre le français.</param>
public sealed record SignalRow(Signal Signal, CatalogUse[] Uses, string? English);

/// <param name="English">Ses noms en anglais, partie par partie.</param>
public sealed record OrderRow(Order Order, CatalogUse[] Uses, OrderNames English);

public sealed record CatalogCounts(int Measures, int Events, int Orders);

public static class CatalogUses
{
    public const string Signal = "Signal";
    public const string Order = "Order";

    public static async Task<Dictionary<string, CatalogUse[]>> OfAsync(AdminDbContext db, string kind, IEnumerable<string> codes, CancellationToken stop)
    {
        var wanted = codes.ToArray();
        return (await db.CatalogUses.Where(u => u.Kind == kind && wanted.Contains(u.Code)).ToListAsync(stop))
            .GroupBy(u => u.Code)
            .ToDictionary(g => g.Key, g => g.GroupBy(u => u.Source).Select(s => new CatalogUse(s.Key, s.Sum(u => u.Uses))).ToArray());
    }

    public static async Task<CatalogUse[]> OfAsync(AdminDbContext db, string kind, string code, CancellationToken stop) =>
        (await OfAsync(db, kind, [code], stop)).GetValueOrDefault(code) ?? [];

    /// <summary>« 3 règles d'alerte et 12 appareils » : de quoi comprendre pourquoi une suppression est refusée.</summary>
    public static Kiwibi.Core.Languages.Text Describe(CatalogUse[] uses) => Kiwibi.Core.Languages.Text.Join(", ", [.. uses.Select(u => (u.Source, u.Uses) switch
    {
        ("devices" or "events", 1) => T("1 appareil"),
        ("devices" or "events", var n) => T($"{n} appareils"),
        ("rules", 1) => T("1 règle d'alerte"),
        ("rules", var n) => T($"{n} règles d'alerte"),
        ("scenarios", 1) => T("1 scénario"),
        ("scenarios", var n) => T($"{n} scénarios"),
        ("schedules", 1) => T("1 programmation"),
        ("schedules", var n) => T($"{n} programmations"),
        ("favorites", 1) => T("1 favori"),
        ("favorites", var n) => T($"{n} favoris"),
        (_, 1) => T("1 usage"),
        (_, var n) => T($"{n} usages"),
    })]);

    /// <summary>Pour le journal : la définition entière, lisible.</summary>
    public static string Text<T>(T value) => JsonSerializer.Serialize(value, Journal);

    private static readonly JsonSerializerOptions Journal = new(JsonSerializerOptions.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>Les mesures ou les événements, par code.</summary>
public sealed record ListSignals(SignalKind Kind, string? Search, int Page);

public sealed class ListSignalsHandler(AdminDbContext db) : IQueryHandler<ListSignals, Page<SignalRow>>
{
    public async Task<Page<SignalRow>> HandleAsync(ListSignals query, CancellationToken stop)
    {
        var found = db.Signals.AsNoTracking().Where(s => s.Kind == query.Kind);
        if (Paging.Containing(query.Search) is { } like)
            found = found.Where(s => EF.Functions.ILike(s.Code, like, Paging.Escape) || EF.Functions.ILike(s.Name, like, Paging.Escape));
        var page = await found.OrderBy(s => s.Code).ToPageAsync(await found.CountAsync(stop), query.Page, stop);
        var uses = await CatalogUses.OfAsync(db, CatalogUses.Signal, page.Items.Select(s => s.Code), stop);
        var english = await TranslatedNames.ReadAsync(db, stop);
        return new Page<SignalRow>([.. page.Items.Select(s => new SignalRow(s, uses.GetValueOrDefault(s.Code) ?? [],
                english.GetValueOrDefault(CatalogNames.OfSignal(s.Code))))],
            page.Total, page.Number, page.Size);
    }
}

/// <summary>Les ordres, par code ; ceux que Kiwibi envoie lui-même compris, pour les montrer.</summary>
public sealed record ListOrders(string? Search, int Page);

public sealed class ListOrdersHandler(AdminDbContext db) : IQueryHandler<ListOrders, Page<OrderRow>>
{
    public async Task<Page<OrderRow>> HandleAsync(ListOrders query, CancellationToken stop)
    {
        var found = db.Orders.AsNoTracking();
        if (Paging.Containing(query.Search) is { } like)
            found = found.Where(o => EF.Functions.ILike(o.Code, like, Paging.Escape) || EF.Functions.ILike(o.Name, like, Paging.Escape));
        var page = await found.OrderBy(o => o.Code).ToPageAsync(await found.CountAsync(stop), query.Page, stop);
        var uses = await CatalogUses.OfAsync(db, CatalogUses.Order, page.Items.Select(o => o.Code), stop);
        var english = await TranslatedNames.ReadAsync(db, stop);
        return new Page<OrderRow>([.. page.Items.Select(o => new OrderRow(o, uses.GetValueOrDefault(o.Code) ?? [], CatalogNames.Read(o, english)))],
            page.Total, page.Number, page.Size);
    }
}

public sealed record GetCatalogCounts;

public sealed class GetCatalogCountsHandler(AdminDbContext db) : IQueryHandler<GetCatalogCounts, CatalogCounts>
{
    public async Task<CatalogCounts> HandleAsync(GetCatalogCounts query, CancellationToken stop) => new(
        await db.Signals.CountAsync(s => s.Kind == SignalKind.Measure, stop),
        await db.Signals.CountAsync(s => s.Kind == SignalKind.Event, stop),
        await db.Orders.CountAsync(stop));
}

/// <summary>Ajoute un signal, ou remplace celui de même code (« Added » : il ne doit pas exister).</summary>
/// <param name="English">Son nom en anglais ; vide : pas traduit.</param>
public sealed record SaveSignal(Signal Signal, string? English, bool Added, Visitor Visitor);

public sealed class SaveSignalHandler(AdminDbContext db, CurrentOperator current, Journal journal)
    : ICommandHandler<SaveSignal, SignalRow>
{
    public async Task<Result<SignalRow>> HandleAsync(SaveSignal command, CancellationToken stop)
    {
        var signal = command.Signal with { Name = command.Signal.Name?.Trim() ?? "", Unit = Blank(command.Signal.Unit) };
        var before = await db.Signals.SingleOrDefaultAsync(s => s.Code == signal.Code, stop);
        if (command.Added && before is not null) return new Error(ErrorKind.Conflict, T("Ce code existe déjà."));
        if (!command.Added && before is null) return Error.NotFound;
        if (CatalogEdits.Check(signal, before) is { } error) return Error.Invalid(error);

        var key = CatalogNames.OfSignal(signal.Code);
        var english = Blank(command.English);
        if (english?.Length > 60) return Error.Invalid(T("Le nom en anglais fait 60 caractères au plus."));
        var names = await TranslatedNames.ReadAsync(db, stop);
        journal.Note(current, before is null ? ActionKinds.CatalogAdded : ActionKinds.CatalogChanged, command.Visitor,
            Target(signal), before is null ? CatalogUses.Text(new { signal, english })
                : $"{CatalogUses.Text(new { signal = before, english = names.GetValueOrDefault(key) })} → {CatalogUses.Text(new { signal, english })}");
        if (before is null) db.Signals.Add(signal);
        else db.Entry(before).CurrentValues.SetValues(signal);
        await TranslatedNames.ReplaceAsync(db, k => k == key, english is null ? [] : new() { [key] = english }, stop);
        await CatalogChanges.SaveAsync(db, signal.Code, stop);
        return new SignalRow(signal, await CatalogUses.OfAsync(db, CatalogUses.Signal, signal.Code, stop), english);
    }

    internal static string Target(Signal signal) => $"{(signal.Kind == SignalKind.Measure ? "mesure" : "événement")} {signal.Code}";

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Ajoute un ordre, ou remplace celui de même code (« Added » : il ne doit pas exister).</summary>
/// <param name="English">Ses noms en anglais ; ceux qui manquent restent en français.</param>
public sealed record SaveOrder(Order Order, OrderNames? English, bool Added, Visitor Visitor);

public sealed class SaveOrderHandler(AdminDbContext db, CurrentOperator current, Journal journal)
    : ICommandHandler<SaveOrder, OrderRow>
{
    public async Task<Result<OrderRow>> HandleAsync(SaveOrder command, CancellationToken stop)
    {
        var order = command.Order with
        {
            Name = command.Order.Name?.Trim() ?? "", Parameters = command.Order.Parameters ?? [],
            Warning = Blank(command.Order.Warning), Group = Blank(command.Order.Group),
        };
        var before = await db.Orders.SingleOrDefaultAsync(o => o.Code == order.Code, stop);
        if (command.Added && before is not null) return new Error(ErrorKind.Conflict, T("Ce code existe déjà."));
        if (!command.Added && before is null) return Error.NotFound;
        var uses = await CatalogUses.OfAsync(db, CatalogUses.Order, order.Code, stop);
        if (CatalogEdits.Check(order, before, uses.Length > 0) is { } error) return Error.Invalid(error);

        var names = await TranslatedNames.ReadAsync(db, stop);
        var english = CatalogNames.Keys(order, command.English ?? new(null, null, null, null));
        var kept = CatalogNames.Read(order, english);
        journal.Note(current, before is null ? ActionKinds.CatalogAdded : ActionKinds.CatalogChanged, command.Visitor,
            $"ordre {order.Code}", before is null ? CatalogUses.Text(new { order, english = kept })
                : $"{CatalogUses.Text(new { order = before, english = CatalogNames.Read(before, names) })} → {CatalogUses.Text(new { order, english = kept })}");
        if (before is null) db.Orders.Add(order);
        else db.Entry(before).CurrentValues.SetValues(order);
        // Le nom d'un groupe est commun à plusieurs ordres : il se remplace, il ne s'efface pas avec l'un d'eux.
        await TranslatedNames.ReplaceAsync(db, k => CatalogNames.BelongsTo(k, order.Code), english, stop);
        await CatalogChanges.SaveAsync(db, order.Code, stop);
        return new OrderRow(order, uses, kept);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Retire un signal ou un ordre qui ne sert nulle part.</summary>
public sealed record RemoveCatalogEntry(string Kind, string Code, Visitor Visitor);

public sealed class RemoveCatalogEntryHandler(AdminDbContext db, CurrentOperator current, Journal journal)
    : ICommandHandler<RemoveCatalogEntry, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveCatalogEntry command, CancellationToken stop)
    {
        object? entry = command.Kind == CatalogUses.Signal
            ? await db.Signals.SingleOrDefaultAsync(s => s.Code == command.Code, stop)
            : await db.Orders.SingleOrDefaultAsync(o => o.Code == command.Code, stop);
        if (entry is null) return Error.NotFound;
        if (entry is Order { Internal: true }) return Error.Invalid(T("Cet ordre est envoyé par Kiwibi lui-même : il ne se supprime pas."));
        if (await CatalogUses.OfAsync(db, command.Kind, command.Code, stop) is { Length: > 0 } uses)
            return new Error(ErrorKind.Conflict, T($"Il sert encore : {CatalogUses.Describe(uses)}."));

        db.Remove(entry);
        await TranslatedNames.ReplaceAsync(db, entry is Signal ? k => k == CatalogNames.OfSignal(command.Code) : k => CatalogNames.BelongsTo(k, command.Code), [], stop);
        journal.Note(current, ActionKinds.CatalogRemoved, command.Visitor,
            entry is Signal signal ? SaveSignalHandler.Target(signal) : $"ordre {command.Code}", CatalogUses.Text(entry));
        await CatalogChanges.SaveAsync(db, command.Code, stop);
        return new Done();
    }
}

/// <summary>Enregistre un changement du catalogue, puis prévient Kiwibi, qui le relit aussitôt.</summary>
internal static class CatalogChanges
{
    public static async Task SaveAsync(AdminDbContext db, string code, CancellationToken stop)
    {
        await db.SaveChangesAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Catalog, [code], stop);
    }
}

/// <summary>Les noms du catalogue en anglais : la seule autre langue de Kiwibi pour l'instant.</summary>
internal static class TranslatedNames
{
    public static async Task<Dictionary<string, string>> ReadAsync(AdminDbContext db, CancellationToken stop) =>
        await db.CatalogNames.AsNoTracking().Where(n => n.Language == Language.English).ToDictionaryAsync(n => n.Key, n => n.Text, stop);

    /// <summary>Retire les noms désignés par <paramref name="replaced"/>, puis garde <paramref name="kept"/> (enregistré avec le reste).</summary>
    public static async Task ReplaceAsync(AdminDbContext db, Func<string, bool> replaced, Dictionary<string, string> kept, CancellationToken stop)
    {
        var all = await db.CatalogNames.Where(n => n.Language == Language.English).ToListAsync(stop);
        foreach (var name in all.Where(n => replaced(n.Key) && !kept.ContainsKey(n.Key))) db.CatalogNames.Remove(name);
        foreach (var (key, text) in kept)
        {
            if (all.FirstOrDefault(n => n.Key == key) is { } found) found.Text = text;
            else db.CatalogNames.Add(new CatalogName { Key = key, Language = Language.English, Text = text });
        }
    }
}
