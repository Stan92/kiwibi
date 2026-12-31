using System.Net;
using System.Net.Http.Headers;
using Anthropic;
using Anthropic.Exceptions;
using Kiwibi.Application.Ai;
using Kiwibi.Core.Ai;

namespace Kiwibi.Application.Infrastructure.Ai;

/// <summary>
/// Demande au service d'IA la liste de ses modèles : c'est gratuit, et il refuse une clé qui n'est pas la sienne.
/// La clé ne voyage que dans un en-tête, jamais dans une adresse : elle n'atteint aucun journal.
/// </summary>
public sealed class AiKeyChecker(HttpClient http, AiSettings settings) : IAiKeyChecker
{
    public async Task<AiKeyCheck> CheckAsync(AiProvider provider, string key, CancellationToken stop)
    {
        try
        {
            return provider == AiProvider.OpenAi ? await AskOpenAiAsync(key, stop) : await AskAnthropicAsync(key, stop);
        }
        catch (Exception e) when (e is HttpRequestException or AnthropicIOException or Anthropic5xxException
                                      or AnthropicRateLimitException
                                  || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            return AiKeyCheck.Unreachable;
        }
    }

    private async Task<AiKeyCheck> AskOpenAiAsync(string key, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{settings.OpenAiUrl.TrimEnd('/')}/v1/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
        return response.StatusCode switch
        {
            HttpStatusCode.OK => AiKeyCheck.Valid,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiKeyCheck.Refused,
            _ => AiKeyCheck.Unreachable,
        };
    }

    private async Task<AiKeyCheck> AskAnthropicAsync(string key, CancellationToken stop)
    {
        AnthropicClient client = new() { ApiKey = key, HttpClient = http, BaseUrl = settings.AnthropicUrl };
        try
        {
            await client.Models.List(cancellationToken: stop);
            return AiKeyCheck.Valid;
        }
        catch (Exception e) when (e is AnthropicUnauthorizedException or AnthropicForbiddenException)
        {
            return AiKeyCheck.Refused;
        }
    }
}
