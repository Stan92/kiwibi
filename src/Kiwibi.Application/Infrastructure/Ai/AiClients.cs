using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using Anthropic;
using Anthropic.Exceptions;
using Kiwibi.Application.Ai;
using Kiwibi.Core.Ai;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Responses;

#pragma warning disable OPENAI001   // OpenAI dit que ce programme peut encore changer : à revoir quand sa version change

namespace Kiwibi.Application.Infrastructure.Ai;

/// <summary>
/// Les deux services d'IA, par leurs programmes officiels, derrière la même interface. Aucun n'essaie deux fois de
/// lui-même : un appel sans réponse a pu être facturé, c'est à Kiwibi de décider de la suite.
/// </summary>
public sealed class AiClients(HttpClient http, IHttpClientFactory factory, AiSettings settings) : IAiClients
{
    public IChatClient Open(AiProvider provider, string key, string model) =>
        provider == AiProvider.Anthropic ? Claude(key, model) : OpenAi(key, model);

    public IChatClient OpenOwn(string url, string? key, string model) => OwnAiChat.Open(factory.CreateClient(OwnAiChat.Name), url, key, model);

    private IChatClient Claude(string key, string model) =>
        new AnthropicClient { ApiKey = key, HttpClient = http, BaseUrl = settings.AnthropicUrl, MaxRetries = 0 }.AsIChatClient(model);

    private IChatClient OpenAi(string key, string model) =>
        new Unstored(new OpenAIClient(new ApiKeyCredential(key), new OpenAIClientOptions
            {
                Endpoint = new Uri($"{settings.OpenAiUrl.TrimEnd('/')}/v1"),
                Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0),
            })
            .GetResponsesClient().AsIChatClient(model));

    /// <summary>
    /// Le service a-t-il dit non, nettement et sans rien facturer ? Null : on n'en sait rien, la demande a pu aboutir.
    /// Le message d'une erreur n'est jamais gardé : celui d'OpenAI contient un bout de la clé.
    /// </summary>
    public static AiRefusal? Explain(Exception error) => error switch
    {
        AnthropicUnauthorizedException => AiRefusal.Key,
        AnthropicApiException => AiRefusal.Service,
        ClientResultException { Status: > 0 } e => Of(e.Status),
        HttpRequestException { StatusCode: { } status } => Of((int)status),
        // Jamais joint : la demande n'est pas partie.
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError } =>
            AiRefusal.Service,
        { InnerException: { } inner } => Explain(inner),
        _ => null,
    };

    private static AiRefusal Of(int status) => status == (int)HttpStatusCode.Unauthorized ? AiRefusal.Key : AiRefusal.Service;

    /// <summary>Sans cela, OpenAI garde chaque réponse chez lui. Son raisonnement revient alors chiffré, pour lui être rendu.</summary>
    private sealed class Unstored(IChatClient inner) : DelegatingChatClient(inner)
    {
        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            options = options?.Clone() ?? new ChatOptions();
            options.RawRepresentationFactory = _ =>
            {
                var raw = new CreateResponseOptions { StoredOutputEnabled = false };
                raw.IncludedProperties.Add(IncludedResponseProperty.ReasoningEncryptedContent);
                return raw;
            };
            return base.GetStreamingResponseAsync(messages, options, cancellationToken);
        }
    }
}
