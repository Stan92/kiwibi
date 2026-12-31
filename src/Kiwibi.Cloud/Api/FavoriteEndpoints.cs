using Kiwibi.Application;
using Kiwibi.Application.Favorites;

namespace Kiwibi.Cloud.Api;

public sealed record FavoriteRequest(string DeviceId, string? Type, string? Element);

public static class FavoriteEndpoints
{
    public static void MapFavorites(this IEndpointRouteBuilder api)
    {
        api.MapGet("/favorites", (IQueryHandler<ListFavorites, List<FavoriteView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListFavorites(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/favorites", async (FavoriteRequest r, ICommandHandler<AddFavorite, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AddFavorite(r.DeviceId, r.Type, r.Element), stop)).ToHttp());
        api.MapPut("/favorites/order", async (ArrangeFavorites r, ICommandHandler<ArrangeFavorites, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapDelete("/favorites/{id:guid}", async (Guid id, ICommandHandler<RemoveFavorite, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveFavorite(id), stop)).ToHttp());
    }
}
