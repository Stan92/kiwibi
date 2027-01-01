using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Core.Service;

namespace Kiwibi.Admin.Api;

public sealed record ServiceMailsRequest(bool Enabled);

/// <summary>« État du service », pour les super administrateurs, et la page d'état publique.</summary>
public static class ServiceEndpoints
{
    public static void MapService(this RouteGroupBuilder api)
    {
        api.MapGet("", (ServiceWatcher watcher, CancellationToken stop) => watcher.LatestAsync(stop));
        api.MapPost("/mail", async (ICommandHandler<TryMail, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new TryMail(), stop)).ToHttp());
        api.MapPut("/my-mails", async (ServiceMailsRequest r, ICommandHandler<SetMyServiceMails, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetMyServiceMails(r.Enabled), stop)).ToHttp());
    }

    public static void MapStatusRules(this RouteGroupBuilder api)
    {
        api.MapGet("", (IQueryHandler<GetStatusRules, StatusRules> handler, CancellationToken stop) => handler.HandleAsync(new GetStatusRules(), stop));
        api.MapPut("", async (StatusRules r, HttpContext http, ICommandHandler<SetStatusRules, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetStatusRules(r, http.Visitor()), stop)).ToHttp());
    }

    /// <summary>
    /// La page d'état publique, ouverte à tous : tout ce qu'elle emploie est sous « /status/ », et nginx ne laisse passer
    /// que cela sur son adresse. Sa réponse vient de la mémoire : elle ne coûte rien, et se passe de la base.
    /// </summary>
    public static void MapPublicStatus(this WebApplication app)
    {
        app.MapGet("/status/now", (HttpContext http, PublicStatusBoard board) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=30";
            return board.Latest;
        }).DisableHttpMetrics();
        // Le front la compile à la racine, avec les couleurs de la charte.
        app.MapGet("/status/page.css", (IWebHostEnvironment files) =>
            files.WebRootFileProvider.GetFileInfo("status-page.css") is { Exists: true, PhysicalPath: { } path } ? Results.File(path, "text/css") : Results.NotFound())
            .DisableHttpMetrics();
        app.MapFallbackToFile("/status/{*path:nonfile}", "status/index.html");
    }
}
