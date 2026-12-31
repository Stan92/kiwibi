using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Kiwibi.Application.Live;

namespace Kiwibi.Application.Infrastructure.Live;

/// <summary>MediaMTX : les navigateurs y lisent la vidéo en WebRTC, et la demande lui arrive par WHEP (un simple envoi HTTP).</summary>
public sealed class MediaMtxServer(HttpClient http, ILogger<MediaMtxServer> logger) : IVideoServer
{
    public async Task<VideoAnswer?> OfferAsync(string path, string user, string key, string offer, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{path}/whep")
        {
            Content = new StringContent(offer, Encoding.UTF8, new MediaTypeHeaderValue("application/sdp")),
        };
        request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{key}")));
        try
        {
            using var response = await http.SendAsync(request, stop);
            if (response.StatusCode == HttpStatusCode.Created && response.Headers.Location is { } location)
                return new VideoAnswer(await response.Content.ReadAsStringAsync(stop), new Uri(request.RequestUri!, location).ToString());
            // 404 : la caméra n'envoie pas encore.
            if (response.StatusCode != HttpStatusCode.NotFound) logger.LogWarning("Le serveur vidéo refuse une lecture : {Status}", (int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            logger.LogWarning("Le serveur vidéo ne répond pas : {Reason}", e.Message);
        }
        return null;
    }

    public async Task CloseAsync(string session, CancellationToken stop)
    {
        try { using var _ = await http.DeleteAsync(session, stop); }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            // Il la fermera de lui-même à l'heure de fin qu'on lui a donnée.
            logger.LogWarning("Lecture pas fermée sur le serveur vidéo : {Reason}", e.Message);
        }
    }
}
