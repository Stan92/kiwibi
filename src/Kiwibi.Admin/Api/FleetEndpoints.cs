using Kiwibi.Admin.Security;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Core.Fleet;

namespace Kiwibi.Admin.Api;

/// <summary>L'état du parc : tout collaborateur le lit, seuls les super administrateurs règlent ses seuils.</summary>
public static class FleetEndpoints
{
    public static void MapFleet(this RouteGroupBuilder api)
    {
        api.MapGet("/fleet", async (IQueryHandler<GetFleetHealth, FleetHealthView> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetFleetHealth(), stop));
        api.MapGroup("/fleet").AddEndpointFilter<SuperAdministratorFilter>()
            .MapPut("/thresholds", async (FleetThresholds r, HttpContext http, ICommandHandler<SetFleetThresholds, Done> handler, CancellationToken stop) =>
                (await handler.HandleAsync(new SetFleetThresholds(r, http.Visitor()), stop)).ToHttp());
    }
}
