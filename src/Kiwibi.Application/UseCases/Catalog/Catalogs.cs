using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Catalogs;

/// <summary>
/// Le catalogue courant, gardé en mémoire dans chaque langue : chaque message reçu en a besoin. Il n'est relu que sur
/// un signal de l'administration, qui le modifie (<see cref="CatalogListener"/>), et après une coupure de l'écoute.
/// </summary>
public sealed class CatalogCache(IServiceScopeFactory scopes)
{
    private readonly SemaphoreSlim _reading = new(1);
    private IReadOnlyDictionary<string, Catalog>? _kept;

    /// <summary>En français : la langue de base, celle des règles et des messages des cartes.</summary>
    public Task<Catalog> GetAsync(CancellationToken stop) => GetAsync(Language.French, stop);

    /// <summary>Avec les noms dans cette langue ; ceux qui n'y sont pas traduits restent en français.</summary>
    public async Task<Catalog> GetAsync(string? language, CancellationToken stop)
    {
        var all = _kept;
        if (all is null)
        {
            await _reading.WaitAsync(stop);
            try { all = _kept ??= await ReadAsync(stop); }
            finally { _reading.Release(); }
        }
        return all[Language.Known(language) ?? Language.French];
    }

    /// <summary>Après un changement : relu tout de suite, dans l'ordre des demandes.</summary>
    public async Task ReloadAsync(CancellationToken stop)
    {
        await _reading.WaitAsync(stop);
        try { _kept = await ReadAsync(stop); }
        finally { _reading.Release(); }
    }

    private async Task<IReadOnlyDictionary<string, Catalog>> ReadAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var french = await ReadAsync(db, stop);
        var names = (await db.CatalogNames.AsNoTracking().ToListAsync(stop)).ToLookup(n => n.Language);
        return Language.All.ToDictionary(l => l, l => l == Language.French ? french
            : CatalogNames.Translate(french, names[l].ToDictionary(n => n.Key, n => n.Text), l));
    }

    /// <summary>Directement dans la base, en français.</summary>
    public static async Task<Catalog> ReadAsync(KiwibiDbContext db, CancellationToken stop) => new(
        await db.Signals.AsNoTracking().OrderBy(s => s.Name).ToListAsync(stop),
        await db.Orders.AsNoTracking().OrderBy(o => o.Name).ToListAsync(stop));
}

/// <summary>Relit le catalogue quand l'administration le change.</summary>
public sealed class CatalogListener(DatabaseConnection connection, CatalogCache cache, ILogger<CatalogListener> logger)
    : DatabaseListener(connection, DatabaseSignals.Catalog, logger)
{
    protected override Task OnSignalAsync(string payload, CancellationToken stop) => cache.ReloadAsync(stop);

    protected override Task CatchUpAsync(CancellationToken stop) => cache.ReloadAsync(stop);
}

/// <summary>Ce dont la page a besoin pour nommer les grandeurs, leurs unités et les ordres.</summary>
public sealed record GetCatalog;

/// <param name="At">Change avec le contrat : la page compare avec celui de l'appareil pour savoir s'il faut relire.</param>
/// <param name="About">Ses descriptions, et ce qu'elle conseille de garder pour soi : voir <see cref="DeviceContract"/>.</param>
/// <param name="AboutPrint">À comparer avec l'accord donné : voir <see cref="Devices.DeviceView"/>.</param>
/// <param name="Describable">Ce qu'un administrateur peut décrire : voir <see cref="AiView.Describable"/>.</param>
/// <param name="AboutOrigin">Ses descriptions dans la langue de la carte : celles que garde un texte écrit dans Kiwibi.</param>
public sealed record ContractView(
    DateTimeOffset? At, string Model, string Name, string? Maker, Signal[] Signals, Order[] Orders,
    Dictionary<string, string> About, string? AboutPrint, string[] Confidential, ElementKind[] Kinds, string[] Describable,
    string? Category, Dictionary<string, string> AboutOrigin);

/// <param name="Contracts">Par appareil : ce que les cartes qui se décrivent elles-mêmes ajoutent au catalogue.</param>
public sealed record CatalogView(
    IReadOnlyList<Signal> Signals, IReadOnlyList<Order> Orders, IReadOnlyList<Category> Categories, Dictionary<string, ContractView> Contracts);

public sealed class GetCatalogHandler(CatalogCache cache, KiwibiDbContext db) : IQueryHandler<GetCatalog, CatalogView>
{
    public async Task<CatalogView> HandleAsync(GetCatalog query, CancellationToken stop)
    {
        var catalog = await cache.GetAsync(Language.Current, stop);
        // La base ne montre ici que les appareils que cette personne peut voir.
        var described = await db.Devices.AsNoTracking().Where(d => d.Contract != null)
            .Select(d => new { d.Id, d.Contract, d.ContractAt }).ToListAsync(stop);
        return new(catalog.Signals, catalog.Orders, Kiwibi.Core.Catalog.Categories.All, described.ToDictionary(d => d.Id, d =>
        {
            // Ce que la page doit vraiment appliquer : un ordre interne ou un signal commun ne se redéfinit pas.
            var own = catalog.For(d.Contract);
            var shown = d.Contract!.In(catalog.Language);
            return new ContractView(d.ContractAt, shown.Model, shown.Name, shown.Maker,
                [.. own.Signals.Except(catalog.Signals)], [.. own.Orders.Except(catalog.Orders)],
                d.Contract.AboutIn(catalog.Language), d.Contract.AboutPrint, d.Contract.Confidential ?? [], shown.Kinds ?? [],
                AiView.Describable(d.Contract), d.Contract.Category, d.Contract.About ?? []);
        }));
    }
}
