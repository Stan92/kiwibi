using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Maps;

/// <summary>Tous les appareils visibles, sans pages : la carte les regroupe elle-même.</summary>
public sealed record ListMapDevices;

public sealed class ListMapDevicesHandler(KiwibiDbContext db) : IQueryHandler<ListMapDevices, List<DeviceView>>
{
    public Task<List<DeviceView>> HandleAsync(ListMapDevices query, CancellationToken stop) =>
        db.Devices.OrderBy(d => d.Name).ThenBy(d => d.Id).Select(DeviceView.Of).ToListAsync(stop);
}

/// <summary>Un objet derrière une carte : il n'a pas d'autre position qu'elle.</summary>
public sealed record MapObject(string Id, string Name, DeviceKind Kind, Guid? RoomId);

/// <summary>Ce que la carte et sa liste montrent d'un appareil, et rien de plus : un compte peut en avoir des milliers.</summary>
/// <param name="LastSeenAt">Seulement s'il est hors ligne.</param>
/// <param name="Value">Sa mesure la plus parlante.</param>
public sealed record MapDevice(
    string Id, string Name, DeviceKind Kind, Guid PlaceId, Guid? RoomId, Position? Position, bool Online, DateTimeOffset? LastSeenAt,
    LatestView? Value, IReadOnlyList<MapObject> Objects);

/// <param name="Ids">Ceux-là seulement, pour suivre un changement sans tout relire. Null : tous.</param>
public sealed record ListMapThings(string[]? Ids = null)
{
    public const int MaxIds = 200;
}

public sealed class ListMapThingsHandler(KiwibiDbContext db, CatalogCache catalogs) : IQueryHandler<ListMapThings, List<MapDevice>>
{
    public async Task<List<MapDevice>> HandleAsync(ListMapThings query, CancellationToken stop)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var wanted = query.Ids is { } ids ? db.Devices.Where(d => ids.Take(ListMapThings.MaxIds).Contains(d.Id)) : db.Devices;
        var devices = await wanted.AsNoTracking().OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new
        {
            d.Id, d.Name, d.PlaceId, d.RoomId, d.Latitude, d.Longitude, d.Online, d.LastSeenAt, d.Contract, d.Category, d.Capabilities, d.Elements, d.Bought,
        }).ToListAsync(stop);
        // À part : avec des milliers d'appareils, les joindre dans la base peut lui prendre des secondes.
        IQueryable<LatestValue> values = db.LatestValues;
        IQueryable<ElementRoom> rooms = db.ElementRooms;
        if (query.Ids is not null)
        {
            string[] found = [.. devices.Select(d => d.Id)];
            (values, rooms) = (values.Where(l => found.Contains(l.DeviceId)), rooms.Where(r => found.Contains(r.DeviceId)));
        }
        var latest = (await values.AsNoTracking().ToListAsync(stop)).ToLookup(l => l.DeviceId, l => new LatestView(l.Metric, l.Value, l.At));
        var put = (await rooms.AsNoTracking().ToListAsync(stop)).ToDictionary(r => (r.DeviceId, r.Element), r => r.RoomId);
        return [.. devices.Select(d =>
        {
            // Comme au rangement : un capteur du commerce qui ne porte qu'une chose est cette chose.
            var kinds = d.Elements.Count == 0 || (d.Bought && d.Elements.Count == 1) ? null : d.Contract?.In(catalog.Language).Kinds ?? [];
            return new MapDevice(d.Id, d.Name, Categories.Of(d.Contract, d.Category, latest[d.Id].Select(l => l.Metric), d.Capabilities), d.PlaceId, d.RoomId,
                d.Latitude is { } latitude && d.Longitude is { } longitude ? new Position(latitude, longitude) : null,
                d.Online, d.Online ? null : d.LastSeenAt, Telling(latest[d.Id]),
                kinds is null ? [] : [.. d.Elements.Select(e =>
                {
                    var kind = kinds.FirstOrDefault(k => k.Kind == e.Kind);
                    return new MapObject(e.Id, Elements.Label(e, kind?.Name ?? "").Trim(), ListThingsHandler.KindOf(kind), put.TryGetValue((d.Id, e.Id), out var room) ? room : null);
                })]);
        })];
    }

    /// <summary>La température d'abord ; jamais la pile, qui ne dit rien de ce que fait l'appareil.</summary>
    private static LatestView? Telling(IEnumerable<LatestView> latest) =>
        latest.Where(l => !l.Metric.StartsWith("battery", StringComparison.Ordinal))
            .OrderBy(l => l.Metric.Split('.', 2)[0] != "temperature").ThenBy(l => l.Metric, StringComparer.Ordinal).FirstOrDefault();
}

public sealed record AddressView(string Name, Position Position);

/// <summary>Trouve où est une adresse.</summary>
public interface IGeocoder
{
    Task<List<AddressView>> SearchAsync(string text, CancellationToken stop);
}

/// <summary>Cherche une adresse, pour placer un lieu ou un appareil.</summary>
public sealed record SearchAddresses(string? Text);

/// <summary>« geocoder » manque si l'installation n'a pas de service de recherche.</summary>
public sealed class SearchAddressesHandler(CurrentAccount current, IGeocoder? geocoder = null)
    : IQueryHandler<SearchAddresses, Result<List<AddressView>>>
{
    private const int MaxLength = 200;

    public async Task<Result<List<AddressView>>> HandleAsync(SearchAddresses query, CancellationToken stop)
    {
        // Une requête ne déclare pas de rôle : celle-ci fait travailler un autre serveur, et ne sert qu'à modifier.
        if (current.Role > MemberRole.Administrator) return Error.Forbidden;
        if (geocoder is null) return Error.NotFound;
        return query.Text?.Trim() is { Length: >= 3 and <= MaxLength } text
            ? await geocoder.SearchAsync(text, stop)
            : Error.Invalid(T($"Écrivez une adresse de 3 à {MaxLength} caractères."));
    }
}
