using Kiwibi.Core;
using System.Buffers;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Protocol;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class CloudTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    private static readonly Topics Topics = new(CloudFixture.Root);

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<DeviceView> DeviceAsync(HttpClient user, string id) =>
        ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));

    private static async Task<DeviceKeyView> NewDeviceAsync(HttpClient user)
    {
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        return await ReadAsync<DeviceKeyView>(
            user.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place.Id, null)));
    }

    private Task<int> CountAsync(string device) => cloud.QueryAsync(db =>
        db.Measurements.IgnoreQueryFilters().CountAsync(m => m.DeviceId == device));

    private Task<IMqttClient> RawAsync(DeviceKeyView access) => cloud.RawAsync(access);

    private static Task<MqttClientPublishResult> PublishAsync(IMqttClient client, DeviceKeyView access, string topic, string json) =>
        client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic)
            .WithPayload(MessageSeal.Close(DeviceKey.Secret(access.Key), topic, System.Text.Encoding.UTF8.GetBytes(json)))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());

    [Fact]
    public async Task Sans_connexion_rien_n_est_lisible()
    {
        var visitor = cloud.CreateClient();
        foreach (var url in new[] { "/api/devices", "/api/places", "/api/live", "/api/me", "/api/me/sessions" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Cinq_cents_mesures_de_suite_sur_la_meme_adresse_sont_toutes_gardees()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();

        for (var i = 0; i < 500; i++) await device.MeasureAsync(new() { ["light"] = i });

        await CloudFixture.UntilAsync(() => Task.FromResult(device.WaitingCount == 0), "les 500 accusés", 30);
        var values = await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters()
            .Where(m => m.DeviceId == access.DeviceId).Select(m => m.Value).ToListAsync());
        Assert.Equal(Enumerable.Range(0, 500).Select(i => (double)i), values.Order());
        Assert.Equal(499, Assert.Single((await DeviceAsync(user, access.DeviceId)).Latest).Value);

        var points = await ReadAsync<List<MeasurePoint>>(
            user.GetAsync($"/api/devices/{access.DeviceId}/measurements?metric=light&hours=1"));
        Assert.Equal((0, 499), (points.Min(p => p.Min), points.Max(p => p.Max)));

        // La première connexion reste celle du premier message ; la dernière suit.
        var seen = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .Select(d => new { d.FirstSeenAt, d.LastSeenAt }).SingleAsync());
        Assert.NotNull(seen.FirstSeenAt);
        Assert.True(seen.FirstSeenAt < seen.LastSeenAt);
    }

    [Theory]
    [InlineData("\"at\": \"2026-12-01T10:00:00Z\",")]
    [InlineData("")]   // carte sans heure : la date est celle de chaque réception
    public async Task Un_message_renvoye_ne_compte_qu_une_fois(string at)
    {
        var access = await NewDeviceAsync(await cloud.NewUserAsync());
        using var client = await RawAsync(access);
        var acks = 0;
        client.ApplicationMessageReceivedAsync += _ => { Interlocked.Increment(ref acks); return Task.CompletedTask; };
        await client.SubscribeAsync(Topics.Ack(access.DeviceId, "+"));

        var message = $$"""{ "id": "m1", {{at}} "values": { "temperature": 20, "humidity": 50 } }""";
        for (var i = 1; i <= 3; i++)
        {
            await PublishAsync(client, access, Topics.Telemetry(access.DeviceId), message);
            await CloudFixture.UntilAsync(() => Task.FromResult(acks == i), $"accusé {i}");
        }
        Assert.Equal(2, await CountAsync(access.DeviceId));   // une ligne par grandeur
    }

    [Fact]
    public async Task Une_mesure_invalide_est_refusee_et_n_est_pas_rangee()
    {
        var access = await NewDeviceAsync(await cloud.NewUserAsync());
        using var client = await RawAsync(access);
        var ack = new TaskCompletionSource<string>();
        client.ApplicationMessageReceivedAsync += args =>
        {
            ack.TrySetResult(System.Text.Encoding.UTF8.GetString(MessageSeal.Open(
                DeviceKey.Secret(access.Key), args.ApplicationMessage.Topic, args.ApplicationMessage.Payload.ToArray())!));
            return Task.CompletedTask;
        };
        await client.SubscribeAsync(Topics.Ack(access.DeviceId, "+"));

        await PublishAsync(client, access, Topics.Telemetry(access.DeviceId), """{ "id": "m1", "values": { "temperature": "chaud" } }""");

        Assert.Contains("rejected", await ack.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, await CountAsync(access.DeviceId));
    }

    [Fact]
    public async Task Un_message_en_clair_ou_d_une_autre_cle_n_est_pas_range()
    {
        var access = await NewDeviceAsync(await cloud.NewUserAsync());
        using var client = await RawAsync(access);
        var topic = Topics.Telemetry(access.DeviceId);
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic)
            .WithPayload("""{ "id": "m1", "values": { "temperature": 20 } }""").Build());
        await PublishAsync(client, access with { Key = DeviceKey.New() }, topic, """{ "id": "m2", "values": { "temperature": 20 } }""");
        await PublishAsync(client, access, topic, """{ "id": "m3", "values": { "temperature": 20 } }""");
        await CloudFixture.UntilAsync(async () => await CountAsync(access.DeviceId) > 0, "le seul message valable");
        Assert.Equal(1, await CountAsync(access.DeviceId));
        // Le secret gardé dans la base n'y est pas lisible.
        var stored = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().SingleAsync(d => d.Id == access.DeviceId));
        Assert.NotEqual(Convert.ToBase64String(DeviceKey.Secret(access.Key)), stored.ProtectedSecret);
    }

    [Fact]
    public async Task Mosquitto_limite_un_appareil_a_ses_propres_adresses()
    {
        var user = await cloud.NewUserAsync();
        var (first, second) = (await NewDeviceAsync(user), await NewDeviceAsync(user));
        using var client = await RawAsync(first);

        var denied = await PublishAsync(client, first, Topics.Telemetry(second.DeviceId), """{ "id": "m1", "values": { "x": 1 } }""");
        Assert.Equal(MqttClientPublishReasonCode.NotAuthorized, denied.ReasonCode);
        denied = await PublishAsync(client, first, Topics.Command(first.DeviceId, "1"), "{}");
        Assert.Equal(MqttClientPublishReasonCode.NotAuthorized, denied.ReasonCode);

        foreach (var filter in new[] { "#", Topics.Command(second.DeviceId, "+"), Topics.Telemetry("+"), "$CONTROL/#", "$SYS/#" })
        {
            var result = await client.SubscribeAsync(filter);
            Assert.True(Assert.Single(result.Items).ResultCode >= MqttClientSubscribeResultCode.UnspecifiedError, filter);
        }
    }

    [Fact]
    public async Task Une_carte_deliee_est_coupee_et_son_appareil_reste_jusqu_a_une_nouvelle_cle()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        var url = $"/api/devices/{access.DeviceId}";
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await user.GetFromJsonAsync<DeviceView>(url, Json))!.Online, "l'appareil en ligne");

        // Cet ordre n'appartient qu'à Kiwibi : personne ne l'envoie à la main.
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync($"{url}/commands", new CommandRequest(Order.Unlink, null))).StatusCode);
        // Sans le bon mot de passe, rien ne change.
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync($"{url}/unlink", new ConfirmRequest("Autre-mot-de-passe-9"))).StatusCode);
        Assert.True((await user.GetFromJsonAsync<DeviceView>(url, Json))!.Linked);

        (await user.PostAsJsonAsync($"{url}/unlink", new ConfirmRequest(CloudFixture.Password))).EnsureSuccessStatusCode();
        await CloudFixture.UntilAsync(() => Task.FromResult(!device.IsConnected), "la coupure de la carte déliée");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RawAsync(access));
        var unlinked = (await user.GetFromJsonAsync<DeviceView>(url, Json))!;
        Assert.False(unlinked.Linked);
        Assert.False(unlinked.Online);
        // La carte a été prévenue avant la coupure, et a répondu : elle a oublié son code.
        Assert.Equal(CommandStatus.Done, await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters()
            .Where(c => c.DeviceId == access.DeviceId && c.Type == Order.Unlink).Select(c => c.Status).SingleAsync()));

        // Une nouvelle clé la relie de nouveau ; l'ancienne reste refusée.
        var renewed = await ReadAsync<DeviceKeyView>(user.PostAsync($"{url}/key", null));
        using var client = await RawAsync(renewed);
        Assert.True((await user.GetFromJsonAsync<DeviceView>(url, Json))!.Linked);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RawAsync(access));
    }

    [Fact]
    public async Task Une_cle_remplacee_ou_un_appareil_supprime_n_a_plus_acces()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();

        var renewed = await ReadAsync<DeviceKeyView>(user.PostAsync($"/api/devices/{access.DeviceId}/key", null));
        await CloudFixture.UntilAsync(() => Task.FromResult(!device.IsConnected), "la coupure de l'ancienne clé");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RawAsync(access));
        using var client = await RawAsync(renewed);

        (await user.DeleteAsync($"/api/devices/{access.DeviceId}")).EnsureSuccessStatusCode();
        await CloudFixture.UntilAsync(() => Task.FromResult(!client.IsConnected), "la coupure de l'appareil supprimé");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RawAsync(renewed));
    }

    [Fact]
    public async Task Un_ordre_est_execute_et_l_etat_affiche_vient_de_la_carte()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).Online, "l'appareil en ligne");

        await ReadAsync<DeviceCommandView>(user.PostAsJsonAsync(
            $"/api/devices/{access.DeviceId}/commands", new CommandRequest("switch", new() { ["state"] = "on" })));

        await CloudFixture.UntilAsync(async () =>
            (await DeviceAsync(user, access.DeviceId)).State.GetValueOrDefault("switch") == "on", "la lampe allumée");
        await CloudFixture.UntilAsync(async () => await StatusAsync(user, access.DeviceId) == CommandStatus.Done, "la réponse");
    }

    [Fact]
    public async Task Un_redemarrage_n_a_lieu_qu_une_fois()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).Online, "l'appareil en ligne");

        await ReadAsync<DeviceCommandView>(user.PostAsJsonAsync(
            $"/api/devices/{access.DeviceId}/commands", new CommandRequest("reboot", null)));
        // Lu dans le journal : la carte n'est éteinte qu'un instant, et une machine lente ne la verrait pas hors ligne.
        Task<int> StopsAsync() => cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().CountAsync(e => e.DeviceId == access.DeviceId && e.Type == EventType.Offline));
        await CloudFixture.UntilAsync(async () => await StopsAsync() > 0, "l'arrêt");
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).Online, "le retour");
        await Task.Delay(1000);
        Assert.Equal(1, await StopsAsync());
        Assert.Equal(1, device.ExecutedCount);
        Assert.True(device.IsConnected);
    }

    [Fact]
    public async Task Hors_ligne_rien_n_est_accepte_et_ce_qui_attendait_part_au_retour_sauf_perime()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).Online, "l'appareil en ligne");
        await device.DisconnectAsync();
        await CloudFixture.UntilAsync(async () => !(await DeviceAsync(user, access.DeviceId)).Online, "l'appareil hors ligne");

        var url = $"/api/devices/{access.DeviceId}/commands";
        var refused = await user.PostAsJsonAsync(url, new CommandRequest("notify", new() { ["text"] = "Bonjour" }));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("hors ligne", await refused.Content.ReadAsStringAsync());
        Assert.Equal(0, (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync(url))).Total);

        // Ce qui reste en attente : ce que la carte n'a pas pu recevoir parce qu'elle disparaissait à cet instant.
        Task SetAsync(bool online) => cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, online)));
        await SetAsync(true);
        var lamp = await ReadAsync<DeviceCommandView>(
            user.PostAsJsonAsync(url, new CommandRequest("switch", new() { ["state"] = "on" })));
        Assert.Equal("Test", lamp.Author?.DisplayName);   // le nom de la personne connectée
        var message = await ReadAsync<DeviceCommandView>(
            user.PostAsJsonAsync(url, new CommandRequest("notify", new() { ["text"] = "Bonjour" })));
        await SetAsync(false);
        await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => c.DeviceId == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommandStatus.Pending)));
        await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => c.Id == lamp.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1))));

        await device.ConnectAsync();

        async Task<CommandStatus> Of(Guid id) =>
            (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync(url))).Items.Single(c => c.Id == id).Status;
        await CloudFixture.UntilAsync(async () => await Of(message.Id) == CommandStatus.Done, "le message affiché");
        await CloudFixture.UntilAsync(async () => await Of(lamp.Id) == CommandStatus.Expired, "l'ordre expiré");
        Assert.Equal(1, device.ExecutedCount);
    }

    [Fact]
    public async Task Un_compte_ne_voit_ni_ne_commande_les_appareils_d_un_autre()
    {
        var (owner, stranger) = (await cloud.NewUserAsync(), await cloud.NewUserAsync());
        var access = await NewDeviceAsync(owner);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 20 });
        await CloudFixture.UntilAsync(() => Task.FromResult(device.WaitingCount == 0), "la mesure");
        var place = (await DeviceAsync(owner, access.DeviceId)).PlaceId;
        var url = $"/api/devices/{access.DeviceId}";

        Assert.Empty((await ReadAsync<DeviceListView>(stranger.GetAsync("/api/devices"))).Page.Items);
        Assert.Empty(await ReadAsync<List<PlaceView>>(stranger.GetAsync("/api/places")));
        Assert.Empty((await ReadAsync<Page<DeviceCommandView>>(stranger.GetAsync($"{url}/commands"))).Items);
        Assert.Empty(await ReadAsync<List<MeasurePoint>>(stranger.GetAsync($"{url}/measurements?metric=temperature&hours=1")));
        Assert.NotEmpty(await ReadAsync<List<MeasurePoint>>(owner.GetAsync($"{url}/measurements?metric=temperature&hours=1")));

        var ownPlace = await ReadAsync<PlaceView>(stranger.PostAsJsonAsync("/api/places", new PlaceRequest("Chez lui", null)));
        foreach (var attempt in new[]
                 {
                     stranger.GetAsync(url), stranger.DeleteAsync(url), stranger.PostAsync($"{url}/key", null), stranger.PostAsJsonAsync($"{url}/unlink", new ConfirmRequest(CloudFixture.Password)),
                     stranger.PutAsJsonAsync(url, new DeviceRequest("Volé", ownPlace.Id, null)),
                     stranger.PostAsJsonAsync($"{url}/commands", new CommandRequest("reboot", null)),
                     stranger.PutAsJsonAsync($"/api/places/{place}", new PlaceRequest("Volé", null)),
                     stranger.DeleteAsync($"/api/places/{place}"),
                 })
            Assert.Equal(HttpStatusCode.NotFound, (await attempt).StatusCode);
        // Créer un appareil dans le lieu d'un autre.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await stranger.PostAsJsonAsync("/api/devices", new DeviceRequest("Intrus", place, null))).StatusCode);

        Assert.Equal("Salon", (await DeviceAsync(owner, access.DeviceId)).Name);
        Assert.True(device.IsConnected);
    }

    [Fact]
    public async Task Renommer_et_placer_un_appareil_garde_son_historique()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using (var device = cloud.Connectable(access))
        {
            await device.ConnectAsync();
            await device.MeasureAsync(new() { ["temperature"] = 20 });
            await CloudFixture.UntilAsync(() => Task.FromResult(device.WaitingCount == 0), "la mesure");
        }
        var other = await ReadAsync<PlaceView>(
            user.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", new Position(48.85, 2.35))));

        var url = $"/api/devices/{access.DeviceId}";
        (await user.PutAsJsonAsync(url, new DeviceRequest("Entrée", other.Id, new Position(48.86, 2.36)))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await user.PutAsJsonAsync(url, new DeviceRequest("Entrée", other.Id, new Position(95, 0)))).StatusCode);

        var renamed = await DeviceAsync(user, access.DeviceId);
        Assert.Equal(("Entrée", other.Id, new Position(48.86, 2.36)), (renamed.Name, renamed.PlaceId, renamed.Position));
        Assert.Equal(1, await CountAsync(access.DeviceId));
        Assert.Equal(HttpStatusCode.Conflict, (await user.DeleteAsync($"/api/places/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task Les_mesures_sont_decoupees_par_mois()
    {
        var parts = await cloud.QueryAsync(db => db.Database.SqlQuery<string>($"""
            SELECT inhrelid::regclass::text AS "Value" FROM pg_inherits WHERE inhparent = '"Measurements"'::regclass
            """).ToListAsync());
        Assert.True(parts.Count >= 5, string.Join(", ", parts));
        Assert.Contains(parts, p => p.Contains(DateTime.UtcNow.ToString("yyyyMM01")));
        var retention = await cloud.QueryAsync(db => db.Database.SqlQuery<string>(
            $"""SELECT retention AS "Value" FROM partman.part_config WHERE parent_table = 'public.Measurements'""").SingleAsync());
        Assert.Equal("24 months", retention);
    }

    [Fact]
    public async Task Les_evenements_sont_decoupes_par_mois_et_effaces_par_pg_partman()
    {
        var (kind, retention, keep) = await cloud.QueryAsync(async db =>
        {
            var table = await db.Database.SqlQuery<string>($"""SELECT relkind::text AS "Value" FROM pg_class WHERE relname = 'Events'""").SingleAsync();
            var kept = await db.Database.SqlQuery<string>(
                $"""SELECT retention || '|' || retention_keep_table::text AS "Value" FROM partman.part_config WHERE parent_table = 'public.Events'""").SingleAsync();
            return (table, kept.Split('|')[0], kept.Split('|')[1]);
        });
        Assert.Equal("p", kind);   // « partitioned »
        Assert.Equal("36 months", retention);
        Assert.Equal("false", keep);   // les mois périmés sont supprimés, pas seulement détachés
        // Plus aucune clé étrangère vers les événements : elle empêcherait pg_partman d'effacer un mois.
        Assert.Equal(0, await cloud.QueryAsync(db => db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM pg_constraint WHERE confrelid = '"Events"'::regclass""").SingleAsync()));
    }

    [Fact]
    public void Une_photo_part_avant_son_evenement()
    {
        var now = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddDays(-30), Cleaner.PhotoLimit(now, 30, null));
        Assert.Equal(now.AddDays(-30), Cleaner.PhotoLimit(now, 30, 12));
        Assert.Equal(now.AddMonths(-1), Cleaner.PhotoLimit(now, 90, 1));   // l'événement d'abord gardé moins longtemps
        Assert.Equal(now.AddMonths(-1), Cleaner.PhotoLimit(now, null, 1));
        Assert.Null(Cleaner.PhotoLimit(now, null, null));
    }

    private static async Task<CommandStatus> StatusAsync(HttpClient user, string device) =>
        (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{device}/commands"))).Items[0].Status;
}
