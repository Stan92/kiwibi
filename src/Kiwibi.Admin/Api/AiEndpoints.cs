using Kiwibi.Admin.UseCases;
using Kiwibi.Application.Ai;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Kiwibi.Admin.Api;

public sealed record AiKeyRequest(string? Key, string? Password);
public sealed record AiLimitRequest(int MonthlyCalls, string? Password);
public sealed record QuestionRequest(string? Question, string? TimeZone, Guid? Conversation = null);

public static class AiEndpoints
{
    /// <summary>L'assistant : tout collaborateur, dès que l'administration a une clé valable.</summary>
    public static void MapAssistant(this RouteGroupBuilder ai)
    {
        ai.MapGet("", async (IQueryHandler<GetAdminAiStatus, AdminAiStatus> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAdminAiStatus(), stop));
        ai.MapPost("/questions", async (
            QuestionRequest r, ICommandHandler<AskAdminAssistant, AssistantAnswer> handler, HttpContext http, IOptions<JsonOptions> json) =>
        {
            var asked = await handler.HandleAsync(new AskAdminAssistant(r.Conversation, r.Question, r.TimeZone, http.Visitor()), http.RequestAborted);
            if (asked.Value is not { } answer) return asked.ToHttp();
            await AssistantStream.WriteAsync(answer, http, json.Value.SerializerOptions);
            return Results.Empty;
        }).RequireRateLimiting(Protection.Assistant);
        ai.MapGet("/conversations", (IQueryHandler<ListAdminConversations, Page<ConversationView>> handler, CancellationToken stop, int page = 1) =>
            handler.HandleAsync(new ListAdminConversations(page), stop));
        ai.MapGet("/conversations/{id:guid}", async (Guid id, IQueryHandler<GetAdminConversation, List<ConversationMessageView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAdminConversation(id), stop) is { } messages ? Results.Ok(messages) : Results.NotFound());
        ai.MapDelete("/conversations/{id:guid}", async (Guid id, ICommandHandler<DeleteAdminConversation, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteAdminConversation(id), stop)).ToHttp());
        // Un fichier préparé par Kiwa, pendant un jour : jamais gardé par le navigateur ni par un intermédiaire.
        ai.MapGet("/files/{id:guid}", async (Guid id, IQueryHandler<GetAdminAiFile, AiFile?> handler, HttpContext http, CancellationToken stop) =>
        {
            if (await handler.HandleAsync(new GetAdminAiFile(id), stop) is not { } file) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(file.Content, Workbooks.ContentType, file.Name);
        });
    }

    /// <summary>Les clés et le plafond de l'assistant de l'administration : super administrateurs seulement.</summary>
    public static void MapAiSettings(this RouteGroupBuilder ai)
    {
        ai.MapGet("/keys", async (IQueryHandler<ListOperatorAiKeys, AiKeyView[]> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListOperatorAiKeys(), stop));
        ai.MapPut("/keys/{provider}", async (string provider, AiKeyRequest r, HttpContext http, ICommandHandler<SetOperatorAiKey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetOperatorAiKey(provider, r.Key, r.Password, http.Visitor()), stop)).ToHttp());
        // Par POST : retirer une clé demande le mot de passe, et une demande DELETE ne porte pas de contenu.
        ai.MapPost("/keys/{provider}/remove", async (string provider, ConfirmRequest r, HttpContext http, ICommandHandler<RemoveOperatorAiKey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveOperatorAiKey(provider, r.Password, http.Visitor()), stop)).ToHttp());
        ai.MapGet("/usage", async (IQueryHandler<GetOperatorAiUsage, AiUsageView> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetOperatorAiUsage(), stop));
        ai.MapPut("/limit", async (AiLimitRequest r, HttpContext http, ICommandHandler<SetAssistantLimit, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetAssistantLimit(r.MonthlyCalls, r.Password, http.Visitor()), stop)).ToHttp());
    }
}
