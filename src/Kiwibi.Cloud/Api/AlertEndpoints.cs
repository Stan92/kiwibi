using Kiwibi.Application.Push;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Notifications;
using Kiwibi.Application.Bulletins;
using Kiwibi.Application.Readings;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Modes;

namespace Kiwibi.Cloud.Api;

public sealed record AlertRuleRequest(
    string? Name, Guid? PlaceId, string? DeviceId, AlertKind Kind, string? Signal, Comparison? Comparison,
    double? Threshold, int Minutes, bool Enabled = true, string? State = null, string? Element = null, Guid? RoomId = null, bool Urgent = false,
    SilenceRequest? Silence = null, HouseMode[]? Modes = null)
{
    public SaveAlertRule ToCommand(Guid? id) =>
        new(id, Name, PlaceId, DeviceId, Kind, Signal, Comparison, Threshold, Minutes, Enabled, State, Element, RoomId, Urgent, Silence, Modes);
}

/// <param name="Until">La fin de l'absence ; null : la surveillance reprend.</param>
public sealed record AwayRequest(DateTimeOffset? Until);

/// <summary>Les alertes, leurs règles, et la façon dont chacun veut être prévenu.</summary>
public static class AlertEndpoints
{
    public static void MapAlerts(this IEndpointRouteBuilder api)
    {
        api.MapGet("/alerts", (
            IQueryHandler<ListAlerts, Page<AlertView>> handler, CancellationToken stop, bool open = false, int page = 1) =>
            handler.HandleAsync(new ListAlerts(open, page, Grouped: true), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/alerts/open", (IQueryHandler<CountOpenAlerts, int> handler, CancellationToken stop) =>
            handler.HandleAsync(new CountOpenAlerts(), stop)).ForAssistance(AssistanceUse.Read);

        api.MapGet("/alert-rules", (
            IQueryHandler<ListAlertRules, List<AlertRuleView>> handler, CancellationToken stop, string? device = null) =>
            handler.HandleAsync(new ListAlertRules(device), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/alert-rules/changes", (
            IQueryHandler<GetRecentChanges, RecentChangesView?> handler, CancellationToken stop, string signal, bool rises, int minutes,
            double? threshold = null, string? device = null, Guid? place = null, Guid? room = null) =>
            handler.HandleAsync(new GetRecentChanges(device, place, room, signal, rises ? Comparison.Above : Comparison.Below, minutes, threshold), stop)).ForAssistance(AssistanceUse.Read);
        // Ce qui peut donner un signe à cet endroit, et ce que la règle « aucun signe » aurait fait ces deux dernières semaines.
        api.MapGet("/alert-rules/signs", (
            IQueryHandler<ListSigns, List<SignView>> handler, CancellationToken stop, string? device = null, Guid? place = null, Guid? room = null) =>
            handler.HandleAsync(new ListSigns(device, place, room), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/alert-rules/silences", (
            GetPastSilences r, IQueryHandler<GetPastSilences, PastSilencesView?> handler, CancellationToken stop) =>
            handler.HandleAsync(r with { Signs = r.Signs ?? [] }, stop)).ForAssistance(AssistanceUse.Read);
        api.MapPut("/alert-rules/{id:guid}/away", async (
            Guid id, AwayRequest r, ICommandHandler<SetAway, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetAway(id, r.Until), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Absence notée sur une règle d'alerte");
        api.MapPost("/alert-rules", async (
            AlertRuleRequest r, ICommandHandler<SaveAlertRule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.ToCommand(null), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Règle d'alerte ajoutée");
        api.MapPut("/alert-rules/{id:guid}", async (
            Guid id, AlertRuleRequest r, ICommandHandler<SaveAlertRule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.ToCommand(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Règle d'alerte modifiée");
        api.MapDelete("/alert-rules/{id:guid}", async (
            Guid id, ICommandHandler<DeleteAlertRule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteAlertRule(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Règle d'alerte mise à la corbeille");

        api.MapGet("/me/alerts", (IQueryHandler<GetAlertPreference, AlertPreferenceView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetAlertPreference(), stop));
        api.MapPut("/me/alerts", async (
            SetAlertPreference r, ICommandHandler<SetAlertPreference, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());

        api.MapGet("/me/notifications", (IQueryHandler<GetNotificationChoices, NotificationChoicesView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetNotificationChoices(), stop));
        api.MapPut("/me/notifications/{topic}", async (
            string topic, NotificationChoiceRequest r, ICommandHandler<SetNotificationChoice, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetNotificationChoice(topic, r.Email, r.Push), stop)).ToHttp());

        api.MapGet("/me/bulletin", (IQueryHandler<GetBulletin, BulletinView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetBulletin(), stop));
        api.MapPut("/me/bulletin", async (SetBulletin r, ICommandHandler<SetBulletin, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/me/bulletin/sample", async (
            SendBulletinSample r, ICommandHandler<SendBulletinSample, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());

        api.MapGet("/account/logo", (IQueryHandler<GetLogo, LogoView> handler, CancellationToken stop) => handler.HandleAsync(new GetLogo(), stop));
        api.MapGet("/account/logo/image", async (IQueryHandler<GetLogoImage, byte[]?> handler, HttpResponse response, CancellationToken stop) =>
        {
            if (await handler.HandleAsync(new GetLogoImage(), stop) is not { } image) return Results.NotFound();
            response.Headers.CacheControl = "private, no-store";
            return Results.Bytes(image, "image/png");
        });
        api.MapPut("/account/logo", async (Stream body, ICommandHandler<SetLogo, Done> handler, CancellationToken stop) =>
        {
            using var image = new MemoryStream();
            await body.CopyToAsync(image, stop);
            return (await handler.HandleAsync(new SetLogo(image.ToArray()), stop)).ToHttp();
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(SetLogo.MaxBytes));
        api.MapDelete("/account/logo", async (ICommandHandler<SetLogo, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetLogo(null), stop)).ToHttp());
        api.MapGet("/me/readings", (IQueryHandler<GetReadingMails, ReadingMailsView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetReadingMails(), stop));
        api.MapPut("/me/readings", async (SetReadingMails r, ICommandHandler<SetReadingMails, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/me/readings/sample", async (
            SendReadingSample r, ICommandHandler<SendReadingSample, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/me/readings/file", async (
            DownloadReadings r, ICommandHandler<DownloadReadings, MeasureFile> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(r, stop);
            return result.Value is { } file ? Results.Stream(output => file.WriteAsync(output, stop), file.ContentType, file.Name) : result.ToHttp();
        });

        // Les notifications sur cet appareil. L'adresse d'abonnement voyage dans le corps, jamais dans l'adresse de la demande.
        api.MapGet("/me/push", (IQueryHandler<GetPushKey, PushKeyView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetPushKey(), stop));
        api.MapPut("/me/push", async (
            PushRequest r, ICommandHandler<SubscribeToPush, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SubscribeToPush(r.Endpoint, r.P256dh, r.Auth), stop)).ToHttp());
        api.MapPost("/me/push/forget", async (
            PushRequest r, ICommandHandler<UnsubscribeFromPush, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UnsubscribeFromPush(r.Endpoint), stop)).ToHttp());
        api.MapPost("/me/push/test", async (ICommandHandler<TestPush, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new TestPush(), stop)).ToHttp());
    }
}

/// <summary>Le lien « Ne plus recevoir ces e-mails » : ouvert à tous, le jeton suffit.</summary>
public static class UnsubscribeEndpoints
{
    // Le jeton est dans l'adresse : c'est celle que les messageries appellent d'elles-mêmes (RFC 8058). Rien de ce qui
    // suit « ? » n'est écrit dans les journaux de Kiwibi. La page passe par la même adresse.
    public static void MapUnsubscribe(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/unsubscribe").RequireRateLimiting(Kiwibi.Application.Web.Protection.Entry);
        group.MapPost("", async (ICommandHandler<Unsubscribe, UnsubscribedView> handler, CancellationToken stop, string? token = null) =>
            (await handler.HandleAsync(new Unsubscribe(token), stop)).ToHttp());
        group.MapPost("/undo", async (ICommandHandler<Resubscribe, UnsubscribedView> handler, CancellationToken stop, string? token = null) =>
            (await handler.HandleAsync(new Resubscribe(token), stop)).ToHttp());
    }
}

public sealed record PushRequest(string? Endpoint, string? P256dh = null, string? Auth = null);

public sealed record NotificationChoiceRequest(bool Email, bool Push);
