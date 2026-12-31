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
        _watching = new AccessWatcher(_database, _door, NullLogger<AccessWatcher>.Instance).RunAsync(_stop.Token);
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

    [Theory]
    [InlineData("SELECT * FROM public.\"Sensors\"")]
    [InlineData("SELECT * FROM public.\"SensorMessages\"")]
    [InlineData("SELECT * FROM public.\"AspNetUsers\"")]
    [InlineData("INSERT INTO public.\"Accounts\" DEFAULT VALUES")]
    [InlineData("DELETE FROM public.\"Sensors\"")]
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

    private async Task<bool> KeepAsync(string sensor, DateTimeOffset at, byte[] payload)
    {
        await using var keep = _database.CreateCommand("SELECT intake.keep_message($1, $2, '', 'x', $3)");
        keep.Parameters.AddWithValue(sensor);
        keep.Parameters.AddWithValue(at);
        keep.Parameters.AddWithValue(payload);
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

    private static X509Certificate2 NewCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var made = new CertificateRequest("CN=capteurs", key, HashAlgorithmName.SHA256)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }
}
