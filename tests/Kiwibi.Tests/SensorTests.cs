using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Sensors;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Sensors;
using Kiwibi.Intake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>Un capteur du commerce, de son accès à ses messages bruts : vraie porte, vraie base, et le rôle limité de la porte.</summary>
[Collection(nameof(CloudCollection))]
public sealed class SensorTests(CloudFixture cloud) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    private static readonly SslStreamCertificateContext Certificate = SslStreamCertificateContext.Create(NewCertificate(), null);

    private readonly CancellationTokenSource _stop = new();
    private readonly List<IMqttClient> _clients = [];
    private NpgsqlDataSource _database = null!;
    private SensorDoor _door = null!;
    private Task _watching = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _database = NpgsqlDataSource.Create($"{CloudFixture.Connection("kiwibi_intake")};Password={cloud.IntakeRolePassword}");
        var desk = new SensorDesk(_database);
        _door = new SensorDoor(new DoorSettings { Listen = new IPEndPoint(IPAddress.Loopback, 0) }, () => Certificate, desk, desk, NullLogger<SensorDoor>.Instance);
        _door.Start();
        _watching = new AccessWatcher(_database, desk, _door, NullLogger<AccessWatcher>.Instance).RunAsync(_stop.Token);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) client.Dispose();
        await _stop.CancelAsync();
        await _watching;
        await _door.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Un_capteur_envoie_et_ses_messages_attendent_d_etre_qualifies()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Réserve du haut");
        Assert.StartsWith("reserve-du-haut-", access.UserName);
        Assert.Equal(("capteurs.kiwibi.example", 8884, SensorCredentials.PasswordLength), (access.Host, access.Port, access.Password.Length));

        var waiting = Assert.Single((await DeskAsync(user)).Sensors);
        Assert.Equal((0, null), (waiting.Messages, waiting.LastMessageAt));

        var client = await ConnectAsync(access);
        await SendAsync(client, "usine/reserve/etat", """{"temp":21.4,"nom":"été"}""");
        await SendAsync(client, "usine/reserve/porte", "open");
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("brut").WithPayload([0x08, 0x5C, 0xFF])
            .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce).Build());

        var heard = Assert.Single((await DeskAsync(user)).Sensors);
        Assert.Equal((3, false, false), (heard.Messages, heard.Full, heard.Unused));
        var messages = await MessagesAsync(user, access.Id);
        Assert.Equal([RawForm.Binary, RawForm.Text, RawForm.Json], messages.Items.Select(m => m.Form));
        Assert.Equal(("08 5C FF", "open"), (messages.Items[0].Text, messages.Items[1].Text));
        Assert.Contains("\"nom\": \"été\"", messages.Items[2].Text);
        Assert.All(messages.Items, m => Assert.Equal(("shelly", false), (m.Client, m.Pasted)));

        // Ce n'est pas encore un appareil : ni la liste, ni l'accueil ne le connaissent.
        Assert.Equal(0, (await user.GetFromJsonAsync<DeviceListView>("/api/devices", Json))!.Page.Total);
        Assert.DoesNotContain("Réserve du haut", await user.GetStringAsync("/api/dashboard"));
        Assert.DoesNotContain(access.Password, string.Join('\n', cloud.Logs));
    }

    [Fact]
    public async Task Suspendre_changer_ou_supprimer_un_acces_coupe_sa_liaison()
    {
        var (user, place) = await NewPlaceAsync();
        var (access, other) = (await CreateAsync(user, place, "A"), await CreateAsync(user, place, "B"));
        var (client, neighbour) = (await ConnectAsync(access), await ConnectAsync(other));

        await DoneAsync(user.PostAsJsonAsync($"/api/sensors/{access.Id}/suspend", new SensorSuspendRequest(true)));
        await GoneAsync(client);
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, await TryAsync(access));
        await DoneAsync(user.PostAsJsonAsync($"/api/sensors/{access.Id}/suspend", new SensorSuspendRequest(false)));
        client = await ConnectAsync(access);

        var renewed = await ReadAsync<SensorAccessView>(user.PostAsync($"/api/sensors/{access.Id}/password", null));
        await GoneAsync(client);
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, await TryAsync(access));
        client = await ConnectAsync(renewed);

        await DoneAsync(user.DeleteAsync($"/api/sensors/{access.Id}"));
        await GoneAsync(client);
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, await TryAsync(renewed));
        Assert.True(neighbour.IsConnected);
        Assert.Equal(["B"], (await DeskAsync(user)).Sensors.Select(s => s.Name));
    }

    [Fact]
    public async Task Un_compte_suspendu_n_envoie_plus_rien()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "A");
        var client = await ConnectAsync(access);
        await cloud.QueryAsync(db => db.Accounts.Where(a => db.Sensors.IgnoreQueryFilters().Any(s => s.Id == access.Id && s.AccountId == a.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SuspendedAt, DateTimeOffset.UtcNow)));

        // Même si la porte n'en a pas été prévenue, la base refuse le message.
        await Assert.ThrowsAnyAsync<Exception>(() => SendAsync(client, "x", "1"));
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, await TryAsync(access));
    }

    [Fact]
    public async Task Chacun_ne_voit_que_les_capteurs_des_lieux_qu_il_gere()
    {
        var (owner, place) = await NewPlaceAsync();
        var elsewhere = await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Ailleurs", null)));
        var access = await CreateAsync(owner, place, "A");
        var manager = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, elsewhere.Id);
        var member = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        var (stranger, _) = await NewPlaceAsync();

        Assert.Empty((await DeskAsync(manager)).Sensors);
        Assert.Empty((await DeskAsync(stranger)).Sensors);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/sensors")).StatusCode);
        foreach (var other in new[] { manager, stranger, member })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/sensors/{access.Id}/messages")).StatusCode);
            var expected = other == member ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound;
            Assert.Equal(expected, (await other.PostAsync($"/api/sensors/{access.Id}/password", null)).StatusCode);
            Assert.Equal(expected, (await other.DeleteAsync($"/api/sensors/{access.Id}")).StatusCode);
        }
        // Un administrateur n'ajoute que dans ses lieux.
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/sensors", new SensorRequest("B", place))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await cloud.AssistanceAsync(owner)).GetAsync("/api/sensors")).StatusCode);
    }

    [Fact]
    public async Task Un_exemple_colle_se_lit_sans_capteur()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Modèle");
        await DoneAsync(user.PostAsJsonAsync($"/api/sensors/{access.Id}/examples", new SensorExampleRequest("a/b", """ {"t":1} """)));

        var view = Assert.Single((await DeskAsync(user)).Sensors);
        Assert.Equal((0, 1, null), (view.Messages, view.Examples, view.LastMessageAt));
        var message = Assert.Single((await MessagesAsync(user, access.Id)).Items);
        Assert.Equal((true, RawForm.Json, "a/b"), (message.Pasted, message.Form, message.Topic));

        foreach (var text in new[] { "", "a\0b", new string('1', 16 * 1024 + 1) })
            Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync($"/api/sensors/{access.Id}/examples", new SensorExampleRequest("", text))).StatusCode);
    }

    [Fact]
    public async Task Un_lieu_qui_a_des_capteurs_reste_et_leur_nombre_est_limite()
    {
        var (user, place) = await NewPlaceAsync();
        for (var i = 0; i < 5; i++) await CreateAsync(user, place, $"C{i}");
        Assert.Equal(HttpStatusCode.Conflict, (await user.PostAsJsonAsync("/api/sensors", new SensorRequest("De trop", place))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await user.DeleteAsync($"/api/places/{place}")).StatusCode);

        var first = (await DeskAsync(user)).Sensors[0];
        await DoneAsync(user.PutAsJsonAsync($"/api/sensors/{first.Id}", new SensorRequest("Nouveau nom", place)));
        var renamed = Assert.Single((await DeskAsync(user)).Sensors, s => s.Id == first.Id);
        Assert.Equal(("Nouveau nom", first.UserName), (renamed.Name, renamed.UserName));
    }

    [Fact]
    public async Task Un_capteur_bavard_ne_remplit_pas_la_base()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Bavard");
        var today = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddMinutes(1);
        // 16 Ko à la fois : la place d'une journée (2 Mo) est prise au 128e.
        for (var i = 0; i < 130; i++) Assert.True(await KeepAsync(access.Id, today, new byte[16 * 1024]));
        var view = Assert.Single((await DeskAsync(user)).Sensors);
        Assert.Equal((130, true), (view.Messages, view.Full));
        Assert.Equal(128, (await MessagesAsync(user, access.Id)).Total);

        // Le lendemain, il a de nouveau de la place.
        Assert.True(await KeepAsync(access.Id, today.AddDays(1), [1]));
        Assert.Equal(129, (await MessagesAsync(user, access.Id)).Total);
    }

    [Fact]
    public async Task Trop_bavard_un_capteur_en_service_garde_un_message_par_minute()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Compteur");
        var now = DateTimeOffset.UtcNow;
        var start = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddMinutes(1);
        Assert.True(await KeepAsync(access.Id, start, "4"u8.ToArray()));
        await QualifyAsync(user, access.Id, new ValueRule("x", "", ValueUse.Measure, "temperature", "Température", "°C"));
        await cloud.QueryAsync(db => db.Sensors.IgnoreQueryFilters().Where(s => s.Id == access.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.KeptCount, 20_000)));

        // Trois minutes, un message toutes les dix secondes : le premier de chaque minute reste.
        for (var i = 0; i < 18; i++) Assert.True(await KeepAsync(access.Id, start.AddMinutes(1).AddSeconds(10 * i), System.Text.Encoding.UTF8.GetBytes($"{5 + i}")));
        // Une autre adresse a sa propre place, mais pas une infinité d'adresses.
        for (var i = 0; i < 30; i++) Assert.True(await KeepAsync(access.Id, start.AddMinutes(2), "1"u8.ToArray(), $"autre/{i}"));
        Assert.Equal(1 + 3 + 19, (await MessagesAsync(user, access.Id)).Total);
        Assert.Equal(15 + 11, await cloud.QueryAsync(db => db.ReadingHours.IgnoreQueryFilters().Where(h => h.DeviceId == access.Id).SumAsync(h => h.Skipped)));

        await ReadMessagesAsync();
        Assert.Equal([5, 11, 17], await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters()
            .Where(m => m.DeviceId == access.Id && m.At >= start.AddMinutes(1)).OrderBy(m => m.At).Select(m => m.Value).ToListAsync()));

        // Prévenu une fois dans la journée, pas à chaque lecture.
        await KeepAsync(access.Id, start.AddMinutes(5), "9"u8.ToArray());
        await ReadMessagesAsync();
        var notice = Assert.Single(await cloud.QueryAsync(db => db.Notices.Where(n => n.Page == "devices/" + access.Id).ToListAsync()));
        Assert.Equal("Compteur envoie trop de messages", notice.Title);
        Assert.True((await user.GetFromJsonAsync<SensorView>($"/api/sensors/{access.Id}", Json))!.Thinned);

        // Le lendemain, tout est gardé de nouveau.
        for (var i = 0; i < 3; i++) await KeepAsync(access.Id, start.AddDays(1).AddSeconds(i), "4"u8.ToArray());
        Assert.Equal(1 + 3 + 19 + 1 + 3, (await MessagesAsync(user, access.Id)).Total);
    }

    [Theory]
    [InlineData("SELECT * FROM intake.\"ThinnedTopics\"")]
    [InlineData("SELECT * FROM public.\"ReadingHours\"")]
    [InlineData("SELECT * FROM public.\"Sensors\"")]
    [InlineData("SELECT * FROM public.\"SensorMessages\"")]
    [InlineData("SELECT * FROM public.\"AspNetUsers\"")]
    [InlineData("INSERT INTO public.\"Accounts\" DEFAULT VALUES")]
    [InlineData("DELETE FROM public.\"Sensors\"")]
    [InlineData("SELECT * FROM public.\"ZigbeeThings\"")]
    [InlineData("SELECT * FROM public.\"HomeOrders\"")]
    [InlineData("INSERT INTO public.\"HomeOrders\" DEFAULT VALUES")]
    [InlineData("CREATE TABLE intake.t (a int)")]
    public async Task Le_role_de_la_porte_ne_peut_rien_d_autre(string sql)
    {
        await using var command = _database.CreateCommand(sql);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Un_message_sans_acces_n_est_pas_garde() => Assert.False(await KeepAsync("inconnu", DateTimeOffset.UtcNow, [1]));

    [Fact]
    public async Task L_historique_ne_garde_pas_le_mot_de_passe()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Suivi");
        await ReadAsync<SensorAccessView>(user.PostAsync($"/api/sensors/{access.Id}/password", null));
        var history = await user.GetStringAsync("/api/history");
        Assert.Contains("Suivi", history);
        Assert.DoesNotContain(access.Password, history);
        Assert.DoesNotContain(Convert.ToBase64String(SensorCredentials.Hash(access.Password)), history);
    }

    private static readonly ValueRule Temperature = new("usine/reserve", "temp", ValueUse.Measure, "temperature", Unit: "°C");
    private static readonly ValueRule Door = new("usine/porte", "", ValueUse.Opening, Name: "Porte", On: "open", Off: "closed");

    private Task ReadMessagesAsync() => cloud.Services.GetRequiredService<SensorReader>().RunAsync(CancellationToken.None);

    private static Task QualifyAsync(HttpClient user, string id, params ValueRule[] values) =>
        DoneAsync(user.PutAsJsonAsync($"/api/sensors/{id}/rule", new SensorRuleRequest("Sonde de frigo", [.. values]), Json));

    private static async Task<DeviceView> DeviceAsync(HttpClient user, string id) => (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{id}", Json))!;

    [Fact]
    public async Task Qualifie_un_capteur_devient_un_appareil_avec_son_passe()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Réserve");
        var client = await ConnectAsync(access);
        await SendAsync(client, "usine/reserve", """{"temp":21.4,"uptime":12}""");
        await SendAsync(client, "usine/porte", "open");

        var values = (await user.GetFromJsonAsync<SensorValuesView>($"/api/sensors/{access.Id}/values", Json))!;
        Assert.Equal((false, null, false), (values.Qualified, values.Like, values.Binary));
        Assert.Equal([ValueUse.Measure, ValueUse.Ignore, ValueUse.Opening], values.Values.Select(v => v.Rule.Use));
        var preview = await ReadAsync<SensorPreviewView>(user.PostAsJsonAsync($"/api/sensors/{access.Id}/preview", new SensorRuleRequest(null, [Temperature, Door]), Json));
        Assert.Equal(["Ouverte", null], preview.Lines.Select(l => l.Items.Single().State));
        Assert.Equal((21.4, "°C"), (preview.Lines[1].Items[0].Value, preview.Lines[1].Items[0].Unit));
        var wrong = await ReadAsync<SensorPreviewView>(user.PostAsJsonAsync($"/api/sensors/{access.Id}/preview", new SensorRuleRequest(null, []), Json));
        Assert.NotNull(wrong.Problem);
        Assert.Equal(0, (await user.GetFromJsonAsync<DeviceListView>("/api/devices", Json))!.Page.Total);

        await QualifyAsync(user, access.Id, Temperature, Door);
        await ReadMessagesAsync();
        Assert.Empty((await DeskAsync(user)).Sensors);
        var device = await DeviceAsync(user, access.Id);
        Assert.Equal(("Réserve", true, true, true), (device.Name, device.Bought, device.Linked, device.Online));
        Assert.Equal(("temperature", 21.4), (device.Latest.Single().Metric, device.Latest.Single().Value));
        Assert.Equal(("Porte", "open"), (device.Elements.Single().Name, device.Elements.Single().State!["contact"]));
        Assert.Equal(1, await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters().CountAsync(m => m.DeviceId == access.Id)));
        // Le passé ne déclenche rien : la porte était déjà ouverte quand on l'a nommée.
        Assert.Equal(0, await cloud.QueryAsync(db => db.ElementChanges.IgnoreQueryFilters().CountAsync(c => c.DeviceId == access.Id)));

        await SendAsync(client, "usine/porte", "closed");
        await SendAsync(client, "usine/porte", "closed");
        await SendAsync(client, "usine/porte", "bizarre");
        await ReadMessagesAsync();
        Assert.Equal("closed", (await DeviceAsync(user, access.Id)).Elements.Single().State!["contact"]);
        var change = Assert.Single(await cloud.QueryAsync(db => db.ElementChanges.IgnoreQueryFilters().Where(c => c.DeviceId == access.Id).ToListAsync()));
        Assert.Equal(("contact.contact", "closed"), (change.Signal, change.Value));

        // Renommé ou déplacé comme un appareil ; il ne se délie pas, et ne redevient pas un capteur à qualifier.
        await DoneAsync(user.PutAsJsonAsync($"/api/devices/{access.Id}", new { name = "Frigo", placeId = place }));
        Assert.Equal("Frigo", (await user.GetFromJsonAsync<SensorView>($"/api/sensors/{access.Id}", Json))!.Name);
        Assert.Equal(HttpStatusCode.NotFound, (await user.PostAsync($"/api/devices/{access.Id}/key", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.DeleteAsync($"/api/sensors/{access.Id}")).StatusCode);
    }

    [Fact]
    public async Task Changer_ce_que_veut_dire_une_valeur_refait_sa_courbe()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "A");
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        for (var i = 0; i < 4; i++) await KeepAsync(access.Id, start.AddMinutes(i), Encoding.UTF8.GetBytes($$"""{"temp":{{200 + i}},"hum":50}"""));
        // Une seconde valeur dans la même minute n'ajoute pas de ligne à l'historique : elle élargit la sienne, et c'est elle la dernière.
        await KeepAsync(access.Id, start.AddMinutes(3).AddSeconds(0.1), """{"temp":210}"""u8.ToArray());
        var wrong = Temperature with { Topic = "x", Unit = "°F" };
        await QualifyAsync(user, access.Id, wrong);
        await ReadMessagesAsync();
        await ReadMessagesAsync();
        Assert.Equal(98.9, (await DeviceAsync(user, access.Id)).Latest.Single().Value, 1);

        await QualifyAsync(user, access.Id, wrong with { Unit = "°C", Factor = 0.1 });
        await ReadMessagesAsync();
        Assert.Equal(21, (await DeviceAsync(user, access.Id)).Latest.Single().Value);
        var kept = await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters().Where(m => m.DeviceId == access.Id).OrderBy(m => m.At).Select(m => new { m.Value, m.Low, m.High }).ToListAsync());
        Assert.Equal([20, 20.1, 20.2, 20.3], kept.Select(m => m.Value));
        Assert.Equal((null, 21), (kept[3].Low, kept[3].High));
        // D'autres messages de la même minute, lus plus tard : la courbe montre la pointe, même passée.
        await KeepAsync(access.Id, start.AddMinutes(3).AddSeconds(0.2), """{"temp":950}"""u8.ToArray());
        await KeepAsync(access.Id, start.AddMinutes(3).AddSeconds(0.3), """{"temp":190}"""u8.ToArray());
        await ReadMessagesAsync();
        var curve = (await user.GetFromJsonAsync<List<MeasurePoint>>($"/api/devices/{access.Id}/measurements?metric=temperature&hours=1", Json))!;
        Assert.Equal((4, 19, 95), (curve.Count, curve[^1].Min, curve[^1].Max));
        Assert.Equal(19, (await DeviceAsync(user, access.Id)).Latest.Single().Value);

        var values = (await user.GetFromJsonAsync<SensorValuesView>($"/api/sensors/{access.Id}/values", Json))!;
        Assert.Equal(("hum", true, false), (values.Values.Single(v => v.New).Rule.Path, values.Qualified, values.Values.Any(v => v.Missing)));
    }

    [Fact]
    public async Task Un_capteur_du_meme_modele_reprend_la_regle_du_premier()
    {
        var (user, place) = await NewPlaceAsync();
        var (first, second) = (await CreateAsync(user, place, "Bureau"), await CreateAsync(user, place, "Cave"));
        await SendAsync(await ConnectAsync(first), "tele/bureau/S", """{"k":214}""");
        await SendAsync(await ConnectAsync(second), "tele/cave/S", """{"k":98}""");
        await QualifyAsync(user, first.Id, Temperature with { Topic = "tele/bureau/S", Path = "k", Factor = 0.1 });
        var values = (await user.GetFromJsonAsync<SensorValuesView>($"/api/sensors/{second.Id}/values", Json))!;
        var rule = Assert.Single(values.Values).Rule;
        Assert.Equal(("Bureau", "Sonde de frigo", "tele/cave/S", 0.1, "temperature"), (values.Like, values.Model, rule.Topic, rule.Factor, rule.Measure));
    }

    [Fact]
    public async Task Un_capteur_qui_se_tait_est_dit_silencieux_et_revient()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "A");
        var now = DateTimeOffset.UtcNow;
        await KeepAsync(access.Id, now.AddHours(-2), """{"temp":5}"""u8.ToArray());
        await QualifyAsync(user, access.Id, Temperature with { Topic = "x" });
        await ReadMessagesAsync();
        Assert.True((await DeviceAsync(user, access.Id)).Online);      // son rythme n'est pas connu : une journée

        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsJsonAsync($"/api/sensors/{access.Id}/silence", new SensorSilenceRequest(5))).StatusCode);
        await DoneAsync(user.PutAsJsonAsync($"/api/sensors/{access.Id}/silence", new SensorSilenceRequest(60)));
        await ReadMessagesAsync();
        Assert.False((await DeviceAsync(user, access.Id)).Online);

        await KeepAsync(access.Id, now, """{"temp":6}"""u8.ToArray());
        await ReadMessagesAsync();
        Assert.True((await DeviceAsync(user, access.Id)).Online);
        Assert.Equal([EventType.Online, EventType.Offline, EventType.Online], await cloud.QueryAsync(db =>
            db.Events.IgnoreQueryFilters().Where(e => e.DeviceId == access.Id && (e.Type == EventType.Online || e.Type == EventType.Offline))
                .OrderBy(e => e.Id).Select(e => e.Type).ToListAsync()));
    }

    [Fact]
    public async Task Deux_comptes_dont_un_capteur_se_tait_en_meme_temps_sont_prevenus_tous_les_deux()
    {
        List<(HttpClient User, string Id)> both = [];
        for (var i = 0; i < 2; i++)
        {
            var (user, place) = await NewPlaceAsync();
            var access = await CreateAsync(user, place, "A");
            await KeepAsync(access.Id, DateTimeOffset.UtcNow.AddHours(-2), """{"temp":5}"""u8.ToArray());
            await QualifyAsync(user, access.Id, Temperature with { Topic = "x" });
            both.Add((user, access.Id));
        }
        await ReadMessagesAsync();
        foreach (var (user, id) in both) Assert.True((await DeviceAsync(user, id)).Online);
        var ids = both.ConvertAll(b => b.Id);
        await cloud.QueryAsync(db => db.Sensors.IgnoreQueryFilters().Where(s => ids.Contains(s.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.SilentMinutes, 60)));
        await ReadMessagesAsync();
        foreach (var (user, id) in both) Assert.False((await DeviceAsync(user, id)).Online);
    }

    [Fact]
    public async Task A_la_corbeille_il_n_entre_plus_et_efface_il_ne_reste_rien()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "A");
        var client = await ConnectAsync(access);
        await SendAsync(client, "usine/reserve", """{"temp":5}""");
        await QualifyAsync(user, access.Id, Temperature);

        await DoneAsync(user.DeleteAsync($"/api/devices/{access.Id}"));
        await GoneAsync(client);
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, await TryAsync(access));
        await DoneAsync(user.PostAsJsonAsync($"/api/trash/device/{access.Id}/restore", new { }));
        client = await ConnectAsync(access);

        await DoneAsync(user.DeleteAsync($"/api/devices/{access.Id}"));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.DeletedAt, DateTimeOffset.UtcNow.AddDays(-31))));
        await using (var scope = cloud.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<Kiwibi.Application.Trash.TrashBin>().EraseExpiredAsync(CancellationToken.None);
        Assert.False(await cloud.QueryAsync(db => db.Sensors.IgnoreQueryFilters().AnyAsync(s => s.Id == access.Id)));
    }

    [Fact]
    public async Task Un_membre_ne_qualifie_rien()
    {
        var (owner, place) = await NewPlaceAsync();
        var access = await CreateAsync(owner, place, "A");
        var member = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        var (stranger, _) = await NewPlaceAsync();
        foreach (var other in new[] { member, stranger })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/sensors/{access.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/sensors/{access.Id}/values")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/sensors/{access.Id}/preview", new SensorRuleRequest(null, [Temperature]), Json)).StatusCode);
            var expected = other == member ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound;
            Assert.Equal(expected, (await other.PutAsJsonAsync($"/api/sensors/{access.Id}/rule", new SensorRuleRequest(null, [Temperature]), Json)).StatusCode);
            Assert.Equal(expected, (await other.PutAsJsonAsync($"/api/sensors/{access.Id}/silence", new SensorSilenceRequest(60))).StatusCode);
            Assert.Equal(expected, (await other.PutAsJsonAsync($"/api/sensors/{access.Id}/commands", new SensorCommandsRequest(true))).StatusCode);
        }
    }

    [Fact]
    public async Task Une_prise_ne_se_commande_qu_une_fois_permise_et_plus_des_que_c_est_interdit()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Prise du bureau");
        var (plug, heard) = (await ConnectAsync(access), new ConcurrentQueue<string>());
        // Un Shelly s'abonne d'office au démarrage ; sans permission, il n'est pas écouté.
        await ListenAsync();
        await SayAsync(false);
        await QualifyAsync(user, access.Id, new ValueRule("prise/events/rpc", "params.switch:0.output", ValueUse.Running, Name: "Prise", On: "true", Off: "false"));
        await ReadMessagesAsync();
        Assert.Equal((false, "off"), ((await SensorAsync()).Commanded, (await DeviceAsync(user, access.Id)).Elements.Single().State!["on"]));
        Assert.False((await OrderAsync("on")).IsSuccessStatusCode);

        // La permission refait la liaison, avec le droit de recevoir.
        await AllowAsync(true);
        await GoneAsync(plug);
        plug = await ConnectAsync(access);
        await ListenAsync();
        Assert.Equal((true, "off"), ((await SensorAsync()).Commanded, (await DeviceAsync(user, access.Id)).Elements.Single().State!["on"]));
        var order = (await ReadAsync<DeviceCommandView>(OrderAsync("on"))).Id;
        await CloudFixture.UntilAsync(() => Task.FromResult(!heard.IsEmpty), "la commande");
        Assert.Equal(["prise/command/switch:0 on"], heard);

        // Seule la prise dit que c'est fait.
        await SayAsync(false);
        await ReadMessagesAsync();
        Assert.Equal(CommandStatus.Sent, await StatusAsync(order));
        await SayAsync(true);
        await ReadMessagesAsync();
        Assert.Equal((CommandStatus.Done, "on"), (await StatusAsync(order), (await DeviceAsync(user, access.Id)).Elements.Single().State!["on"]));

        await AllowAsync(false);
        await GoneAsync(plug);
        plug = await ConnectAsync(access);
        await ListenAsync();
        Assert.False((await OrderAsync("off")).IsSuccessStatusCode);
        // Même si une commande se trouvait là, elle ne sortirait pas.
        Assert.Empty(await new SensorDesk(_database).ClaimOrdersAsync(access.Id, CancellationToken.None));
        Assert.Single(heard);

        Task SayAsync(bool on) => SendAsync(plug, "prise/events/rpc", """{"method":"NotifyStatus","params":{"switch:0":{"id":0,"output":#}}}""".Replace("#", on ? "true" : "false"));
        async Task ListenAsync()
        {
            plug.ApplicationMessageReceivedAsync += e =>
            {
                heard.Enqueue($"{e.ApplicationMessage.Topic} {e.ApplicationMessage.ConvertPayloadToString()}");
                return Task.CompletedTask;
            };
            try { await plug.SubscribeAsync("prise/command/#"); } catch (MQTTnet.Exceptions.MqttCommunicationException) { }
        }
        Task<HttpResponseMessage> OrderAsync(string value) =>
            user.PostAsJsonAsync($"/api/devices/{access.Id}/commands", new CommandRequest("running.on", new() { ["element"] = "running_1", ["value"] = value }));
        Task AllowAsync(bool allowed) => DoneAsync(user.PutAsJsonAsync($"/api/sensors/{access.Id}/commands", new SensorCommandsRequest(allowed)));
        async Task<SensorView> SensorAsync() => (await user.GetFromJsonAsync<SensorView>($"/api/sensors/{access.Id}", Json))!;
        async Task<CommandStatus> StatusAsync(Guid id) =>
            (await user.GetFromJsonAsync<Page<DeviceCommandView>>($"/api/devices/{access.Id}/commands", Json))!.Items.Single(c => c.Id == id).Status;
    }

    [Fact]
    public async Task Une_commande_attend_le_retour_de_la_prise_et_ne_part_qu_une_fois()
    {
        var (user, place) = await NewPlaceAsync();
        var (access, heard) = (await CreateAsync(user, place, "Prise"), new ConcurrentQueue<string>());
        var plug = await ConnectAsync(access);
        await SendAsync(plug, "stat/prise/POWER", "OFF");
        await QualifyAsync(user, access.Id, new ValueRule("stat/prise/POWER", "", ValueUse.Running, Name: "Prise", On: "ON", Off: "OFF"));
        await ReadMessagesAsync();
        await DoneAsync(user.PutAsJsonAsync($"/api/sensors/{access.Id}/commands", new SensorCommandsRequest(true)));
        await GoneAsync(plug);

        // Coupée, et Kiwibi ne le sait pas encore : deux commandes attendent, dans l'ordre.
        await OrderAsync("on");
        await OrderAsync("off");
        await Task.Delay(500);
        Assert.Equal([false, false], (await WaitingAsync()).Select(o => o.TakenAt is not null));
        plug = await ListenAsync();
        await CloudFixture.UntilAsync(async () => heard.Count == 2 && (await WaitingAsync()).Count == 0, "les deux commandes");
        Assert.Equal(["cmnd/prise/POWER ON", "cmnd/prise/POWER OFF"], heard);

        // Reliée de nouveau, elle ne les reçoit pas une seconde fois.
        plug.Dispose();
        plug = await ListenAsync();
        await Task.Delay(500);
        Assert.Equal(2, heard.Count);
        plug.Dispose();
        await CloudFixture.UntilAsync(() => Task.FromResult(_door.Listeners().Length == 0), "la prise coupée");

        // Trop tard, ou peut-être déjà partie quand la porte s'est arrêtée : elle ne part plus. Même par une porte plus ancienne.
        await OrderAsync("on");
        await OrderAsync("off");
        await Task.Delay(500);
        var two = await WaitingAsync();
        await cloud.QueryAsync(db => db.HomeOrders.IgnoreQueryFilters().Where(o => o.Id == two[0].Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1))));
        await cloud.QueryAsync(db => db.HomeOrders.IgnoreQueryFilters().Where(o => o.Id == two[1].Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.TakenAt, DateTimeOffset.UtcNow)));
        plug = await ListenAsync();
        await CloudFixture.UntilAsync(async () => (await WaitingAsync()).Count == 1, "la commande périmée effacée");
        await using (var old = _database.CreateCommand("SELECT count(*) FROM intake.take_orders($1)"))
        {
            old.Parameters.AddWithValue(access.Id);
            Assert.Equal(0L, await old.ExecuteScalarAsync());
        }
        await Task.Delay(300);
        Assert.Equal(2, heard.Count);

        // Annoncée pendant que la porte n'entendait plus la base : trouvée dès qu'elle l'entend de nouveau.
        await cloud.QueryAsync(db => db.HomeOrders.IgnoreQueryFilters().Where(o => o.Id == two[1].Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.TakenAt, (DateTimeOffset?)null)));
        await Task.Delay(300);
        Assert.Equal(2, heard.Count);
        using var stop = new CancellationTokenSource();
        var watching = new AccessWatcher(_database, new SensorDesk(_database), _door, NullLogger<AccessWatcher>.Instance).RunAsync(stop.Token);
        await CloudFixture.UntilAsync(() => Task.FromResult(heard.Count == 3), "la commande retrouvée");
        await stop.CancelAsync();
        await watching;

        async Task OrderAsync(string value) =>
            await DoneAsync(user.PostAsJsonAsync($"/api/devices/{access.Id}/commands", new CommandRequest("running.on", new() { ["element"] = "running_1", ["value"] = value })));
        Task<List<HomeOrder>> WaitingAsync() => cloud.QueryAsync(db => db.HomeOrders.IgnoreQueryFilters().AsNoTracking().Where(o => o.HomeId == access.Id).OrderBy(o => o.Id).ToListAsync());
        async Task<IMqttClient> ListenAsync()
        {
            var client = await ConnectAsync(access);
            client.ApplicationMessageReceivedAsync += e => { heard.Enqueue($"{e.ApplicationMessage.Topic} {e.ApplicationMessage.ConvertPayloadToString()}"); return Task.CompletedTask; };
            await client.SubscribeAsync("cmnd/prise/#");
            return client;
        }
    }

    [Fact]
    public async Task Deux_prises_au_meme_nom_dans_deux_comptes_ne_se_melangent_pas()
    {
        var plugs = new List<(HttpClient User, string Id, ConcurrentQueue<string> Heard)>();
        for (var i = 0; i < 2; i++)
        {
            var (user, place) = await NewPlaceAsync();
            var (access, heard) = (await CreateAsync(user, place, "Prise"), new ConcurrentQueue<string>());
            var client = await ConnectAsync(access);
            await SendAsync(client, "stat/prise/POWER", "OFF");
            await QualifyAsync(user, access.Id, new ValueRule("stat/prise/POWER", "", ValueUse.Running, Name: "Prise", On: "ON", Off: "OFF"));
            await ReadMessagesAsync();
            await DoneAsync(user.PutAsJsonAsync($"/api/sensors/{access.Id}/commands", new SensorCommandsRequest(true)));
            await GoneAsync(client);
            client = await ConnectAsync(access);
            client.ApplicationMessageReceivedAsync += e => { heard.Enqueue($"{e.ApplicationMessage.Topic} {e.ApplicationMessage.ConvertPayloadToString()}"); return Task.CompletedTask; };
            await client.SubscribeAsync("#");
            plugs.Add((user, access.Id, heard));
        }

        var order = new CommandRequest("running.on", new() { ["element"] = "running_1", ["value"] = "on" });
        await DoneAsync(plugs[0].User.PostAsJsonAsync($"/api/devices/{plugs[0].Id}/commands", order));
        await CloudFixture.UntilAsync(() => Task.FromResult(!plugs[0].Heard.IsEmpty), "la commande");
        await Task.Delay(300);
        Assert.Equal(["cmnd/prise/POWER ON"], plugs[0].Heard);
        Assert.Empty(plugs[1].Heard);
        Assert.Equal(HttpStatusCode.NotFound, (await plugs[1].User.PutAsJsonAsync($"/api/sensors/{plugs[0].Id}/commands", new SensorCommandsRequest(false))).StatusCode);
    }

    [Fact]
    public async Task Un_modele_inconnu_ne_se_commande_pas()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await CreateAsync(user, place, "Pompe");
        await QualifyAsync(user, access.Id, new ValueRule("usine/pompe", "marche", ValueUse.Running, Name: "Pompe", On: "true", Off: "false"));
        Assert.Null((await user.GetFromJsonAsync<SensorView>($"/api/sensors/{access.Id}", Json))!.Commanded);
        Assert.Equal(HttpStatusCode.Conflict, (await user.PutAsJsonAsync($"/api/sensors/{access.Id}/commands", new SensorCommandsRequest(true))).StatusCode);
    }

    private async Task<bool> KeepAsync(string sensor, DateTimeOffset at, byte[] payload, string topic = "x")
    {
        await using var keep = _database.CreateCommand("SELECT intake.keep_message($1, $2, '', $4, $3)");
        keep.Parameters.AddWithValue(sensor);
        keep.Parameters.AddWithValue(at);
        keep.Parameters.AddWithValue(payload);
        keep.Parameters.AddWithValue(topic);
        return (bool)(await keep.ExecuteScalarAsync())!;
    }

    private async Task<(HttpClient User, Guid Place)> NewPlaceAsync()
    {
        var user = await cloud.NewUserAsync();
        return (user, (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Magasin", null)))).Id);
    }

    private static Task<SensorAccessView> CreateAsync(HttpClient user, Guid place, string name) =>
        ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/sensors", new SensorRequest(name, place)));

    private static async Task<SensorDeskView> DeskAsync(HttpClient user)
    {
        var desk = (await user.GetFromJsonAsync<SensorDeskView>("/api/sensors", Json))!;
        Assert.True(desk.Open);
        return desk;
    }

    private static async Task<Page<SensorMessageView>> MessagesAsync(HttpClient user, string id) =>
        (await user.GetFromJsonAsync<Page<SensorMessageView>>($"/api/sensors/{id}/messages", Json))!;

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task DoneAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private async Task<IMqttClient> ConnectAsync(SensorAccessView access)
    {
        Assert.Equal(MqttClientConnectResultCode.Success, await TryAsync(access));
        return _clients[^1];
    }

    private async Task<MqttClientConnectResultCode> TryAsync(SensorAccessView access)
    {
        var client = new MqttClientFactory().CreateMqttClient();
        _clients.Add(client);
        return (await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", _door.Port).WithClientId("shelly")
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500).WithCredentials(access.UserName, access.Password)
            .WithTlsOptions(o => o.WithCertificateValidationHandler(_ => true)).Build())).ResultCode;
    }

    private static async Task SendAsync(IMqttClient client, string topic, string text)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(text)
            .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop.Token);
    }

    private static Task GoneAsync(IMqttClient client) => CloudFixture.UntilAsync(() => Task.FromResult(!client.IsConnected), "la coupure du capteur");

    internal static X509Certificate2 NewCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var made = new CertificateRequest("CN=capteurs", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }
}
