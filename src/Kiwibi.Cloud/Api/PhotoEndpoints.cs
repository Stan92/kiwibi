using Kiwibi.Application;
using Kiwibi.Application.Photos;

namespace Kiwibi.Cloud.Api;

public sealed record PhotoSelection(Guid[]? Ids);
public sealed record PhotoOpinion(bool Refuted);

public static class PhotoEndpoints
{
    public static void MapPhotos(this IEndpointRouteBuilder api)
    {
        api.MapGet("/devices/{id}/photos", (
            string id, IQueryHandler<ListPhotos, Page<PhotoView>> handler, CancellationToken stop, int page = 1) =>
            handler.HandleAsync(new ListPhotos(id, page), stop)).ForAssistance(AssistanceUse.Photos);
        api.MapGet("/photos/{id:guid}", async (
            Guid id, IQueryHandler<GetPhoto, byte[]?> handler, HttpResponse response, CancellationToken stop) =>
            ToImage(await handler.HandleAsync(new GetPhoto(id), stop), response)).ForAssistance(AssistanceUse.Photos);
        api.MapPut("/photos/{id:guid}/opinion", async (
            Guid id, PhotoOpinion opinion, ICommandHandler<RefutePhoto, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RefutePhoto(id, opinion.Refuted), stop)).ToHttp());
        // Deux adresses : une liste oubliée dans la demande ne doit pas tout effacer.
        api.MapPost("/devices/{id}/photos/delete", async (
            string id, PhotoSelection selection, ICommandHandler<DeletePhotos, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeletePhotos(id, selection.Ids ?? []), stop)).ToHttp());
        api.MapDelete("/devices/{id}/photos", async (
            string id, ICommandHandler<DeletePhotos, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeletePhotos(id, null), stop)).ToHttp());
    }

    /// <summary>Une image privée : le navigateur n'en garde pas de copie.</summary>
    internal static IResult ToImage(byte[]? jpeg, HttpResponse response)
    {
        if (jpeg is null) return Results.NotFound();
        response.Headers.CacheControl = "no-store";
        response.Headers.XContentTypeOptions = "nosniff";
        return Results.Bytes(jpeg, "image/jpeg");
    }
}
