using Kiwibi.Core.Webhooks;

namespace Kiwibi.Core.Ai;

/// <summary>
/// L'adresse de l'IA d'un compte : un serveur qui parle comme OpenAI (Ollama, vLLM, Mistral…). Publique et en HTTPS,
/// comme celle d'un webhook : sinon un client ferait appeler par Kiwibi des services internes. Une installation chez
/// le client peut permettre les adresses de son réseau.
/// </summary>
public static class OwnAi
{
    public const int MaxModel = 200, MaxKey = 500, MaxModels = 200;
    private const string Chat = "/chat/completions", Version = "/v1";

    /// <summary>Telle qu'elle sera appelée, sans barre à la fin ; null si elle ne convient pas.</summary>
    public static string? Clean(string? typed, bool privateToo)
    {
        var url = typed?.Trim().TrimEnd('/');
        // Certains guides donnent l'adresse complète d'un appel : seul son début sert.
        if (url?.EndsWith(Chat, StringComparison.OrdinalIgnoreCase) == true) url = url[..^Chat.Length].TrimEnd('/');
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Query.Length > 0 || uri.Fragment.Length > 0) return null;
        return WebhookAddress.IsAllowed(url) || privateToo && IsWeb(url, uri) ? url : null;
    }

    private static bool IsWeb(string url, Uri uri) =>
        url.Length <= WebhookAddress.MaxLength && uri.UserInfo.Length == 0 && uri.Host.Length > 0
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>Les adresses à essayer : « /v1 » est souvent oublié.</summary>
    public static string[] Candidates(string url) =>
        url.EndsWith(Version, StringComparison.OrdinalIgnoreCase) ? [url] : [url, url + Version];

    /// <summary>La clé est facultative : beaucoup de serveurs installés chez soi n'en demandent pas.</summary>
    public static bool IsKey(string key) => key.Length <= MaxKey && key.All(c => c is > ' ' and < (char)127);

    public static bool IsModel(string? name) => name is { Length: > 0 and <= MaxModel } && !name.Any(char.IsControl);

    /// <summary>« ia.example.com » : ce qu'on montre à tous les membres, pour qu'ils sachent qui reçoit leurs questions.</summary>
    public static string Host(string url) => new Uri(url).Host;
}
