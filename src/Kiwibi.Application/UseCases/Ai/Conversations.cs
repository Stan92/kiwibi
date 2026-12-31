using System.Text.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Le fil des conversations en cours, avec ce que l'assistant a lu : « et le minimum ? » ne relit pas tout. Gardé dans
/// Redis, une heure après la dernière question. Perdu, ou Redis arrêté, la conversation reprend avec son seul texte.
/// </summary>
public sealed class ConversationThreads(IDistributedCache cache, ILogger<ConversationThreads> logger)
{
    /// <summary>Au-delà, les plus anciennes questions sont oubliées : tout est renvoyé, et facturé, à chaque fois.</summary>
    private const int MaxQuestions = 8, MaxLength = 60_000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private static string KeyOf(Guid conversation) => $"kiwibi:ai:thread:{conversation:N}";

    /// <param name="stored">Relit, sans ses lectures, les derniers messages gardés en base, au plus autant que demandé.</param>
    public async Task<List<ChatMessage>> ReadAsync(
        Guid conversation, Func<int, CancellationToken, Task<List<(string Text, bool Answer)>>> stored, CancellationToken stop)
    {
        try
        {
            if (await cache.GetAsync(KeyOf(conversation), stop) is { } kept) return Decode(kept);
        }
        catch (Exception e) when (e is not OperationCanceledException) { Report(e); }

        var messages = await stored(MaxQuestions * 2, stop);
        return [.. messages.Select(m => new ChatMessage(m.Answer ? ChatRole.Assistant : ChatRole.User, m.Text))];
    }

    public async Task KeepAsync(Guid conversation, List<ChatMessage> thread, CancellationToken stop)
    {
        try
        {
            await cache.SetAsync(KeyOf(conversation), Encode(thread), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime }, stop);
        }
        catch (Exception e) when (e is not OperationCanceledException) { Report(e); }
    }

    public async Task ForgetAsync(Guid conversation, CancellationToken stop)
    {
        try { await cache.RemoveAsync(KeyOf(conversation), stop); }
        catch (Exception e) when (e is not OperationCanceledException) { Report(e); }
    }

    /// <summary>Coupé seulement devant une question : un résultat d'outil sans sa demande serait refusé.</summary>
    internal static byte[] Encode(List<ChatMessage> thread)
    {
        while (true)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(thread, ReadingTools.Json);
            var questions = thread.Count(m => m.Role == ChatRole.User);
            if (questions <= 1 || (questions <= MaxQuestions && bytes.Length <= MaxLength)) return bytes;
            thread = [.. thread.Skip(1).SkipWhile(m => m.Role != ChatRole.User)];
        }
    }

    internal static List<ChatMessage> Decode(byte[] kept)
    {
        var thread = JsonSerializer.Deserialize<List<ChatMessage>>(kept, ReadingTools.Json)!;
        // Relu, un texte est devenu un morceau de JSON : il partirait entre guillemets.
        foreach (var result in thread.SelectMany(m => m.Contents).OfType<FunctionResultContent>())
            if (result.Result is JsonElement { ValueKind: JsonValueKind.String } text) result.Result = text.GetString();
        return thread;
    }

    private void Report(Exception e) => logger.LogWarning("Fil de conversation indisponible : {Kind}", e.GetType().Name);
}

public sealed record ConversationView(Guid Id, string Title, DateTimeOffset LastAt);

/// <summary>Ses conversations, la plus récente d'abord.</summary>
public sealed record ListConversations(int Page);

public sealed class ListConversationsHandler(KiwibiDbContext db) : IQueryHandler<ListConversations, Page<ConversationView>>
{
    public async Task<Page<ConversationView>> HandleAsync(ListConversations query, CancellationToken stop) =>
        await db.AiConversations.OrderByDescending(c => c.LastAt).ThenBy(c => c.Id)
            .Select(c => new ConversationView(c.Id, c.Title, c.LastAt))
            .ToPageAsync(await db.AiConversations.CountAsync(stop), query.Page, stop);
}

/// <param name="Provider">Qui a répondu ; null pour une question.</param>
public sealed record ConversationMessageView(string Text, string? Provider, AiSource[] Sources, DateTimeOffset At, ProposalView[] Proposals, AiOutputView[] Outputs);

/// <summary>Les derniers messages d'une conversation. Null si elle n'existe pas, ou n'est pas à cette personne.</summary>
public sealed record GetConversation(Guid Id);

public sealed class GetConversationHandler(KiwibiDbContext db, ProposalCards cards) : IQueryHandler<GetConversation, List<ConversationMessageView>?>
{
    private const int Shown = 100;

    public async Task<List<ConversationMessageView>?> HandleAsync(GetConversation query, CancellationToken stop)
    {
        if (!await db.AiConversations.AnyAsync(c => c.Id == query.Id, stop)) return null;
        var messages = await db.AiMessages.AsNoTracking().Where(m => m.ConversationId == query.Id)
            .OrderByDescending(m => m.At).ThenByDescending(m => m.Id).Take(Shown).ToListAsync(stop);
        messages.Reverse();
        var proposals = await cards.ByMessageAsync(query.Id, stop);
        var outputs = await AskAssistantHandler.OutputsAsync(db.AiOutputs, query.Id, stop);
        return [.. messages.Select(m => new ConversationMessageView(
            m.Text, m.Provider is { } provider ? AiKeys.Code(provider) : null, m.Sources, m.At, [.. proposals[m.Id]], [.. outputs[m.Id]]))];
    }
}

[AllowedFor(MemberRole.User)]
public sealed record DeleteConversation(Guid Id);

public sealed class DeleteConversationHandler(KiwibiDbContext db, ConversationThreads threads) : ICommandHandler<DeleteConversation, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteConversation command, CancellationToken stop)
    {
        if (await db.AiConversations.Where(c => c.Id == command.Id).ExecuteDeleteAsync(stop) == 0) return Error.NotFound;
        await threads.ForgetAsync(command.Id, stop);
        return new Done();
    }
}

/// <summary>Un fichier préparé par Kiwa dans une conversation de la personne.</summary>
public sealed record GetAiFile(Guid Id);

public sealed class GetAiFileHandler(KiwibiDbContext db, AiFileSafe safe) : IQueryHandler<GetAiFile, AiFile?>
{
    public Task<AiFile?> HandleAsync(GetAiFile query, CancellationToken stop) => AiFile.FindAsync(db.AiOutputs, query.Id, safe, stop);
}
