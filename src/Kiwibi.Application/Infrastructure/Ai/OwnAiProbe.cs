using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kiwibi.Application.Ai;
using Kiwibi.Core.Ai;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Infrastructure.Ai;

/// <summary>Essaie l'IA d'un compte par le même chemin que l'assistant : ce qui ne marchera pas se voit en la réglant.</summary>
public sealed class OwnAiProbe(IHttpClientFactory factory) : IOwnAiProbe
{
    /// <summary>Ce que l'assistant envoie à chaque question, consignes et outils (80 000 caractères mesurés le 02/01/2027).</summary>
    private const int Size = 80_000;
    private const int MaxList = 1_000_000;
    /// <summary>Des mots ordinaires : un petit modèle recopie mal une suite de chiffres, sans avoir rien oublié.</summary>
    private static readonly string[] Words = ["lantern", "orchard", "violin", "harbor", "pepper", "castle", "feather", "compass", "walnut", "canyon", "marble", "saddle"];
    // Ensemble, moins que les 60 secondes où nginx coupe.
    private static readonly TimeSpan ListTime = TimeSpan.FromSeconds(10), AnswerTime = TimeSpan.FromSeconds(45);

    public async Task<OwnAiModels> ListAsync(string url, string? key, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(ListTime);
        var problem = OwnAiProblem.Unreachable;
        foreach (var candidate in OwnAi.Candidates(url))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{candidate}/models");
                if (!string.IsNullOrEmpty(key)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await factory.CreateClient(OwnAiChat.Name).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return new(candidate, [], OwnAiProblem.Key);
                problem = OwnAiProblem.Unknown;
                if (!response.IsSuccessStatusCode) continue;
                await response.Content.LoadIntoBufferAsync(MaxList, limit.Token);
                using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(limit.Token));
                if (body.RootElement.ValueKind != JsonValueKind.Object || !body.RootElement.TryGetProperty("data", out var data)
                    || data.ValueKind != JsonValueKind.Array) continue;
                return new(candidate, [.. data.EnumerateArray()
                    .Select(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null)
                    .Where(OwnAi.IsModel).Distinct().Take(OwnAi.MaxModels)!], null);
            }
            // Ni du JSON, ni de taille raisonnable : ce n'est pas la bonne adresse, la suivante peut l'être.
            catch (Exception e) when (e is JsonException or HttpRequestException { HttpRequestError: HttpRequestError.ConfigurationLimitExceeded })
            {
                problem = OwnAiProblem.Unknown;
            }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !stop.IsCancellationRequested)
            {
                return new(url, [], OwnAiProblem.Unreachable);
            }
        }
        return new(url, [], problem);
    }

    /// <summary>
    /// Le modèle doit appeler un outil, avec un mot donné tout au début d'un texte aussi long que celui de l'assistant.
    /// Ollama coupe sans le dire ce qui dépasse sa mémoire de travail : le mot est alors perdu.
    /// </summary>
    public async Task<OwnAiProblem?> TryAsync(string url, string? key, string model, CancellationToken stop)
    {
        var word = Words[RandomNumberGenerator.GetInt32(Words.Length)];
        string? said = null;
        var tool = AIFunctionFactory.Create((string word) => word, "give_word", "Gives back the code word written at the beginning of the text.");
        var options = new ChatOptions { MaxOutputTokens = 2000, Tools = [tool], ToolMode = ChatToolMode.Auto };
        ChatMessage[] thread =
        [
            new(ChatRole.System, $"The code word is {word}."),
            new(ChatRole.User, $"{Filler()}\n\nWhat is the code word? Call the tool give_word with it, and write nothing else."),
        ];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(AnswerTime);
        try
        {
            using var client = OwnAiChat.Open(factory.CreateClient(OwnAiChat.Name), url, key, model);
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in client.GetStreamingResponseAsync(thread, options, limit.Token)) updates.Add(update);
            var reply = updates.ToChatResponse();
            said = reply.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().FirstOrDefault(c => c.Name == tool.Name)
                ?.Arguments is { } given && given.TryGetValue("word", out var value) ? value?.ToString() ?? "" : null;
            if (said is null) return reply.Text.Contains(word, StringComparison.OrdinalIgnoreCase) ? OwnAiProblem.Tools : OwnAiProblem.Memory;
            return said.Contains(word, StringComparison.OrdinalIgnoreCase) ? null : OwnAiProblem.Memory;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return OwnAiProblem.Slow; }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return StatusOf(e) switch
            {
                401 or 403 => OwnAiProblem.Key,
                404 => OwnAiProblem.Model,
                // Demande refusée : texte trop long, ou outils non permis par ce serveur.
                400 or 413 or 422 => OwnAiProblem.Rejected,
                _ => OwnAiProblem.Unreachable,
            };
        }
    }

    private static int StatusOf(Exception e) => e switch
    {
        System.ClientModel.ClientResultException r => r.Status,
        HttpRequestException { StatusCode: { } status } => (int)status,
        { InnerException: { } inner } => StatusOf(inner),
        _ => 0,
    };

    /// <summary>Des mesures inventées, rien du compte.</summary>
    private static string Filler()
    {
        var text = new StringBuilder("Measurements:\n", Size + 100);
        for (var line = 1; text.Length < Size; line++) text.Append("Sensor ").Append(line).Append(": temperature ").Append(15 + line % 12).Append(" degrees, humidity ").Append(40 + line % 30).Append(" percent\n");
        return text.ToString();
    }
}
