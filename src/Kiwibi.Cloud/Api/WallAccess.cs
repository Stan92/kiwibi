using Kiwibi.Application;
using Kiwibi.Application.Live;
using Kiwibi.Application.Walls;

namespace Kiwibi.Cloud.Api;

/// <param name="More">« Encore 2 minutes » a été touché.</param>
public sealed record WallLiveRequest(bool More = false);

/// <param name="Scene">Celle que la tablette montre à ce rang.</param>
/// <param name="Undo">« Remettre comme avant ».</param>
public sealed record WallSceneRequest(Guid Scene, bool Undo = false);
public sealed record WallModeRequest(Guid PlaceId, Kiwibi.Core.Modes.HouseMode Mode);

/// <summary>Marque une adresse permise à un écran mural. Sans cette marque, l'écran est refusé.</summary>
public sealed record WallAllowed;

public static class WallAccess
{
    /// <summary>Le type du refus : l'application y reconnaît une tablette d'écran mural, et l'envoie sur « /wall ».</summary>
    public const string Refused = "urn:kiwibi:wall";

    public static RouteHandlerBuilder ForWall(this RouteHandlerBuilder endpoint) => endpoint.WithMetadata(new WallAllowed());

    public static bool Allows(HttpContext http) => http.GetEndpoint()?.Metadata.GetMetadata<WallAllowed>() is not null;
}

/// <summary>Ce que lit l'écran, et la gestion des écrans (administrateurs, ni assistance ni écran).</summary>
public static class WallEndpoints
{
    public static void MapWalls(this IEndpointRouteBuilder api)
    {
        api.MapGet("/wall", async (IQueryHandler<GetWall, WallView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetWall(), stop) is { } found ? Results.Ok(found) : Results.NotFound()).ForWall();
        api.MapGet("/wall/weather", async (IQueryHandler<GetWallWeather, Kiwibi.Application.Weather.Forecast?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetWallWeather(), stop) is { } found ? Results.Ok(found) : Results.NoContent()).ForWall();
        api.MapPost("/wall/buttons/{index:int}", async (
            int index, CommandRequest r, ICommandHandler<PressWallButton, Kiwibi.Application.Devices.DeviceCommandView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PressWallButton(index, r.Type, r.Data), stop)).ToHttp()).ForWall();
        api.MapPost("/wall/widgets/{index:int}/scene", async (
            int index, WallSceneRequest r, ICommandHandler<PressWallScene, WallSceneResult> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PressWallScene(index, r.Scene, r.Undo), stop)).ToHttp()).ForWall();
        api.MapPost("/wall/widgets/{index:int}/mode", async (
            int index, WallModeRequest r, ICommandHandler<PressWallMode, WallSceneResult> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PressWallMode(index, r.PlaceId, r.Mode), stop)).ToHttp()).ForWall();
        api.MapGet("/wall/widgets/{index:int}/chart", async (
            int index, IQueryHandler<GetWallChart, List<Kiwibi.Application.Devices.MeasurePoint>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetWallChart(index), stop) is { } points ? Results.Ok(points) : Results.NotFound()).ForWall();
        api.MapGet("/wall/widgets/{index:int}/photo", async (int index, IQueryHandler<GetWallPhoto, byte[]?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetWallPhoto(index), stop) is { } image ? Results.File(image, "image/jpeg") : Results.NotFound()).ForWall();

        // Le direct : le rang d'un widget, jamais une caméra. Ces adresses, et non celles du direct d'une personne.
        api.MapPost("/wall/widgets/{index:int}/live", async (
            int index, LiveOfferRequest r, ICommandHandler<WatchWallLive, WallLiveView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new WatchWallLive(index, r.Offer), stop)).ToHttp()).ForWall();
        api.MapPost("/wall/live/{viewer:guid}", async (
            Guid viewer, WallLiveRequest r, ICommandHandler<KeepWallLive, WallLiveView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new KeepWallLive(viewer, r.More), stop)).ToHttp()).ForWall();
        api.MapDelete("/wall/live/{viewer:guid}", async (Guid viewer, ICommandHandler<StopLive, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StopLive(viewer), stop)).ToHttp()).ForWall();

        api.MapGet("/walls", async (IQueryHandler<ListWalls, List<WallScreenView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListWalls(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapGet("/walls/buttons", async (IQueryHandler<ListWallButtonChoices, List<WallButtonChoice>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListWallButtonChoices(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/walls", async (WallSettings r, ICommandHandler<CreateWall, WallScreenView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateWall(r), stop)).ToHttp());
        api.MapPut("/walls/{id:guid}", async (Guid id, WallSettings r, ICommandHandler<ChangeWall, WallScreenView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangeWall(id, r), stop)).ToHttp());
        api.MapDelete("/walls/{id:guid}", async (Guid id, ICommandHandler<DeleteWall, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteWall(id), stop)).ToHttp());
        api.MapPost("/walls/{id:guid}/link", async (Guid id, ICommandHandler<NewWallLink, WallLinkView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new NewWallLink(id), stop)).ToHttp());
        api.MapPost("/walls/{id:guid}/unlink", async (Guid id, ICommandHandler<UnlinkWall, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UnlinkWall(id), stop)).ToHttp());
    }
}
