using Kiwibi.Application;
using Kiwibi.Application.Support;

namespace Kiwibi.Cloud.Api;

public sealed record OpenAssistanceRequest(int Hours, string? Reason, bool Photos, bool Changes, string? Password);
public sealed record ChangeAssistanceRequest(int? Hours, bool Photos, bool Changes, string? Password);

/// <summary>L'accès d'assistance, côté client : le super administrateur l'ouvre, le change, le ferme et voit ses traces.</summary>
public static class AssistanceEndpoints
{
    public static void MapAssistance(this IEndpointRouteBuilder api)
    {
        api.MapGet("/me/assistance", async (IQueryHandler<GetAssistance, AssistanceView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAssistance(), stop) is { } open ? Results.Ok(open) : Results.NoContent());
        api.MapGet("/me/assistance/events", async (
            IQueryHandler<ListAssistanceEvents, Page<AssistanceEventView>?> handler, CancellationToken stop, int page = 1) =>
            await handler.HandleAsync(new ListAssistanceEvents(page), stop) is { } events
                ? Results.Ok(events) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/me/assistance", async (OpenAssistanceRequest r, ICommandHandler<OpenAssistance, AssistanceView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new OpenAssistance(r.Hours, r.Reason, r.Photos, r.Changes, r.Password), stop)).ToHttp());
        api.MapPut("/me/assistance", async (ChangeAssistanceRequest r, ICommandHandler<ChangeAssistance, AssistanceView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangeAssistance(r.Hours, r.Photos, r.Changes, r.Password), stop)).ToHttp());
        api.MapPost("/me/assistance/close", async (ICommandHandler<CloseAssistance, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CloseAssistance(), stop)).ToHttp());
    }
}
