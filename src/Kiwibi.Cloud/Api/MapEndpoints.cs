using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Maps;

namespace Kiwibi.Cloud.Api;

/// <summary>Le fond de carte, les appareils à y placer et la recherche d'adresse.</summary>
public static class MapEndpoints
{
    public static void MapMaps(this IEndpointRouteBuilder api)
    {
        api.MapGet("/map", (IConfiguration configuration) => new
        {
            tileUrl = configuration["Kiwibi:Map:TileUrl"],
            attribution = configuration["Kiwibi:Map:Attribution"],
            canSearch = !string.IsNullOrWhiteSpace(configuration["Kiwibi:Geocoding:Url"]),
        }).ForAssistance(AssistanceUse.Read);
        api.MapGet("/map/devices", (IQueryHandler<ListMapDevices, List<DeviceView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListMapDevices(), stop)).ForAssistance(AssistanceUse.Read);
        // « ids » : seulement ceux qui viennent de changer, séparés par des virgules.
        api.MapGet("/map/things", (string? ids, IQueryHandler<ListMapThings, List<MapDevice>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListMapThings(ids?.Split(',', StringSplitOptions.RemoveEmptyEntries)), stop)).ForAssistance(AssistanceUse.Read);
        // En POST : une adresse est une donnée personnelle, elle n'a pas à rester dans les journaux d'un serveur web.
        api.MapPost("/map/search", async (
            SearchAddresses query, IQueryHandler<SearchAddresses, Result<List<AddressView>>> handler, CancellationToken stop) =>
            (await handler.HandleAsync(query, stop)).ToHttp()).ForAssistance(AssistanceUse.Read);
    }
}
