using Kiwibi.Application;
using Kiwibi.Application.Support;

namespace Kiwibi.Cloud.Api;

/// <summary>Ce qu'une adresse permet pendant une assistance. Sans cette marque, elle est refusée.</summary>
public enum AssistanceUse { Read, Photos, Change }

/// <param name="Words">Pour une modification : ce qui est noté au journal du client, en français (« Commande envoyée »).</param>
public sealed record AssistanceRule(AssistanceUse Use, string? Words = null);

/// <summary>
/// Les règles d'une session d'assistance : chaque adresse permise l'est explicitement, tout le reste est refusé ; les
/// photos et les modifications seulement si le client les a permises. Les modifications réussies et les appareils
/// consultés sont notés pour lui.
/// </summary>
public static class AssistanceRules
{
    public static RouteHandlerBuilder ForAssistance(this RouteHandlerBuilder endpoint, AssistanceUse use, string? words = null) =>
        endpoint.WithMetadata(new AssistanceRule(use, words));

    public static async ValueTask<object?> ApplyAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next, AssistanceSession assistance)
    {
        var http = context.HttpContext;
        var rule = http.GetEndpoint()?.Metadata.GetMetadata<AssistanceRule>();
        var allowed = rule?.Use switch
        {
            AssistanceUse.Read => true,
            AssistanceUse.Photos => assistance.Photos,
            AssistanceUse.Change => assistance.Changes,
            _ => false,
        };
        if (!allowed) return Results.Problem(T("Ce n'est pas permis pendant une assistance.").ToString(), statusCode: 403);

        var result = await next(context);
        if (result is not IStatusCodeHttpResult { StatusCode: < 400 }) return result;
        var device = http.Request.RouteValues.TryGetValue("id", out var id) ? id as string : null;
        var trail = http.RequestServices.GetRequiredService<AssistanceTrail>();
        if (rule!.Use == AssistanceUse.Change) await trail.ModifiedAsync(assistance, rule.Words ?? "Modification", device, http.RequestAborted);
        else if (device is not null && http.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: "/api/devices/{id}" })
            await trail.ViewedAsync(assistance, device, http.RequestAborted);
        return result;
    }
}
