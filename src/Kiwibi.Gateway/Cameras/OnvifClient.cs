using System.Globalization;
using System.Net.Http.Headers;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Kiwibi.Core.Cameras;

namespace Kiwibi.Gateway.Cameras;

/// <summary>Un changement annoncé par la caméra : elle voit, ou ne voit plus.</summary>
public sealed record CameraSignal(Sighting Seen, bool Active);

/// <summary>
/// Écoute les événements d'une caméra par ONVIF, le langage commun des caméras du commerce : on s'abonne, puis on lui
/// demande sans cesse ce qui est nouveau. Écrit à la main : seuls quatre messages servent.
/// </summary>
public sealed class OnvifClient(HttpClient http, string address, int port, string user, string password)
{
    private const string Device = "http://www.onvif.org/ver10/device/wsdl", Events = "http://www.onvif.org/ver10/events/wsdl";
    private const string Security = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-";
    private const string Notifications = "http://docs.oasis-open.org/wsn/b-2";

    /// <summary>L'abonnement s'éteint seul au bout de ce temps : il faut en reprendre un avant.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RenewAfter = TimeSpan.FromMinutes(8);

    // L'heure de la caméra peut être fausse, et elle refuse un mot de passe daté d'une autre heure que la sienne.
    private TimeSpan _shift;

    /// <returns>L'adresse où lire les événements.</returns>
    public async Task<string> SubscribeAsync(CancellationToken stop)
    {
        var service = $"http://{address}:{port}/onvif/device_service";
        var clock = await CallAsync(service, $"{Device}/GetSystemDateAndTime", $"<GetSystemDateAndTime xmlns=\"{Device}\"/>", stop, signed: false);
        if (ReadClock(clock) is { } now) _shift = now - DateTimeOffset.UtcNow;
        var able = await CallAsync(service, $"{Device}/GetCapabilities", $"<GetCapabilities xmlns=\"{Device}\"><Category>All</Category></GetCapabilities>", stop);
        var events = Find(able, "Events")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "XAddr")?.Value.Trim()
            ?? throw new InvalidOperationException("la caméra n'annonce pas d'événements");
        var made = await CallAsync(events, $"{Events}/EventPortType/CreatePullPointSubscriptionRequest",
            $"<CreatePullPointSubscription xmlns=\"{Events}\"><InitialTerminationTime>{XmlConvert.ToString(Lifetime)}</InitialTerminationTime></CreatePullPointSubscription>", stop);
        return Find(made, "Address")?.Value.Trim() ?? throw new InvalidOperationException("abonnement refusé par la caméra");
    }

    /// <summary>Attend quelques secondes au plus qu'il se passe quelque chose.</summary>
    public async Task<IReadOnlyList<CameraSignal>> PullAsync(string subscription, CancellationToken stop) =>
        ReadSignals(await CallAsync(subscription, $"{Events}/PullPointSubscription/PullMessagesRequest",
            $"<PullMessages xmlns=\"{Events}\"><Timeout>PT5S</Timeout><MessageLimit>20</MessageLimit></PullMessages>", stop));

    /// <summary>Une caméra n'accepte que quelques abonnements à la fois : le rendre évite de les épuiser.</summary>
    public async Task UnsubscribeAsync(string subscription, CancellationToken stop)
    {
        try { await CallAsync(subscription, "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager/UnsubscribeRequest", $"<Unsubscribe xmlns=\"{Notifications}\"/>", stop); }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or OperationCanceledException or XmlException) { /* il s'éteindra seul */ }
    }

    /// <summary>Ce qui nous intéresse dans une réponse : mouvement et personne. Le reste (visage, animal…) est laissé de côté.</summary>
    public static IReadOnlyList<CameraSignal> ReadSignals(XElement answer)
    {
        var read = new List<CameraSignal>();
        foreach (var message in answer.Descendants().Where(e => e.Name.LocalName == "NotificationMessage"))
        {
            var topic = Find(message, "Topic")?.Value.Trim() ?? "";
            Sighting? seen = topic.EndsWith("/PeopleDetect", StringComparison.Ordinal) ? Sighting.Person
                : topic.EndsWith("CellMotionDetector/Motion", StringComparison.Ordinal) ? Sighting.Motion : null;
            var value = Find(message, "Data")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "SimpleItem"
                && e.Attribute("Name")?.Value is "State" or "IsMotion")?.Attribute("Value")?.Value;
            if (seen is { } one && value is not null) read.Add(new(one, value is "true" or "1"));
        }
        return read;
    }

    private static DateTimeOffset? ReadClock(XElement answer)
    {
        if (Find(answer, "UTCDateTime") is not { } clock) return null;
        int Part(string name) => int.TryParse(Find(clock, name)?.Value, CultureInfo.InvariantCulture, out var number) ? number : -1;
        try { return new DateTimeOffset(Part("Year"), Part("Month"), Part("Day"), Part("Hour"), Part("Minute"), Part("Second"), TimeSpan.Zero); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private async Task<XElement> CallAsync(string service, string action, string body, CancellationToken stop, bool signed = true)
    {
        // L'adresse que la caméra donne d'elle-même peut être fausse : on n'en garde que le chemin et le port.
        var named = new Uri(service);
        var url = new UriBuilder(named) { Host = address, Port = named.Port }.Uri;
        var envelope = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:a="http://www.w3.org/2005/08/addressing"><s:Header><a:Action s:mustUnderstand="1">{action}</a:Action><a:To s:mustUnderstand="1">{SecurityElement.Escape(service)}</a:To>{(signed ? Sign() : "")}</s:Header><s:Body>{body}</s:Body></s:Envelope>
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(envelope, Encoding.UTF8) };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"application/soap+xml; charset=utf-8; action=\"{action}\"");
        using var answer = await http.SendAsync(request, stop);
        var text = await answer.Content.ReadAsStringAsync(stop);
        if (answer.IsSuccessStatusCode) return XElement.Parse(text);
        string? reason = null;
        try { reason = Find(XElement.Parse(text), "Text")?.Value; }
        catch (XmlException) { /* pas du XML : le numéro suffit */ }
        throw new InvalidOperationException($"la caméra répond {(int)answer.StatusCode}{(reason is null ? "" : $" ({reason})")}");
    }

    /// <summary>Le mot de passe ne circule pas : seulement son empreinte, mêlée à l'heure et à un nombre tiré au hasard.</summary>
    private string Sign()
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        var created = (DateTimeOffset.UtcNow + _shift).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        // SHA-1 est imposé par la norme ONVIF.
        var digest = Convert.ToBase64String(SHA1.HashData([.. nonce, .. Encoding.UTF8.GetBytes(created + password)]));
        return $"<Security s:mustUnderstand=\"1\" xmlns=\"{Security}wssecurity-secext-1.0.xsd\"><UsernameToken><Username>{SecurityElement.Escape(user)}</Username>"
            + $"<Password Type=\"{Security}username-token-profile-1.0#PasswordDigest\">{digest}</Password>"
            + $"<Nonce EncodingType=\"{Security}soap-message-security-1.0#Base64Binary\">{Convert.ToBase64String(nonce)}</Nonce>"
            + $"<Created xmlns=\"{Security}wssecurity-utility-1.0.xsd\">{created}</Created></UsernameToken></Security>";
    }

    private static XElement? Find(XElement root, string name) => root.Descendants().FirstOrDefault(e => e.Name.LocalName == name);
}
