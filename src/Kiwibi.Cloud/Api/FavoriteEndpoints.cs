using Kiwibi.Application;
using Kiwibi.Application.Favorites;
using Kiwibi.Application.Home;
using Kiwibi.Application.Weather;

namespace Kiwibi.Cloud.Api;

public sealed record FavoriteRequest(string DeviceId, string? Type, string? Element);

public static class FavoriteEndpoints
{
    public static void MapFavorites(this IEndpointRouteBuilder api)
    {
        api.MapGet("/favorites", (IQueryHandler<ListFavorites, List<FavoriteView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListFavorites(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/favorites", async (FavoriteRequest r, ICommandHandler<AddFavorite, FavoriteAdded> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AddFavorite(r.DeviceId, r.Type, r.Element), stop)).ToHttp());
        api.MapDelete("/favorites/{id:guid}", async (Guid id, ICommandHandler<RemoveFavorite, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveFavorite(id), stop)).ToHttp());

        // L'accueil que chacun se compose : rien ici pour un collaborateur en assistance, qui voit celui d'origine.
        api.MapPut("/me/home", async (SaveHome r, ICommandHandler<SaveHome, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapDelete("/me/home", async (ICommandHandler<ResetHome, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ResetHome(), stop)).ToHttp());
        api.MapPost("/me/home/favorites/{id:guid}", async (Guid id, ICommandHandler<ShowFavorite, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ShowFavorite(id), stop)).ToHttp());
        api.MapGet("/places/{id:guid}/weather", async (Guid id, IQueryHandler<GetPlaceWeather, Forecast?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetPlaceWeather(id), stop) is { } found ? Results.Ok(found) : Results.NoContent());
    }
}
