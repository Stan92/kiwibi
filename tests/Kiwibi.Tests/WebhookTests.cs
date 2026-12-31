using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Webhooks;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Webhooks;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Webhooks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les webhooks : Kiwibi appelle l'outil du client, signe, réessaie, et se met en pause s'il ne répond plus.</summary>
[Collection(nameof(CloudCollection))]
public class WebhookTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static string NewUrl() => $"https://hooks.example.com/{Guid.NewGuid():N}";

    private static WebhookSettings Settings(string url, Guid[]? places = null, string? token = null) =>
        new("Mon n8n", url, [WebhookKinds.DeviceEvent], places, null, null, null, null, token);

    private static Task<WebhookSecretView> CreateAsync(HttpClient user, WebhookSettings settings) =>
        ReadAsync<WebhookSecretView>(user.PostAsJsonAsync("/api/webhooks", settings, Json));

    /// <summary>L'envoyeur est réveillé par la sauvegarde ; on attend qu'il ait fini.</summary>
    private async Task<List<CloudFixture.HookService.Received>> ReceivedAsync(string url, int count)
    {
        for (var i = 0; i < 100 && cloud.Hooks.To(url).Count < count; i++) await Task.Delay(100);
        return cloud.Hooks.To(url);
    }

    private async Task<List<WebhookAttemptView>> AttemptsAsync(HttpClient user, Guid id, int count)
    {
        for (var i = 0; ; i++)
        {
            var page = await ReadAsync<Page<WebhookAttemptView>>(user.GetAsync($"/api/webhooks/{id}/attempts"));
            if (page.Items.Count >= count || i == 100) return page.Items;
            await Task.Delay(100);
        }
    }

    /// <summary>Refait les envois en attente tout de suite, sans attendre leur heure.</summary>
    private async Task RetryNowAsync(Guid id)
    {
        await cloud.QueryAsync(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.WebhookId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.DueAt, DateTimeOffset.UtcNow.AddSeconds(-1))));
        await cloud.Services.GetRequiredService<WebhookDispatcher>().RunAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Un_essai_part_signe_avec_le_jeton_et_se_lit_dans_le_journal()
    {
        var user = await cloud.NewUserAsync();
        var url = NewUrl();
        var created = await CreateAsync(user, Settings(url, token: "jeton-n8n"));
        Assert.StartsWith("whsec_", created.Secret);
        // Le secret et le jeton ne se relisent jamais.
        var listed = await user.GetStringAsync("/api/webhooks");
        Assert.DoesNotContain(created.Secret, listed);
        Assert.DoesNotContain("jeton-n8n", listed);

        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync($"/api/webhooks/{created.Id}/test", null));
        var sent = Assert.Single(await ReceivedAsync(url, 1));
        Assert.Equal("Bearer jeton-n8n", sent.Headers["authorization"]);
        var id = sent.Headers["webhook-id"];
        var timestamp = long.Parse(sent.Headers["webhook-timestamp"]);
        Assert.Equal(WebhookSignature.Sign(created.Secret, id, timestamp, sent.Body), sent.Headers["webhook-signature"]);

        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal(1, body.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(id, body.RootElement.GetProperty("id").GetString());
        Assert.Equal("test", body.RootElement.GetProperty("type").GetString());
        Assert.True(body.RootElement.GetProperty("account").TryGetProperty("name", out _));

        var attempt = Assert.Single(await AttemptsAsync(user, created.Id, 1));
        Assert.Equal((WebhookAttemptResult.Delivered, 200, 1), (attempt.Result, attempt.Status, attempt.Number));

        // Un nouveau secret : l'ancien ne signe plus.
        var renewed = await ReadAsync<WebhookSecretView>(user.PostAsync($"/api/webhooks/{created.Id}/secret", null));
        await user.PostAsync($"/api/webhooks/{created.Id}/test", null);
        var second = (await ReceivedAsync(url, 2))[1];
        Assert.Equal(WebhookSignature.Sign(renewed.Secret, second.Headers["webhook-id"], long.Parse(second.Headers["webhook-timestamp"]), second.Body),
            second.Headers["webhook-signature"]);
    }

    [Fact]
    public async Task Un_echec_est_refait_avec_le_meme_identifiant_puis_reussit()
    {
        var user = await cloud.NewUserAsync();
        var url = NewUrl();
        var hook = await CreateAsync(user, Settings(url));
        cloud.Hooks.Answer(url, HttpStatusCode.InternalServerError);
        await user.PostAsync($"/api/webhooks/{hook.Id}/test", null);
        await ReceivedAsync(url, 1);
        var first = Assert.Single(await AttemptsAsync(user, hook.Id, 1));
        Assert.Equal((WebhookAttemptResult.Retrying, 500), (first.Result, first.Status));
        var waiting = Assert.Single(await ReadAsync<List<WebhookView>>(user.GetAsync("/api/webhooks")));
        Assert.Equal(1, waiting.Waiting);
        Assert.NotNull(waiting.FailingSince);

        cloud.Hooks.Answer(url, HttpStatusCode.Accepted);
        await RetryNowAsync(hook.Id);
        var both = await ReceivedAsync(url, 2);
        Assert.Equal(both[0].Headers["webhook-id"], both[1].Headers["webhook-id"]);
        Assert.Equal(both[0].Body, both[1].Body);
        var view = Assert.Single(await ReadAsync<List<WebhookView>>(user.GetAsync("/api/webhooks")));
        Assert.Equal((0, (DateTimeOffset?)null), (view.Waiting, view.FailingSince));
        Assert.NotNull(view.LastSuccessAt);
        Assert.Equal(2, (await AttemptsAsync(user, hook.Id, 2))[0].Number);
    }

    [Fact]
    public async Task Une_adresse_qui_n_existe_plus_ou_24_heures_d_echecs_mettent_en_pause_et_previennent()
    {
        var email = $"webhooks-{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var gone = NewUrl();
        var hook = await CreateAsync(user, Settings(gone));
        cloud.Hooks.Answer(gone, HttpStatusCode.Gone);
        await user.PostAsync($"/api/webhooks/{hook.Id}/test", null);
        Assert.Equal(WebhookAttemptResult.Paused, Assert.Single(await AttemptsAsync(user, hook.Id, 1)).Result);
        var paused = Assert.Single(await ReadAsync<List<WebhookView>>(user.GetAsync("/api/webhooks")));
        Assert.Equal((WebhookState.Paused, WebhookPause.Gone), (paused.State, paused.PausedBecause));
        Assert.Equal("Webhook « Mon n8n » en pause", cloud.Mails.LastTo(email)?.Subject);
        // En pause, l'essai est refusé ; reprendre le rouvre.
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsync($"/api/webhooks/{hook.Id}/test", null));
        var resumed = await ReadAsync<WebhookView>(user.PostAsJsonAsync($"/api/webhooks/{hook.Id}/pause", new WebhookPauseRequest(false)));
        Assert.Equal(WebhookState.Active, resumed.State);

        // Toujours en échec depuis plus de 24 heures : pause.
        var failing = NewUrl();
        await user.PutAsJsonAsync($"/api/webhooks/{hook.Id}", Settings(failing), Json);
        cloud.Hooks.Answer(failing, HttpStatusCode.ServiceUnavailable);
        await cloud.QueryAsync(db => db.Webhooks.IgnoreQueryFilters().Where(w => w.Id == hook.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.FailingSince, DateTimeOffset.UtcNow.AddHours(-25))));
        await user.PostAsync($"/api/webhooks/{hook.Id}/test", null);
        await ReceivedAsync(failing, 1);
        for (var i = 0; i < 100; i++)
        {
            if ((await ReadAsync<List<WebhookView>>(user.GetAsync("/api/webhooks")))[0].PausedBecause == WebhookPause.Failing) break;
            await Task.Delay(100);
        }
        var stopped = Assert.Single(await ReadAsync<List<WebhookView>>(user.GetAsync("/api/webhooks")));
        Assert.Equal((WebhookState.Paused, WebhookPause.Failing, 0), (stopped.State, stopped.PausedBecause, stopped.Waiting));
    }

    [Fact]
    public async Task Les_adresses_privees_et_les_reglages_hors_regle_sont_refuses()
    {
        var user = await cloud.NewUserAsync();
        foreach (var url in new[] { "http://hooks.example.com/x", "https://localhost/x", "https://192.168.50.10/x", "https://kiwibi-postgres/x" })
            await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/webhooks", Settings(url), Json));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/webhooks",
            new WebhookSettings("Rien", NewUrl(), [], null, null, null, null, null, null), Json));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/webhooks",
            new WebhookSettings("Inconnu", NewUrl(), ["device.exploded"], null, null, null, null, null, null), Json));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/webhooks",
            Settings(NewUrl()) with { MeasureMinutes = 0 }, Json));

        for (var i = 0; i < Webhook.MaxPerAccount; i++) await CreateAsync(user, Settings(NewUrl()));
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsJsonAsync("/api/webhooks", Settings(NewUrl()), Json));
    }

    [Fact]
    public async Task Un_administrateur_ne_regle_que_les_webhooks_de_ses_lieux()
    {
        var boss = await cloud.NewUserAsync();
        var mine = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)));
        var other = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null)));
        var everything = await CreateAsync(boss, Settings(NewUrl()));
        var admin = await cloud.MemberAsync(boss, $"admin-{Guid.NewGuid():N}@example.com", MemberRole.Administrator, mine.Id);
        var user = await cloud.MemberAsync(boss, $"user-{Guid.NewGuid():N}@example.com", MemberRole.User, mine.Id);

        // Tout le compte, ou un lieu qui n'est pas le sien : refusé.
        await StatusAsync(HttpStatusCode.BadRequest, admin.PostAsJsonAsync("/api/webhooks", Settings(NewUrl()), Json));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PostAsJsonAsync("/api/webhooks", Settings(NewUrl(), [mine.Id, other.Id]), Json));
        var own = await CreateAsync(admin, Settings(NewUrl(), [mine.Id]));

        Assert.Equal(own.Id, Assert.Single(await ReadAsync<List<WebhookView>>(admin.GetAsync("/api/webhooks"))).Id);
        Assert.Equal(2, (await ReadAsync<List<WebhookView>>(boss.GetAsync("/api/webhooks"))).Count);
        await StatusAsync(HttpStatusCode.NotFound, admin.DeleteAsync($"/api/webhooks/{everything.Id}"));
        await StatusAsync(HttpStatusCode.Forbidden, user.GetAsync("/api/webhooks"));
    }

    [Fact]
    public void Un_webhook_ne_suit_que_ses_lieux_ses_appareils_et_ses_codes()
    {
        var place = Guid.NewGuid();
        var hook = new Webhook
        {
            Name = "x", Url = "https://x.example.com", Secret = [], PlaceIds = [place], EventCodes = ["motion"], Signals = ["temperature"],
        };
        var account = Guid.NewGuid();
        Assert.True(WebhookOutbox.Follows(hook, WebhookKinds.DeviceEvent, new WebhookSubject(account, place, "porte", "motion")));
        Assert.False(WebhookOutbox.Follows(hook, WebhookKinds.DeviceEvent, new WebhookSubject(account, place, "porte", "person")));
        Assert.False(WebhookOutbox.Follows(hook, WebhookKinds.DeviceEvent, new WebhookSubject(account, Guid.NewGuid(), "porte", "motion")));
        Assert.True(WebhookOutbox.Follows(hook, WebhookKinds.MeasureUpdated, new WebhookSubject(account, place, "porte", "temperature")));
        Assert.True(WebhookOutbox.Follows(hook, WebhookKinds.DeviceOnline, new WebhookSubject(account, place, "porte", null)));
        hook.DeviceIds = ["cuisine"];
        Assert.False(WebhookOutbox.Follows(hook, WebhookKinds.DeviceOnline, new WebhookSubject(account, place, "porte", null)));
    }

    [Fact]
    public async Task Une_adresse_privee_est_refusee_au_moment_de_se_connecter()
    {
        using var client = new HttpClient(WebhookClient.Handler());
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync("https://127.0.0.1:9/"));
        Assert.True(error is WebhookAddressRefused || error.InnerException is WebhookAddressRefused, error.ToString());
    }

    private static List<JsonElement> OfType(List<CloudFixture.HookService.Received> received, string type) =>
        [.. received.Select(r => JsonDocument.Parse(r.Body).RootElement).Where(b => b.GetProperty("type").GetString() == type)];

    private async Task<List<JsonElement>> UntilAsync(string url, string type, int count)
    {
        await CloudFixture.UntilAsync(() => Task.FromResult(OfType(cloud.Hooks.To(url), type).Count >= count), type);
        return OfType(cloud.Hooks.To(url), type);
    }

    [Fact]
    public async Task Les_evenements_les_mesures_et_les_alertes_partent_sans_le_confidentiel()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Entrée", null)));
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Porte", place.Id, null)));
        var url = NewUrl();
        await CreateAsync(user, new WebhookSettings("Home Assistant", url,
            [WebhookKinds.DeviceOnline, WebhookKinds.DeviceEvent, WebhookKinds.MeasureUpdated, WebhookKinds.AlertOpened],
            [place.Id], null, null, ["temperature"], 5, null));
        // Ce que la carte dit du mouvement reste confidentiel.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Closed, new[] { "motion" })));

        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        var online = Assert.Single(await UntilAsync(url, WebhookKinds.DeviceOnline, 1));
        Assert.Equal("Porte", online.GetProperty("device").GetProperty("name").GetString());
        Assert.Equal("Entrée", online.GetProperty("place").GetProperty("name").GetString());
        Assert.True(online.GetProperty("data").GetProperty("online").GetBoolean());

        await device.ReportAsync("motion", new() { ["zone"] = "couloir" });
        var motion = Assert.Single(await UntilAsync(url, WebhookKinds.DeviceEvent, 1));
        Assert.Equal("motion", motion.GetProperty("data").GetProperty("code").GetString());
        Assert.False(motion.GetProperty("data").TryGetProperty("data", out _));
        Assert.DoesNotContain("couloir", motion.GetRawText());

        // Deux mesures rapprochées : une seule part. L'humidité n'est pas suivie.
        await device.MeasureAsync(new() { ["temperature"] = 21.5, ["humidity"] = 40 });
        var measure = Assert.Single(await UntilAsync(url, WebhookKinds.MeasureUpdated, 1));
        Assert.Equal(21.5, measure.GetProperty("data").GetProperty("value").GetDouble());
        await device.MeasureAsync(new() { ["temperature"] = 22 });
        await CloudFixture.UntilAsync(async () => await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters()
            .CountAsync(m => m.DeviceId == access.DeviceId && m.Metric == "temperature")) == 2, "la seconde mesure");
        await cloud.Services.GetRequiredService<WebhookDispatcher>().RunAsync(CancellationToken.None);
        Assert.Single(OfType(cloud.Hooks.To(url), WebhookKinds.MeasureUpdated));

        // Une alerte qui s'ouvre.
        await user.PostAsJsonAsync("/api/alert-rules", new AlertRuleRequest("Mouvement", place.Id, null, AlertKind.Event, "motion", null, null, 0), Json);
        await device.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () =>
        {
            await cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            return OfType(cloud.Hooks.To(url), WebhookKinds.AlertOpened).Count == 1;
        }, "l'alerte");
        var alert = Assert.Single(OfType(cloud.Hooks.To(url), WebhookKinds.AlertOpened));
        Assert.Equal("Mouvement", alert.GetProperty("data").GetProperty("rule").GetProperty("name").GetString());
        Assert.Equal("event", alert.GetProperty("data").GetProperty("rule").GetProperty("kind").GetString());
    }
}
