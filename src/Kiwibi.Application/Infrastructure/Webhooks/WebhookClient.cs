using System.Net;
using System.Net.Sockets;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Core.Webhooks;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Application.Infrastructure.Webhooks;

/// <summary>Les secrets et les jetons des webhooks : illisibles, le secret est à renouveler.</summary>
public sealed class WebhookSafe(IDataProtectionProvider protection) : SecretBox(protection, "Kiwibi.Webhooks.Secrets");

/// <summary>Refusée à la connexion : le nom mène à une adresse privée.</summary>
public sealed class WebhookAddressRefused(string host) : HttpRequestException($"Adresse refusée pour {host}");

/// <summary>
/// Le client HTTP des webhooks. L'adresse IP est vérifiée au moment de se connecter, pas seulement à l'enregistrement :
/// un nom peut changer d'adresse entre-temps. Ni redirection, ni proxy, ni cookies.
/// </summary>
public static class WebhookClient
{
    public const string Name = "Webhooks";

    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = async (context, stop) =>
        {
            var host = context.DnsEndPoint.Host;
            var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, stop);
            if (addresses.Length == 0 || !addresses.All(WebhookAddress.IsPublic)) throw new WebhookAddressRefused(host);
            var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(addresses[0], context.DnsEndPoint.Port), stop);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };
}
