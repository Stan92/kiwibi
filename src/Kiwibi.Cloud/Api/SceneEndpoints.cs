using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Scenes;

namespace Kiwibi.Cloud.Api;

public sealed record SceneRequest(Guid PlaceId, string? Name, string? Icon, ScenarioStep[]? Steps);

/// <summary>Les ambiances : plusieurs réglages d'un lieu, d'un seul geste.</summary>
public static class SceneEndpoints
{
    public static void MapScenes(this IEndpointRouteBuilder api)
    {
        api.MapGet("/scenes", (IQueryHandler<ListScenes, List<SceneView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListScenes(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/scenes/things", async (IQueryHandler<ListSceneThings, List<SceneThing>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListSceneThings(), stop) is { } things ? Results.Ok(things) : ((Result<Done>)Error.Forbidden).ToHttp())
            .ForAssistance(AssistanceUse.Read);
        api.MapPost("/scenes", async (SceneRequest r, ICommandHandler<SaveScene, SceneView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveScene(null, r.PlaceId, r.Name, r.Icon, r.Steps), stop)).ToHttp())
            .ForAssistance(AssistanceUse.Change, "Ambiance ajoutée");
        api.MapPut("/scenes/{id:guid}", async (Guid id, SceneRequest r, ICommandHandler<SaveScene, SceneView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveScene(id, r.PlaceId, r.Name, r.Icon, r.Steps), stop)).ToHttp())
            .ForAssistance(AssistanceUse.Change, "Ambiance modifiée");
        api.MapDelete("/scenes/{id:guid}", async (Guid id, ICommandHandler<DeleteScene, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteScene(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Ambiance mise à la corbeille");
        api.MapPost("/scenes/{id:guid}/run", async (Guid id, ICommandHandler<RunScene, SceneRunView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RunScene(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Ambiance lancée");
        api.MapPost("/scenes/{id:guid}/undo", async (Guid id, ICommandHandler<UndoScene, SceneRunView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UndoScene(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Ambiance défaite");
    }
}
