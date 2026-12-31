using Kiwibi.Application;
using Kiwibi.Application.Webhooks;

namespace Kiwibi.Cloud.Api;

public sealed record WebhookPauseRequest(bool Paused);

/// <summary>Les intégrations : jamais pendant une assistance (aucune adresse n'est marquée pour elle).</summary>
public static class WebhookEndpoints
{
    public static void MapWebhooks(this IEndpointRouteBuilder api)
    {
        api.MapGet("/webhooks", async (IQueryHandler<ListWebhooks, List<WebhookView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListWebhooks(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/webhooks", async (WebhookSettings r, ICommandHandler<CreateWebhook, WebhookSecretView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateWebhook(r), stop)).ToHttp());
        api.MapPut("/webhooks/{id:guid}", async (Guid id, WebhookSettings r, ICommandHandler<ChangeWebhook, WebhookView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangeWebhook(id, r), stop)).ToHttp());
        api.MapDelete("/webhooks/{id:guid}", async (Guid id, ICommandHandler<DeleteWebhook, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteWebhook(id), stop)).ToHttp());
        api.MapPost("/webhooks/{id:guid}/pause", async (Guid id, WebhookPauseRequest r, ICommandHandler<PauseWebhook, WebhookView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PauseWebhook(id, r.Paused), stop)).ToHttp());
        api.MapPost("/webhooks/{id:guid}/secret", async (Guid id, ICommandHandler<RenewWebhookSecret, WebhookSecretView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenewWebhookSecret(id), stop)).ToHttp());
        api.MapPost("/webhooks/{id:guid}/test", async (Guid id, ICommandHandler<TestWebhook, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new TestWebhook(id), stop)).ToHttp());
        api.MapGet("/webhooks/{id:guid}/attempts", async (Guid id, int? page, IQueryHandler<ListWebhookAttempts, Page<WebhookAttemptView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListWebhookAttempts(id, page ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound());
    }
}
