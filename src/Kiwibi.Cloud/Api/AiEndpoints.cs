using System.Text.Json;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Kiwibi.Cloud.Api;

public sealed record AiKeyRequest(string? Key, string? Password);
public sealed record OwnAiRequest(string? Url, string? Key, string? Model = null, string? Password = null);
public sealed record QuestionRequest(string? Question, string? TimeZone, Guid? Conversation = null, string? Device = null);
/// <param name="Rule">La règle modifiée par la personne. Null : telle que proposée.</param>
public sealed record AcceptRequest(ProposedRule? Rule);

/// <param name="Previous">Le dessin affiché, s'il faut le retoucher.</param>
public sealed record DrawingRequest(string? Description, string? Previous = null);

public static class AiEndpoints
{
    public static void MapAi(this IEndpointRouteBuilder api)
    {
        api.MapGet("/ai", (IQueryHandler<GetAiStatus, AiStatus> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetAiStatus(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPut("/ai/choices", async (SetAssistantChoices r, ICommandHandler<SetAssistantChoices, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPut("/ai/auto-send", async (AllowAutoSend r, ICommandHandler<AllowAutoSend, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapGet("/ai/keys", async (IQueryHandler<ListAiKeys, AiKeyView[]?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListAiKeys(), stop) is { } keys ? Results.Ok(keys) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPut("/ai/keys/{provider}", async (
            string provider, AiKeyRequest r, ICommandHandler<SetAiKey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetAiKey(provider, r.Key, r.Password), stop)).ToHttp());
        // Par POST : retirer une clé demande le mot de passe, et une demande DELETE ne porte pas de contenu.
        api.MapPost("/ai/keys/{provider}/remove", async (
            string provider, ConfirmRequest r, ICommandHandler<RemoveAiKey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveAiKey(provider, r.Password), stop)).ToHttp());
        api.MapGet("/ai/own", async (IQueryHandler<GetOwnAi, OwnAiSettingsView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetOwnAi(), stop) is { } own ? Results.Ok(own) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/ai/own/models", async (OwnAiRequest r, ICommandHandler<LookForModels, FoundModels> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new LookForModels(r.Url, r.Key), stop)).ToHttp());
        api.MapPut("/ai/own", async (OwnAiRequest r, ICommandHandler<SetOwnAi, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetOwnAi(r.Url, r.Key, r.Model, r.Password), stop)).ToHttp());
        api.MapPost("/ai/own/remove", async (ConfirmRequest r, ICommandHandler<RemoveOwnAi, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveOwnAi(r.Password), stop)).ToHttp());
        api.MapGet("/ai/usage", async (IQueryHandler<GetAiUsage, AiUsageView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAiUsage(), stop) is { } usage ? Results.Ok(usage) : ((Result<Done>)Error.Forbidden).ToHttp());

        api.MapPost("/ai/questions", async (
            QuestionRequest r, ICommandHandler<AskAssistant, AssistantAnswer> handler, HttpContext http, IOptions<JsonOptions> json) =>
        {
            var asked = await handler.HandleAsync(new AskAssistant(r.Conversation, r.Question, r.Device, r.TimeZone), http.RequestAborted);
            if (asked.Value is not { } answer) return asked.ToHttp();
            await AssistantStream.WriteAsync(answer, http, json.Value.SerializerOptions);
            return Results.Empty;
        }).RequireRateLimiting(Protection.Assistant);
        api.MapPost("/devices/{id}/drawing-drafts", async (
            string id, DrawingRequest r, ICommandHandler<ComposeDrawing, DrawingDraft> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ComposeDrawing(id, r.Description, r.Previous), stop)).ToHttp())
            .RequireRateLimiting(Protection.Assistant);
        api.MapGet("/ai/conversations", (
            IQueryHandler<ListConversations, Page<ConversationView>> handler, CancellationToken stop, int page = 1) =>
            handler.HandleAsync(new ListConversations(page), stop));
        api.MapGet("/ai/conversations/{id:guid}", async (
            Guid id, IQueryHandler<GetConversation, List<ConversationMessageView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetConversation(id), stop) is { } messages ? Results.Ok(messages) : Results.NotFound());
        api.MapDelete("/ai/conversations/{id:guid}", async (
            Guid id, ICommandHandler<DeleteConversation, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteConversation(id), stop)).ToHttp());
        // Un fichier préparé par Kiwa, pendant un jour : jamais gardé par le navigateur ni par un intermédiaire.
        api.MapGet("/ai/files/{id:guid}", async (Guid id, IQueryHandler<GetAiFile, AiFile?> handler, HttpContext http, CancellationToken stop) =>
        {
            if (await handler.HandleAsync(new GetAiFile(id), stop) is not { } file) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(file.Content, Workbooks.ContentType, file.Name);
        });
        api.MapGet("/ai/proposals/{id:guid}", async (Guid id, IQueryHandler<GetProposal, ProposalView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetProposal(id), stop) is { } proposal ? Results.Ok(proposal) : Results.NotFound());
        api.MapPost("/ai/proposals/{id:guid}/accept", async (
            Guid id, AcceptRequest r, ICommandHandler<AcceptProposal, ProposalView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AcceptProposal(id, r.Rule), stop)).ToHttp());
        api.MapPost("/ai/proposals/{id:guid}/send", async (
            Guid id, ICommandHandler<SendProposedMessage, ProposalView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SendProposedMessage(id), stop)).ToHttp());
        api.MapPost("/ai/proposals/{id:guid}/dismiss", async (
            Guid id, ICommandHandler<DismissProposal, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DismissProposal(id), stop)).ToHttp());
    }
}
