using Kiwibi.Application;
using Kiwibi.Application.Trash;

namespace Kiwibi.Cloud.Api;

/// <summary>
/// La corbeille : ce qui a été supprimé, gardé un temps avant d'être effacé pour de bon. En assistance, on la lit et on
/// restaure ; effacer pour de bon reste au client.
/// </summary>
public static class TrashEndpoints
{
    public static void MapTrash(this IEndpointRouteBuilder api)
    {
        api.MapGet("/trash", async (IQueryHandler<ListTrash, Page<TrashItemView>?> handler, CancellationToken stop, int page = 1) =>
            await handler.HandleAsync(new ListTrash(page), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp())
            .ForAssistance(AssistanceUse.Read);
        api.MapGet("/trash/count", async (IQueryHandler<CountTrash, int?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new CountTrash(), stop) is { } count ? Results.Ok(count) : ((Result<Done>)Error.Forbidden).ToHttp())
            .ForAssistance(AssistanceUse.Read);
        api.MapPost("/trash/{kind}/{id}/restore", async (
            string kind, string id, ICommandHandler<RestoreFromTrash, Done> handler, CancellationToken stop) =>
            Kind(kind) is { } k ? (await handler.HandleAsync(new RestoreFromTrash(k, id), stop)).ToHttp() : Results.NotFound())
            .ForAssistance(AssistanceUse.Change, "Restauré depuis la corbeille");
        api.MapPost("/trash/{kind}/{id}/erase", async (
            string kind, string id, ConfirmRequest r, ICommandHandler<EraseFromTrash, Done> handler, CancellationToken stop) =>
            Kind(kind) is { } k ? (await handler.HandleAsync(new EraseFromTrash(k, id, r.Password), stop)).ToHttp() : Results.NotFound());
        api.MapPost("/trash/empty", async (ConfirmRequest r, ICommandHandler<EmptyTrash, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new EmptyTrash(r.Password), stop)).ToHttp());
    }

    private static TrashKind? Kind(string kind) => Enum.TryParse<TrashKind>(kind, ignoreCase: true, out var k) ? k : null;
}
