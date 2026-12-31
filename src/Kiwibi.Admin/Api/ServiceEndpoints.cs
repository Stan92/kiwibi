using Kiwibi.Admin.UseCases;
using Kiwibi.Application;

namespace Kiwibi.Admin.Api;

/// <summary>« État du service », pour les super administrateurs.</summary>
public static class ServiceEndpoints
{
    public static void MapService(this RouteGroupBuilder api)
    {
        api.MapGet("", (ServiceWatcher watcher, CancellationToken stop) => watcher.LatestAsync(stop));
        api.MapPost("/mail", async (ICommandHandler<TryMail, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new TryMail(), stop)).ToHttp());
    }
}
