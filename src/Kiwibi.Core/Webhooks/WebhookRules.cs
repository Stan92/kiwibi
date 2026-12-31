using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Kiwibi.Core.Webhooks;

/// <summary>Ce qui peut déclencher un envoi. Les codes sont en anglais : les automatismes des clients s'en servent.</summary>
public static class WebhookKinds
{
    public const string AlertOpened = "alert.opened";
    public const string AlertClosed = "alert.closed";
    public const string DeviceEvent = "device.event";
    public const string DeviceOnline = "device.online";
    public const string DeviceOffline = "device.offline";
    public const string CommandDone = "command.done";
    public const string MeasureUpdated = "measure.updated";
    /// <summary>Envoyé seulement par le bouton « Envoyer un essai ».</summary>
    public const string Test = "test";

    public static readonly string[] Chosen = [AlertOpened, AlertClosed, DeviceEvent, DeviceOnline, DeviceOffline, CommandDone, MeasureUpdated];
}

/// <summary>
/// L'adresse appelée. HTTPS seulement, et jamais une adresse privée ou celle du serveur : sinon un client ferait appeler
/// par Kiwibi des services internes. Le nom est vérifié ici ; l'adresse IP réelle l'est à chaque connexion.
/// </summary>
public static class WebhookAddress
{
    public const int MaxLength = 1000;

    public static bool IsAllowed(string? url) =>
        url is { Length: > 0 and <= MaxLength }
        && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
        && uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
        && !IsLocalName(uri.IdnHost)
        && (!IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var ip) || IsPublic(ip));

    private static bool IsLocalName(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || !host.Contains('.')
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);

    /// <summary>Une adresse joignable depuis Internet : ni locale, ni privée, ni réservée.</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224
                || b[0] == 100 && b[1] is >= 64 and <= 127
                || b[0] == 169 && b[1] == 254
                || b[0] == 172 && b[1] is >= 16 and <= 31
                || b[0] == 192 && b[1] == 168
                || b[0] == 192 && b[1] == 0 && b[2] is 0 or 2
                || b[0] == 198 && b[1] is 18 or 19
                || b[0] == 198 && b[1] == 51 && b[2] == 100
                || b[0] == 203 && b[1] == 0 && b[2] == 113);
        }
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return false;
        var v6 = ip.GetAddressBytes();
        return !(ip.Equals(IPAddress.IPv6None) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast
            || (v6[0] & 0xFE) == 0xFC               // fc00::/7, adresses privées
            || v6[0] == 0x20 && v6[1] == 0x01 && v6[2] == 0x0D && v6[3] == 0xB8);   // 2001:db8::/32, documentation
    }
}

/// <summary>
/// La signature « Standard Webhooks » (standardwebhooks.com) : le destinataire vérifie que l'envoi vient de Kiwibi et
/// n'est pas rejoué. HMAC-SHA256 de « {id}.{secondes}.{corps} », en base64, précédé de « v1, ».
/// </summary>
public static class WebhookSignature
{
    public const string Prefix = "whsec_";

    /// <summary>Un nouveau secret, de 32 octets.</summary>
    public static string NewSecret() => Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string Sign(string secret, string id, long timestamp, string body)
    {
        var key = Convert.FromBase64String(secret.StartsWith(Prefix, StringComparison.Ordinal) ? secret[Prefix.Length..] : secret);
        var mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}"));
        return "v1," + Convert.ToBase64String(mac);
    }
}

/// <summary>Ce qu'une réponse veut dire pour la suite.</summary>
public enum WebhookOutcome { Delivered, Failed, SlowDown, Gone }

/// <summary>Les nouvelles tentatives, d'après les conseils de Standard Webhooks, dans les 24 heures.</summary>
public static class WebhookRetries
{
    public static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2), TimeSpan.FromHours(5), TimeSpan.FromHours(10),
    ];

    /// <summary>Sans aucun succès depuis ce temps, le webhook se met en pause.</summary>
    public static readonly TimeSpan PauseAfter = TimeSpan.FromHours(24);

    /// <summary>Le délai d'attente d'une réponse.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>Au-delà, l'envoi attend la minute suivante.</summary>
    public const int PerMinute = 60;

    /// <summary>Une redirection est un échec : il vaut mieux corriger l'adresse que la suivre.</summary>
    public static WebhookOutcome Read(int? status) => status switch
    {
        >= 200 and < 300 => WebhookOutcome.Delivered,
        410 => WebhookOutcome.Gone,
        429 or 502 or 504 => WebhookOutcome.SlowDown,
        _ => WebhookOutcome.Failed,
    };

    /// <summary>
    /// Quand refaire l'envoi après l'échec de la tentative n° <paramref name="attempt"/> (à partir de 1) ; null : abandon.
    /// Un peu de hasard (jusqu'à 10 %) évite que tous les envois en retard repartent ensemble.
    /// </summary>
    public static TimeSpan? Next(int attempt, TimeSpan? retryAfter, double random)
    {
        if (attempt < 1 || attempt > Delays.Length) return null;
        var delay = Delays[attempt - 1] * (1 + 0.1 * Math.Clamp(random, 0, 1));
        return retryAfter is { } asked && asked > delay ? (asked > PauseAfter ? PauseAfter : asked) : delay;
    }
}
