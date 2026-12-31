using Kiwibi.Application;
using Kiwibi.Application.Fleet;

namespace Kiwibi.Cloud.Api;

/// <summary>L'état du parc : les cartes qui vont mal, chacun pour ses lieux.</summary>
public static class FleetEndpoints
{
    public static void MapFleet(this IEndpointRouteBuilder api) =>
        api.MapGet("/fleet", async (IQueryHandler<GetFleet, FleetView> handler, CancellationToken stop, string? device = null) =>
            Results.Ok(await handler.HandleAsync(new GetFleet(device), stop)))
            .ForAssistance(AssistanceUse.Read);
}
