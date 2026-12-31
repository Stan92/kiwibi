using Kiwibi.Application;
using Kiwibi.Application.Live;

namespace Kiwibi.Cloud.Api;

public sealed record LiveSwitchRequest(bool On, string? Password = null);
public sealed record LiveOfferRequest(string? Offer, bool Full = false);
/// <summary>La question du serveur vidéo, avec les noms qu'il emploie. Le reste de ce qu'il envoie ne sert pas.</summary>
public sealed record VideoAccessRequest(string? User, string? Password, string? Action, string? Path);

/// <summary>Le direct d'une caméra. Aucune adresse n'est ouverte à l'assistance, ni aux écrans muraux : ils ont les leurs.</summary>
public static class LiveEndpoints
{
    public const string AccessPath = "/internal/video/access";

    public static void MapLive(this IEndpointRouteBuilder api)
    {
        api.MapGet("/devices/{id}/live", async (string id, IQueryHandler<GetLive, LiveStateView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetLive(id), stop) is { } live ? Results.Ok(live) : Results.NoContent());
        api.MapPut("/devices/{id}/live", async (string id, LiveSwitchRequest r, ICommandHandler<SetLive, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetLive(id, r.On, r.Password), stop)).ToHttp());
        api.MapPost("/devices/{id}/live", async (string id, LiveOfferRequest r, ICommandHandler<WatchLive, LiveSessionView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new WatchLive(id, r.Offer, r.Full), stop)).ToHttp());
        api.MapPost("/live/{viewer:guid}", async (Guid viewer, ICommandHandler<KeepLive, LiveSessionView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new KeepLive(viewer), stop)).ToHttp());
        api.MapDelete("/live/{viewer:guid}", async (Guid viewer, ICommandHandler<StopLive, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StopLive(viewer), stop)).ToHttp());
    }

    /// <summary>
    /// Le serveur vidéo demande ici qui a le droit d'envoyer ou de lire. nginx ne sert pas cette adresse ; et sans l'un des
    /// codes tirés au hasard, valables le temps d'un direct, la réponse est toujours non.
    /// </summary>
    public static void MapVideoAccess(this WebApplication app) =>
        app.MapPost(AccessPath, (VideoAccessRequest r, LiveDesk desk) => r.Action switch
        {
            "publish" when desk.MaySend(r.Path, r.Password) => Results.Ok(),
            // Il ferme lui-même la lecture à cette heure.
            "read" when desk.MayRead(r.Path, r.User, r.Password) is { } until => Results.Ok(new { expireAt = until }),
            _ => Results.Unauthorized(),
        }).DisableHttpMetrics();
}
