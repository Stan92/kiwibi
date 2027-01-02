using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

#pragma warning disable SCME0001   // les champs écrits à la main (« Patch ») peuvent encore changer : à revoir avec ce programme

namespace Kiwibi.Application.Infrastructure.Ai;

/// <summary>
/// L'IA d'un compte, par « Chat Completions » : le langage d'OpenAI que parlent Ollama, vLLM et Mistral. Seuls les champs
/// connus de tous partent.
/// </summary>
public static class OwnAiChat
{
    public const string Name = "OwnAi";

    public static IChatClient Open(HttpClient http, string url, string? key, string model) =>
        // Le programme d'OpenAI exige une clé ; un serveur qui n'en demande pas ignore celle-ci.
        new Common(new OpenAIClient(new ApiKeyCredential(string.IsNullOrEmpty(key) ? "none" : key), new OpenAIClientOptions
            {
                Endpoint = new Uri(url),
                Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0),
            })
            .GetChatClient(model).AsIChatClient());

    private sealed class Common(IChatClient inner) : DelegatingChatClient(inner)
    {
        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            options = options?.Clone() ?? new ChatOptions();
            // Le réglage du raisonnement varie d'un modèle à l'autre, et certains serveurs refusent qu'on en parle.
            options.Reasoning = null;
            if (options.MaxOutputTokens is { } most)
            {
                options.MaxOutputTokens = null;
                options.RawRepresentationFactory = _ =>
                {
                    // « max_completion_tokens », que ce programme enverrait, n'est pas connu de Mistral.
                    var raw = new ChatCompletionOptions();
                    raw.Patch.Set("$.max_tokens"u8, most);
                    return raw;
                };
            }
            return base.GetStreamingResponseAsync(messages, options, cancellationToken);
        }
    }
}
