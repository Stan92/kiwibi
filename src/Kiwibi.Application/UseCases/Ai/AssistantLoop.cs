using System.Text.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Question, lectures, réponse : le modèle demande ce qu'il veut lire, l'application le lit et le lui rend. Commun aux
/// assistants de Kiwibi et de l'administration ; chacun apporte ses consignes et ses outils.
/// </summary>
public sealed class AssistantLoop(AiCaller caller)
{
    private const int MaxSteps = 6, MaxReadings = 12, MaxTokens = 4000;

    /// <summary>Ces outils reçoivent le texte tel que l'IA l'a écrit : une question notée sans réponse ne doit nommer personne.</summary>
    private static readonly HashSet<string> Verbatim = ["note_unanswered"];

    /// <summary>
    /// Le fil porte les pseudonymes : l'IA ne voit jamais un nom. Ses demandes, sa réponse et ce qu'elle écrit pendant
    /// qu'elle répond reprennent les noms.
    /// </summary>
    public async Task<(string Text, AiProvider Provider)> RunAsync(
        List<ChatMessage> thread, string instructions, List<AIFunction> available, List<AiModel> models, IPseudonyms people,
        Func<AssistantEvent, Task> tell, CancellationToken stop)
    {
        var readings = 0;
        for (var step = 1; step <= MaxSteps; step++)
        {
            var options = new ChatOptions
            {
                Instructions = instructions, MaxOutputTokens = MaxTokens, Tools = [.. available],
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low },
                // À la dernière étape, il doit conclure avec ce qu'il a.
                ToolMode = step == MaxSteps || readings >= MaxReadings ? ChatToolMode.None : ChatToolMode.Auto,
            };
            var written = new RevealingStream(people, text => tell(new AssistantEvent.Text(text)), stop);
            var reply = await caller.CallAsync(AiNeed.Assistant, thread, options, models, written.WriteAsync, stop);
            await written.FlushAsync();
            thread.AddRange(reply.Messages);
            var demands = reply.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
            if (reply.FinishReason == ChatFinishReason.ContentFilter) throw new AiStoppedException(T("Le service d'IA a refusé de répondre à cette question."));
            if (demands.Count == 0)
                return reply.Text.Trim() is { Length: > 0 } text
                    ? (await people.RevealAsync(text, stop), models[0].Provider) : throw new AiStoppedException(T("L'assistant n'a pas trouvé de réponse. Reformulez votre question."));
            // Une demande coupée peut avoir l'air complète : elle ne doit pas être exécutée.
            if (reply.FinishReason == ChatFinishReason.Length) break;

            var results = new List<AIContent>();
            foreach (var demand in demands)
            {
                // Chaque demande doit recevoir sa réponse, même celles qui dépassent la limite.
                if (++readings > MaxReadings)
                {
                    results.Add(new FunctionResultContent(demand.CallId, """{"error":"Trop de lectures pour cette question : réponds avec ce que tu as."}"""));
                    continue;
                }
                await tell(new AssistantEvent.Reading(demand.Name));
                var asked = Verbatim.Contains(demand.Name) ? demand : await RevealAsync(demand, people, stop);
                var read = await ReadingTools.RunAsync(available, asked, stop);
                results.Add(new FunctionResultContent(demand.CallId, await people.HideReadingAsync(read, stop)));
            }
            thread.Add(new ChatMessage(ChatRole.Tool, results));
        }
        throw new AiStoppedException(T("Cette question demande trop de lectures. Essayez une question plus précise."));
    }

    /// <summary>Une demande avec les noms à la place des pseudonymes : « cherche P-7KQ3MX » cherche la personne.</summary>
    private static async Task<FunctionCallContent> RevealAsync(FunctionCallContent demand, IPseudonyms people, CancellationToken stop)
    {
        if (demand.Arguments is not { Count: > 0 } arguments) return demand;
        var revealed = new Dictionary<string, object?>();
        foreach (var (name, value) in arguments)
            revealed[name] = value switch
            {
                string text => await people.RevealAsync(text, stop),
                JsonElement json => await RevealAsync(json, people, stop),
                _ => value,
            };
        return new FunctionCallContent(demand.CallId, demand.Name, revealed);
    }

    /// <summary>Jusqu'au fond : les feuilles d'un fichier portent les paramètres de leurs lectures.</summary>
    private static async Task<JsonElement> RevealAsync(JsonElement value, IPseudonyms people, CancellationToken stop)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return JsonSerializer.SerializeToElement(await people.RevealAsync(value.GetString()!, stop));
            case JsonValueKind.Array:
                var items = new List<JsonElement>();
                foreach (var item in value.EnumerateArray()) items.Add(await RevealAsync(item, people, stop));
                return JsonSerializer.SerializeToElement(items);
            case JsonValueKind.Object:
                var properties = new Dictionary<string, JsonElement>();
                foreach (var property in value.EnumerateObject()) properties[property.Name] = await RevealAsync(property.Value, people, stop);
                return JsonSerializer.SerializeToElement(properties);
            default:
                return value;
        }
    }
}
