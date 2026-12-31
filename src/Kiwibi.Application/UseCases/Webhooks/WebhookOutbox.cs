using Microsoft.Extensions.Configuration;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Webhooks;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Webhooks;

/// <summary>Le compte, tel qu'un envoi le nomme.</summary>
public sealed record WebhookAccountPart(Guid Id, string Name);
public sealed record WebhookPlacePart(Guid Id, string Name);
public sealed record WebhookDevicePart(string Id, string Name, string? Category);

/// <summary>De qui parle un envoi.</summary>
public sealed record WebhookParts(WebhookAccountPart Account, WebhookPlacePart? Place, WebhookDevicePart? Device);

/// <summary>
/// Ce que reçoit l'outil du client. La forme est stable : un changement qui casserait un automatisme passe par une
/// nouvelle <see cref="Version"/>. Les codes sont en anglais, les noms dans la langue du compte.
/// </summary>
/// <param name="Id">Le même que l'en-tête <c>webhook-id</c>, et le même à chaque nouvelle tentative : il écarte les doublons.</param>
/// <param name="Url">La page de Kiwibi où aller voir.</param>
public sealed record WebhookEnvelope(
    int Version, Guid Id, string Type, DateTimeOffset At, WebhookAccountPart Account, WebhookPlacePart? Place, WebhookDevicePart? Device,
    object? Data, string? Url)
{
    public const int Current = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Write() => JsonSerializer.Serialize(this, Json);
}

/// <summary>Ce qui vient d'arriver, de quoi choisir les webhooks concernés.</summary>
/// <param name="Code">Le code de l'événement, ou de la mesure.</param>
public sealed record WebhookSubject(Guid Account, Guid? Place, string? Device, string? Code);

/// <summary>
/// Dépose les envois dans la même transaction que ce qui les cause : rien ne part si la sauvegarde échoue, et rien ne se
/// perd si le serveur s'arrête avant l'envoi. L'appelant enregistre ; l'envoyeur est réveillé ensuite.
/// </summary>
public sealed class WebhookOutbox(KiwibiDbContext db, IConfiguration configuration, TimeProvider clock)
{
    /// <summary>Le bouton « Envoyer un essai » : un envoi à ce webhook seul, même s'il ne suit pas cette sorte.</summary>
    public async Task AddTestAsync(Webhook hook, CancellationToken stop)
    {
        var name = await db.Accounts.IgnoreQueryFilters().Where(a => a.Id == hook.AccountId).Select(a => a.Name).SingleAsync(stop);
        Add(hook.Id, WebhookKinds.Test, new WebhookParts(new WebhookAccountPart(hook.AccountId, name), null, null), new { message = "Kiwibi test" });
    }

    public static bool Follows(Webhook hook, string kind, WebhookSubject subject) =>
        (hook.PlaceIds.Length == 0 || subject.Place is { } place && hook.PlaceIds.Contains(place))
        && (hook.DeviceIds.Length == 0 || subject.Device is { } device && hook.DeviceIds.Contains(device))
        && kind switch
        {
            WebhookKinds.DeviceEvent => hook.EventCodes.Length == 0 || hook.EventCodes.Contains(subject.Code),
            WebhookKinds.MeasureUpdated => hook.Signals.Length == 0 || hook.Signals.Contains(subject.Code),
            _ => true,
        };

    /// <summary>Un envoi à ce webhook ; l'appelant enregistre.</summary>
    public void Add(Guid hook, string kind, WebhookParts parts, object? data)
    {
        var now = clock.GetUtcNow();
        var delivery = new WebhookDelivery { WebhookId = hook, Kind = kind, Body = "", CreatedAt = now, DueAt = now };
        var page = parts.Device is { } device ? $"devices/{Uri.EscapeDataString(device.Id)}" : "";
        delivery.Body = new WebhookEnvelope(WebhookEnvelope.Current, delivery.Id, kind, now, parts.Account, parts.Place, parts.Device, data,
            configuration["Kiwibi:PublicUrl"] is { Length: > 0 } site ? new Uri(new Uri(site), page).AbsoluteUri : null).Write();
        db.WebhookDeliveries.Add(delivery);
    }
}
