using Kiwibi.Application;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Passes;
using Kiwibi.Application.Walls;

namespace Kiwibi.Cloud.Api;

public sealed record PassSceneRequest(Guid Scene);

/// <summary>Marque une adresse permise à un accès de passage. Sans cette marque, l'invité est refusé.</summary>
public sealed record PassAllowed;

public static class PassAccess
{
    /// <summary>Le type du refus : l'application y reconnaît le téléphone d'un invité, et l'envoie sur « /pass ».</summary>
    public const string Refused = "urn:kiwibi:pass";

    public static RouteHandlerBuilder ForPass(this RouteHandlerBuilder endpoint) => endpoint.WithMetadata(new PassAllowed());

    public static bool Allows(HttpContext http) => http.GetEndpoint()?.Metadata.GetMetadata<PassAllowed>() is not null;
}

/// <summary>Ce que lit l'invité, et la gestion des accès (administrateurs, sans assistance).</summary>
public static class PassEndpoints
{
    public static void MapPasses(this IEndpointRouteBuilder api)
    {
        api.MapGet("/pass", async (IQueryHandler<GetGuestPage, GuestView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetGuestPage(), stop) is { } found ? Results.Ok(found) : Results.NotFound()).ForPass();
        api.MapGet("/pass/catalog", async (IQueryHandler<GetGuestCatalog, CatalogView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetGuestCatalog(), stop) is { } found ? Results.Ok(found) : Results.NotFound()).ForPass();
        api.MapPost("/pass/buttons/{index:int}", async (
            int index, CommandRequest r, ICommandHandler<PressPassButton, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PressPassButton(index, r.Type, r.Data), stop)).ToHttp()).ForPass();
        api.MapPost("/pass/widgets/{index:int}/scene", async (
            int index, PassSceneRequest r, ICommandHandler<PressPassScene, WallSceneResult> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PressPassScene(index, r.Scene), stop)).ToHttp()).ForPass();

        api.MapGet("/passes", async (IQueryHandler<ListPasses, List<PassView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListPasses(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/passes", async (PassSettings r, ICommandHandler<GivePass, PassLinkView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new GivePass(r), stop)).ToHttp());
        api.MapPost("/passes/{id:guid}/link", async (Guid id, ICommandHandler<NewPassLink, PassLinkView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new NewPassLink(id), stop)).ToHttp());
        api.MapDelete("/passes/{id:guid}", async (Guid id, ICommandHandler<WithdrawPass, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new WithdrawPass(id), stop)).ToHttp());
    }
}
