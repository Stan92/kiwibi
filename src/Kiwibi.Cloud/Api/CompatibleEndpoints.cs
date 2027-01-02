using Kiwibi.Application;
using Kiwibi.Application.Compatibility;

namespace Kiwibi.Cloud.Api;

/// <summary>« Est-ce que ça marche avec Kiwibi ? » : le même catalogue pour toute personne connectée.</summary>
public static class CompatibleEndpoints
{
    public static void MapCompatible(this IEndpointRouteBuilder api)
    {
        api.MapGet("/compatible", (string? q, IQueryHandler<SearchCompatible, CompatiblesView> handler, CancellationToken stop) =>
            handler.HandleAsync(new SearchCompatible(q), stop));
        api.MapGet("/compatible/one", async (string? id, IQueryHandler<GetCompatible, CompatibleView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetCompatible(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
    }
}
