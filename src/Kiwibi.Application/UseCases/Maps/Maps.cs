using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Maps;

/// <summary>Tous les appareils visibles, sans pages : la carte les regroupe elle-même.</summary>
public sealed record ListMapDevices;

public sealed class ListMapDevicesHandler(KiwibiDbContext db) : IQueryHandler<ListMapDevices, List<DeviceView>>
{
    public Task<List<DeviceView>> HandleAsync(ListMapDevices query, CancellationToken stop) =>
        db.Devices.OrderBy(d => d.Name).ThenBy(d => d.Id).Select(DeviceView.Of).ToListAsync(stop);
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
