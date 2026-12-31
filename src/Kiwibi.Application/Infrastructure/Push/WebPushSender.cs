using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Push;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Infrastructure.Push;

/// <summary>
/// La paire de clés par laquelle les services de notification reconnaissent ce serveur (« VAPID »). Créée au
/// premier besoin et gardée dans la base, la clé privée chiffrée. La perdre oblige chacun à réactiver ses notifications.
/// </summary>
public sealed class PushKeys(KiwibiDbContext db, IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("Kiwibi.Push");

    public async Task<(string Public, string Private)> GetAsync(CancellationToken stop)
    {
        if (await ReadAsync(stop) is { } known) return known;
        using var pair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parts = pair.ExportParameters(true);
        var open = WebEncoders.Base64UrlEncode([4, .. parts.Q.X!, .. parts.Q.Y!]);
        db.PushKeys.Add(new Domain.PushKey { PublicKey = open, PrivateKey = _protector.Protect(parts.D!) });
        try { await db.SaveChangesAsync(stop); }
        catch (DbUpdateException)
        {
            // Un autre vient de la créer au même instant : c'est la sienne qui sert.
            db.ChangeTracker.Clear();
        }
        return await ReadAsync(stop) ?? throw new InvalidOperationException("La clé des notifications est illisible.");
    }

    private async Task<(string, string)?> ReadAsync(CancellationToken stop)
    {
        if (await db.PushKeys.AsNoTracking().SingleOrDefaultAsync(stop) is not { } key) return null;
        try { return (key.PublicKey, WebEncoders.Base64UrlEncode(_protector.Unprotect(key.PrivateKey))); }
        catch (CryptographicException)
        {
            // Chiffrée par des clés qui n'existent plus : on repart d'une nouvelle paire, les abonnements avec.
            await db.PushSubscriptions.ExecuteDeleteAsync(stop);
            await db.PushKeys.ExecuteDeleteAsync(stop);
            return null;
        }
    }
}

/// <param name="Subject">Qui joindre en cas d'abus : les services de notification demandent une adresse.</param>
public sealed record PushSettings(string Subject);

/// <summary>Le protocole Web Push : le message est chiffré pour le navigateur, le service qui le porte ne le lit pas.</summary>
public sealed class WebPushSender(
    KiwibiDbContext db, PushKeys keys, PushSettings settings, IHttpClientFactory clients, TimeProvider clock,
    ILogger<WebPushSender> logger) : IPushSender
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<string> PublicKeyAsync(CancellationToken stop) => (await keys.GetAsync(stop)).Public;

    public async Task<int> SendAsync(Guid userId, PushNote note, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var subscriptions = await db.PushSubscriptions
            .Where(s => s.UserId == userId && db.Sessions.Any(x => x.Id == s.SessionId && x.RevokedAt == null && x.ExpiresAt > now))
            .ToListAsync(stop);
        if (subscriptions.Count == 0) return 0;
        var (open, secret) = await keys.GetAsync(stop);
        var identity = new VapidAuthentication(open, secret) { Subject = settings.Subject };
        var client = new PushServiceClient(clients.CreateClient(nameof(WebPushSender)));
        // La forme qu'attend le programme de fond d'Angular : il affiche la notification et ouvre la page au toucher.
        var message = new PushMessage(JsonSerializer.Serialize(new
        {
            notification = new
            {
                note.Title, note.Body, note.Tag, Icon = "/icons/icon-192.png", Badge = "/icons/badge.png",
                Data = new { OnActionClick = new { Default = new { Operation = "navigateLastFocusedOrOpen", note.Url } } },
            },
        }, Json)) { TimeToLive = 24 * 3600, Urgency = PushMessageUrgency.High };

        var reached = 0;
        foreach (var subscription in subscriptions)
        {
            var target = new Lib.Net.Http.WebPush.PushSubscription { Endpoint = subscription.Endpoint };
            target.SetKey(PushEncryptionKeyName.P256DH, subscription.P256dh);
            target.SetKey(PushEncryptionKeyName.Auth, subscription.Auth);
            try
            {
                await client.RequestPushMessageDeliveryAsync(target, message, identity, stop);
                reached++;
            }
            catch (PushServiceClientException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                db.PushSubscriptions.Remove(subscription);   // le navigateur s'est désabonné
            }
            catch (Exception e) when (e is PushServiceClientException or HttpRequestException or FormatException or CryptographicException or ArgumentException)
            {
                // L'adresse complète vaut un secret : seul le service est noté.
                logger.LogWarning("Notification non remise par {Service} : {Reason}", new Uri(subscription.Endpoint).Host, e.Message);
            }
        }
        await db.SaveChangesAsync(stop);
        return reached;
    }
}
