using Kiwibi.Application;
using Kiwibi.Application.Cameras;
using Kiwibi.Application.Live;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Modes;

namespace Kiwibi.Cloud.Api;

public sealed record LiveSwitchRequest(bool On, string? Password = null);
public sealed record SurveillanceRequest(HouseMode[]? Modes, SurveillanceRest Rest, PauseSlot[]? Hours, int LeaveMinutes, string? TimeZone);
public sealed record LiveOfferRequest(string? Offer, bool Full = false);
/// <summary>La question du serveur vidéo, avec les noms qu'il emploie. Le reste de ce qu'il envoie ne sert pas.</summary>
public sealed record VideoAccessRequest(string? User, string? Password, string? Action, string? Path);

/// <summary>La surveillance et le direct d'une caméra. Aucune adresse du direct n'est ouverte à l'assistance, ni aux écrans muraux : ils ont les leurs.</summary>
public static class LiveEndpoints
{
    public const string AccessPath = "/internal/video/access";

    public static void MapLive(this IEndpointRouteBuilder api)
    {
        api.MapGet("/devices/{id}/live", async (string id, IQueryHandler<GetLive, LiveStateView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetLive(id), stop) is { } live ? Results.Ok(live) : Results.NoContent());
        api.MapPut("/devices/{id}/live", async (string id, LiveSwitchRequest r, ICommandHandler<SetLive, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetLive(id, r.On, r.Password), stop)).ToHttp());
        api.MapGet("/devices/{id}/surveillance", async (string id, IQueryHandler<GetSurveillance, SurveillanceView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetSurveillance(id), stop) is { } view ? Results.Ok(view) : Results.NoContent()).ForAssistance(AssistanceUse.Read);
        api.MapPut("/devices/{id}/surveillance", async (string id, SurveillanceRequest r, ICommandHandler<SetSurveillance, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetSurveillance(id, r.Modes, r.Rest, r.Hours, r.LeaveMinutes, r.TimeZone), stop)).ToHttp())
            .ForAssistance(AssistanceUse.Change, "Surveillance d'une caméra réglée");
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
