using Kiwibi.Application;
using Kiwibi.Application.Modes;
using Kiwibi.Core.Modes;

namespace Kiwibi.Cloud.Api;

public sealed record ModeRequest(HouseMode Mode, DateTimeOffset? Until = null);

/// <summary>
/// Le mode de la maison. Il dit si elle est vide : aucune de ces adresses n'est ouverte à l'assistance (pas de
/// <c>ForAssistance</c>, à dessein).
/// </summary>
public static class ModeEndpoints
{
    public static void MapModes(this IEndpointRouteBuilder api)
    {
        api.MapGet("/modes", (IQueryHandler<ListModes, List<ModeView>> handler, CancellationToken stop) => handler.HandleAsync(new ListModes(), stop));
        api.MapPut("/modes/{place:guid}/settings", async (Guid place, ModeSettings r, ICommandHandler<SaveModeSettings, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveModeSettings(place, r), stop)).ToHttp());
        api.MapPost("/modes/{place:guid}", async (Guid place, ModeRequest r, ICommandHandler<ChangeMode, ModeChanged> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangeMode(place, r.Mode, r.Until), stop)).ToHttp());
        api.MapGet("/modes/{place:guid}/preview", async (Guid place, string mode, IQueryHandler<PreviewMode, ModePreview?> handler, CancellationToken stop) =>
            Enum.TryParse<HouseMode>(mode, ignoreCase: true, out var to) && Enum.IsDefined(to)
            && await handler.HandleAsync(new PreviewMode(place, to), stop) is { } preview ? Results.Ok(preview) : Results.NotFound());
        api.MapGet("/modes/{place:guid}/changes", (Guid place, IQueryHandler<ListModeChanges, Page<ModeChangeView>> handler, CancellationToken stop, int page = 1) =>
            handler.HandleAsync(new ListModeChanges(place, page), stop));
    }
}
