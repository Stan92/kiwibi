using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Ai;

/// <summary>L'IA s'arrête : la raison est montrée à la personne, dans sa langue.</summary>
public sealed class AiStoppedException(Text reason) : Exception(reason.In(Language.French))
{
    public Text Reason { get; } = reason;
}

/// <summary>Un appel payant : compté avant de partir, et confié à l'autre service si le premier refuse nettement.</summary>
public sealed class AiCaller(AiRouter router, IAiCallBook calls, ILogger<AiCaller> logger)
{
    /// <summary>
    /// Un appel au premier modèle de la liste. S'il refuse nettement, il en est retiré et le suivant prend sa place. Après
    /// un début de réponse ou un résultat incertain, jamais : la facture doublerait.
    /// </summary>
    /// <param name="tell">Reçoit le texte à mesure qu'il arrive.</param>
    public async Task<ChatResponse> CallAsync(
        AiNeed need, List<ChatMessage> thread, ChatOptions options, List<AiModel> models, Func<string, Task>? tell, CancellationToken stop)
    {
        while (models.Count > 0)
        {
            var model = models[0];
            var call = await calls.ReserveAsync(need, model.Provider, model.Name, stop)
                ?? throw new AiStoppedException(calls.LimitReached.Message);
            var updates = new List<ChatResponseUpdate>();
            try
            {
                await foreach (var update in model.Client.GetStreamingResponseAsync(thread, options, stop))
                {
                    updates.Add(update);
                    if (tell is not null && update.Text is { Length: > 0 } text) await tell(text);
                }
                var reply = updates.ToChatResponse();
                await calls.CloseAsync(call, AiOutcome.Done, reply.Usage?.InputTokenCount ?? 0, reply.Usage?.OutputTokenCount ?? 0, CancellationToken.None);
                return reply;
            }
            catch (Exception e) when (updates.Count == 0 && AiClients.Explain(e) is not null)
            {
                var refusal = AiClients.Explain(e)!.Value;
                await calls.CloseAsync(call, AiOutcome.Refused, 0, 0, CancellationToken.None);
                logger.LogWarning("Service d'IA {Provider} : refus ({Refusal}, {Kind})", model.Provider, refusal, e.GetType().Name);
                if (refusal == AiRefusal.Key) await router.KeyRefusedAsync(model.Provider, call.At, CancellationToken.None);
                models.RemoveAt(0);
                // Le raisonnement d'un service n'a pas de sens pour l'autre, qui refuserait la demande.
                foreach (var message in thread) message.Contents = [.. message.Contents.Where(c => c is not TextReasoningContent)];
                thread.RemoveAll(m => m.Contents.Count == 0);
            }
            catch
            {
                var usage = updates.ToChatResponse().Usage;
                await calls.CloseAsync(call, AiOutcome.Failed, usage?.InputTokenCount ?? 0, usage?.OutputTokenCount ?? 0, CancellationToken.None);
                throw;
            }
        }
        throw new AiStoppedException(T("Le service d'IA ne répond pas, ou refuse la clé de ce compte : elle n'est plus valable, ou n'a plus de crédit. Prévenez le super administrateur si cela dure."));
    }
}
