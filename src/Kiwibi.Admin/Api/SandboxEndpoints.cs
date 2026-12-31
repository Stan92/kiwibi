using Kiwibi.Admin.Security;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Core.Accounts;

namespace Kiwibi.Admin.Api;

/// <summary>Les limites du bac à sable : tout collaborateur les lit, seuls les super administrateurs les changent.</summary>
public static class SandboxEndpoints
{
    public static void MapSandboxLimits(this RouteGroupBuilder api)
    {
        api.MapGet("/sandbox-limits", async (IQueryHandler<GetSandboxLimits, SandboxLimitValues> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetSandboxLimits(), stop));
        api.MapGroup("/sandbox-limits").AddEndpointFilter<SuperAdministratorFilter>()
            .MapPut("", async (SandboxLimitValues r, HttpContext http, ICommandHandler<SetSandboxLimits, Done> handler, CancellationToken stop) =>
                (await handler.HandleAsync(new SetSandboxLimits(r, http.Visitor()), stop)).ToHttp());
    }
}
