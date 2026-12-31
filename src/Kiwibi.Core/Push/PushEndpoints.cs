namespace Kiwibi.Core.Push;

/// <summary>
/// L'adresse où un navigateur veut recevoir ses notifications. C'est lui qui la donne, et le serveur y écrira :
/// seules celles des services connus sont acceptées, sinon n'importe qui ferait appeler l'adresse de son choix.
/// </summary>
public static class PushEndpoints
{
    public const int MaxLength = 1000;

    /// <summary>Chrome et Edge sur Android, Firefox, Edge sur Windows, Safari.</summary>
    private static readonly string[] Services =
        ["fcm.googleapis.com", "push.services.mozilla.com", "notify.windows.com", "push.apple.com"];

    public static bool IsAllowed(string? endpoint) =>
        endpoint is { Length: > 0 and <= MaxLength }
        && Uri.TryCreate(endpoint, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort
        && url.UserInfo.Length == 0
        && Services.Any(service => url.Host == service || url.Host.EndsWith("." + service, StringComparison.Ordinal));
}
