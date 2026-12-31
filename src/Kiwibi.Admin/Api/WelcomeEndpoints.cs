using Kiwibi.Admin.Security;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;

namespace Kiwibi.Admin.Api;

/// <summary>L'accueil des nouveaux comptes : tout collaborateur lit le délai, seuls les super administrateurs le changent.</summary>
public static class WelcomeEndpoints
{
    public sealed record WelcomeRequest(int HelpAfterDays);

    public static void MapWelcome(this RouteGroupBuilder api)
    {
        api.MapGet("/welcome", async (IQueryHandler<GetWelcome, WelcomeView> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetWelcome(), stop));
        api.MapGroup("/welcome").AddEndpointFilter<SuperAdministratorFilter>()
            .MapPut("", async (WelcomeRequest r, HttpContext http, ICommandHandler<SetWelcome, Done> handler, CancellationToken stop) =>
                (await handler.HandleAsync(new SetWelcome(r.HelpAfterDays, http.Visitor()), stop)).ToHttp());
    }
}
