using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Home;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Home;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Favorites;

/// <summary>Un favori, avec ce qu'il faut pour le commander depuis le tableau de bord.</summary>
/// <param name="Element">L'ampoule gardée, telle que la carte l'annonce ; null pour un ordre, ou si elle a disparu.</param>
/// <param name="Kind">Ce qu'est l'appareil, pour son icône.</param>
public sealed record FavoriteView(
    Guid Id, string DeviceId, string DeviceName, Guid PlaceId, bool Online, DateTimeOffset? ContractAt, Dictionary<string, string> State,
    string Type, string? ElementId, Element? Element, DeviceKind Kind);

/// <summary>Les favoris de la personne connectée, le dernier ajouté à la fin.</summary>
public sealed record ListFavorites;

public sealed class ListFavoritesHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListFavorites, List<FavoriteView>>
{
    public async Task<List<FavoriteView>> HandleAsync(ListFavorites query, CancellationToken stop)
    {
        var rows = await db.Favorites.AsNoTracking().Include(f => f.Device!.Latest).Where(f => f.UserId == current.UserId)
            .OrderBy(f => f.Position).ThenBy(f => f.CreatedAt).ToListAsync(stop);
        return [.. rows.Select(f => new FavoriteView(
            f.Id, f.DeviceId, f.Device!.Name, f.Device.PlaceId, f.Device.Online, f.Device.ContractAt, f.Device.State, f.Type, f.Element,
            f.Element is null ? null : f.Device.Elements.FirstOrDefault(e => e.Id == f.Element),
            Categories.Of(f.Device.Contract, f.Device.Category, f.Device.Latest.Select(l => l.Metric), f.Device.Capabilities)))];
    }
}

/// <param name="OnHome">Il se voit déjà sur l'accueil de la personne ; sinon, elle choisit ses favoris un par un.</param>
public sealed record FavoriteAdded(Guid Id, bool OnHome);

/// <summary>Garde un ordre d'un appareil, ou une ampoule entière, sur le tableau de bord de la personne.</summary>
[AllowedFor(MemberRole.User)]
public sealed record AddFavorite(string DeviceId, string? Type, string? Element);

public sealed class AddFavoriteHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock)
    : ICommandHandler<AddFavorite, FavoriteAdded>
{
    public const int Max = 24;

    public async Task<Result<FavoriteAdded>> HandleAsync(AddFavorite command, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device) return Error.NotFound;
        if (command.Element is { } element)
        {
            // Une ampoule : elle doit être annoncée par la carte, et de cette sorte.
            if (!device.Elements.Any(e => e.Id == element && e.Kind == command.Type)) return Error.Invalid(T("Cet élément n'existe plus : la carte ne l'annonce pas."));
        }
        else if ((await catalogs.GetAsync(Language.Current, stop)).For(device.Contract).FindOrder(command.Type) is not { } order
            || !DeviceOrders.CanPrepare(order) || !device.Capabilities.Contains(order.Code))
            return Error.Invalid(T("Cette commande ne se garde pas en favori."));

        var mine = db.Favorites.Where(f => f.UserId == current.UserId);
        var home = await db.HomeAsync(current, stop);
        FavoriteAdded Added(Guid id) =>
            new(id, home is null || home.Follows.Contains(HomeGroup.Favorites) || home.Widgets.Exists(w => w.Kind == HomeKind.Favorite && w.Id == id));
        if (await mine.FirstOrDefaultAsync(f => f.DeviceId == device.Id && f.Type == command.Type && f.Element == command.Element, stop) is { } known)
            return Added(known.Id);
        if (await mine.CountAsync(stop) >= Max) return new Error(ErrorKind.Conflict, T($"{Max} favoris au plus : retirez-en un."));
        var last = await mine.MaxAsync(f => (int?)f.Position, stop) ?? -1;
        var favorite = new Favorite
        {
            UserId = current.UserId, DeviceId = device.Id, Type = command.Type!, Element = command.Element, Position = last + 1, CreatedAt = clock.GetUtcNow(),
        };
        db.Favorites.Add(favorite);
        await db.SaveChangesAsync(stop);
        return Added(favorite.Id);
    }
}

[AllowedFor(MemberRole.User)]
public sealed record RemoveFavorite(Guid Id);

public sealed class RemoveFavoriteHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<RemoveFavorite, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveFavorite command, CancellationToken stop) =>
        await db.Favorites.Where(f => f.Id == command.Id && f.UserId == current.UserId).ExecuteDeleteAsync(stop) == 0 ? Error.NotFound : new Done();
}
