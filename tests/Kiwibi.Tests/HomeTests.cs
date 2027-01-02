using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Sensors;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Zigbee;
using Kiwibi.Intake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet;
using MQTTnet.Protocol;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>Un Zigbee2MQTT entier, de sa liaison à une ampoule commandée. La liste est celle d'un vrai Zigbee2MQTT, aux appareils faux.</summary>
[Collection(nameof(CloudCollection))]
public sealed class HomeTests(CloudFixture cloud) : IAsyncLifetime
{
    private const string Lamp = "0xa4c1380000000001", Greenhouse = "0x00158d0000000002", Door = "0x00158d0000000003", Plug = "0x00158d0000000006", Lock = "0x000d6f000000000c";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    private static readonly string Listed = Fixture();
    private static readonly SslStreamCertificateContext Certificate = SslStreamCertificateContext.Create(SensorTests.NewCertificate(), null);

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
        await _door.DisposeAsync();
        await _stop.CancelAsync();
        await _watching;
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Rien_n_entre_tout_seul_et_la_serrure_jamais()
    {
        var home = await NewHomeAsync();
        await home.SayAsync("bridge/devices", Listed);
        var view = await UntilAsync(home.ViewAsync, h => h.Devices.Count > 0);
        Assert.Equal(12, view.Devices.Count);
        Assert.All(view.Devices, d => Assert.Null(d.DeviceId));
        Assert.Equal(ZigbeeLimit.Refused, view.Devices.Single(d => d.Ieee == Lock).Limit);
        Assert.Equal(1, await home.DeviceCountAsync());   // Zigbee2MQTT seul
        Assert.Equal(HttpStatusCode.BadRequest, (await home.User.PostAsJsonAsync($"/api/homes/{home.Id}/devices", new ZigbeeAddRequest([new(Lock)]))).StatusCode);
    }

    [Fact]
    public async Task Present_mais_sans_sa_liste_il_n_est_pas_encore_relie()
    {
        var home = await NewHomeAsync();
        await home.SayAsync("bridge/state", """{"state":"online"}""");
        Assert.False((await UntilAsync(home.ViewAsync, h => h.Online)).Listed);
        await home.SayAsync("bridge/devices", Listed);
        Assert.Equal(12, (await UntilAsync(home.ViewAsync, h => h.Listed)).Devices.Count);
    }

    [Fact]
    public async Task Une_mesure_et_une_porte_arrivent_meme_dites_avant_l_ajout_et_apres_un_changement_de_nom()
    {
        var home = await ReadyAsync();
        await home.SayAsync("Serre", """{"battery":90,"humidity":55.2,"temperature":21.4}""");
        await home.SayAsync("porte/entree", """{"battery":80,"contact":true}""");
        await UntilAsync(home.ViewAsync, h => h.Devices.Count(d => d.LastAt is not null) == 2);
        var greenhouse = await home.AddAsync(Greenhouse);
        var door = await home.AddAsync(Door);
        Assert.Equal(21.4, (await home.DeviceAsync(greenhouse)).Latest.Single(l => l.Metric == "temperature").Value);
        Assert.Equal("closed", Contact(await home.DeviceAsync(door)));

        await home.SayAsync("bridge/devices", Listed.Replace("\"Serre\"", "\"Jardin\""));
        await home.SayAsync("Jardin", """{"battery":90,"humidity":55,"temperature":23}""");
        await home.SayAsync("porte/entree", """{"battery":80,"contact":false}""");
        await UntilAsync(() => home.DeviceAsync(greenhouse), d => d.Latest.Single(l => l.Metric == "temperature").Value == 23);
        await UntilAsync(() => home.DeviceAsync(door), d => Contact(d) == "open");
    }

    [Fact]
    public async Task Une_commande_part_a_la_bonne_maison_et_n_est_faite_que_si_l_ampoule_le_dit()
    {
        var (mine, other) = (await ReadyAsync(), await ReadyAsync());
        await mine.SayAsync("Lampe du salon", """{"brightness":254,"state":"OFF"}""");
        var lamp = await mine.AddAsync(Lamp);
        await UntilAsync(() => mine.DeviceAsync(lamp), d => d.Online);

        var order = await mine.OrderAsync(lamp, "light.on", "light_1", "on");
        await UntilAsync(() => Task.FromResult(mine.Heard.ToArray()), h => h.Length == 1);
        Assert.Equal($$"""zigbee2mqtt/{{Lamp}}/set {"state":"ON"}""", mine.Heard.Single());
        Assert.Empty(other.Heard);

        // Un état qui dit le contraire ne confirme rien, et la maison du voisin ne confirme pas à sa place.
        await mine.SayAsync("Lampe du salon", """{"brightness":254,"state":"OFF"}""");
        await other.SayAsync("Lampe du salon", """{"brightness":254,"state":"ON"}""");
        await Task.Delay(500);
        Assert.Equal(CommandStatus.Sent, (await mine.CommandAsync(lamp, order)).Status);
        await mine.SayAsync("Lampe du salon", """{"brightness":254,"state":"ON"}""");
        await UntilAsync(() => mine.CommandAsync(lamp, order), c => c.Status == CommandStatus.Done);
        Assert.Equal("on", (await mine.DeviceAsync(lamp)).Elements.Single().State!["on"]);
    }

    [Fact]
    public async Task Une_maison_coupee_met_tout_hors_ligne_et_refuse_les_commandes()
    {
        var home = await ReadyAsync();
        await home.SayAsync("Prise bureau", """{"state":"OFF"}""");
        var plug = await home.AddAsync(Plug);
        await UntilAsync(() => home.DeviceAsync(plug), d => d.Online);
        await home.Client.DisconnectAsync();
        await UntilAsync(() => home.DeviceAsync(plug), d => !d.Online);
        Assert.False((await home.DeviceAsync(home.Id)).Online);
        Assert.Equal(HttpStatusCode.Conflict, (await home.TryOrderAsync(plug, "switch.on", "switch_1", "on")).StatusCode);
    }

    [Fact]
    public async Task Deux_maisons_coupees_en_meme_temps_emmenent_chacune_leurs_appareils()
    {
        List<(Home Home, string Plug)> both = [];
        for (var i = 0; i < 2; i++)
        {
            var home = await ReadyAsync();
            await home.SayAsync("Prise bureau", """{"state":"OFF"}""");
            var plug = await home.AddAsync(Plug);
            await UntilAsync(() => home.DeviceAsync(plug), d => d.Online);
            both.Add((home, plug));
        }
        var ids = both.ConvertAll(b => b.Home.Id);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => ids.Contains(d.Id)).ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, false)));
        await cloud.Services.GetRequiredService<HomeReader>().RunAsync(default);
        foreach (var (home, plug) in both) Assert.False((await home.DeviceAsync(plug)).Online);
    }

    [Fact]
    public async Task Une_maison_coupee_ne_fait_qu_une_alerte()
    {
        var home = await ReadyAsync();
        await home.SayAsync("Prise bureau", """{"state":"OFF"}""");
        var plug = await home.AddAsync(Plug);
        await UntilAsync(() => home.DeviceAsync(plug), d => d.Online);
        Assert.True((await home.User.PostAsJsonAsync("/api/alert-rules", new { name = "Muet", placeId = home.Place, kind = "offline", minutes = 5 })).IsSuccessStatusCode);
        await home.Client.DisconnectAsync();
        await UntilAsync(() => home.DeviceAsync(plug), d => !d.Online);
        await cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(DateTimeOffset.UtcNow.AddMinutes(6), default);
        var alerts = (await home.User.GetFromJsonAsync<JsonElement>("/api/alerts?open=true")).GetProperty("items");
        Assert.Equal(2, Assert.Single(alerts.EnumerateArray()).GetProperty("outage").GetProperty("devices").GetArrayLength());
    }

    [Fact]
    public async Task Un_appareil_du_commerce_emmene_ce_qu_il_porte_dans_sa_piece()
    {
        var home = await ReadyAsync();
        var lamp = await home.AddAsync(Lamp);
        var room = (await ReadAsync<RoomView>(home.User.PostAsJsonAsync("/api/rooms", new { placeId = home.Place, name = "Salon" }))).Id;
        foreach (var chosen in new Guid?[] { room, null })
        {
            Assert.True((await home.User.PutAsJsonAsync($"/api/devices/{lamp}/room", new { roomId = chosen })).IsSuccessStatusCode);
            var device = await home.DeviceAsync(lamp);
            Assert.Equal(chosen, device.RoomId);
            Assert.Equal(chosen is null ? 0 : 1, device.ElementRooms.Count(r => r.RoomId == room));
        }
        // Une seule ligne à ranger, pas l'ampoule et son support.
        var things = await home.User.GetFromJsonAsync<JsonElement>("/api/rooms/things");
        Assert.Single(things.EnumerateArray(), t => t.GetProperty("deviceId").GetString() == lamp);
    }

    [Fact]
    public async Task Un_appareil_injoignable_ou_retire_est_hors_ligne_mais_reste()
    {
        var home = await ReadyAsync();
        await home.SayAsync("Prise bureau", """{"state":"OFF"}""");
        var plug = await home.AddAsync(Plug);
        await UntilAsync(() => home.DeviceAsync(plug), d => d.Online);
        await home.SayAsync("Prise bureau/availability", """{"state":"offline"}""");
        await UntilAsync(() => home.DeviceAsync(plug), d => !d.Online);
        await home.SayAsync("Prise bureau/availability", """{"state":"online"}""");
        await UntilAsync(() => home.DeviceAsync(plug), d => d.Online);

        await home.SayAsync("bridge/devices", "[]");
        await UntilAsync(() => home.DeviceAsync(plug), d => !d.Online);
        Assert.True((await home.ViewAsync()).Devices.Single().Gone);
    }

    [Fact]
    public async Task Une_liaison_ne_peut_ni_commander_ni_annoncer_son_depart_et_rien_ne_reste_de_ses_messages()
    {
        var home = await ReadyAsync();
        await home.SayAsync("Prise bureau", """{"state":"OFF"}""");
        var plug = await home.AddAsync(Plug);
        await home.Client.PublishStringAsync("$gone", "", MqttQualityOfServiceLevel.AtLeastOnce);
        await home.SayAsync("Prise bureau/set", """{"state":"ON"}""");
        await home.SayAsync("bridge/devices", "{pas une liste");
        await home.SayAsync("Prise bureau", """{"state":"OFF"}""");
        await UntilAsync(() => MessagesAsync(home.Id), n => n == 0);
        var device = await home.DeviceAsync(plug);
        Assert.True(device.Online);
        Assert.Equal("off", device.Elements.Single().State!["on"]);
        Assert.Equal(12, (await home.ViewAsync()).Devices.Count);
        Assert.Empty(home.Heard);
    }

    [Fact]
    public async Task Un_simple_membre_ne_voit_ni_n_ajoute_rien()
    {
        var home = await NewHomeAsync();
        var member = await cloud.MemberAsync(home.User, $"{Guid.NewGuid():N}@example.com", MemberRole.User, home.Place);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/homes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/homes", new SensorRequest("X", home.Place))).StatusCode);
        var stranger = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync($"/api/homes/{home.Id}/devices", new ZigbeeAddRequest([new(Lamp)]))).StatusCode);
    }

    private async Task<int> MessagesAsync(string home)
    {
        await using var scope = cloud.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().SensorMessages.IgnoreQueryFilters().CountAsync(m => m.SensorId == home);
    }

    private async Task<Home> ReadyAsync()
    {
        var home = await NewHomeAsync();
        await home.SayAsync("bridge/state", """{"state":"online"}""");
        await home.SayAsync("bridge/devices", Listed);
        await UntilAsync(home.ViewAsync, h => h is { Online: true, Devices.Count: 12 });
        return home;
    }

    private async Task<Home> NewHomeAsync()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/homes", new SensorRequest("Zigbee", place)));
        var client = new MqttClientFactory().CreateMqttClient();
        _clients.Add(client);
        var home = new Home(user, place, access.Id, client);
        client.ApplicationMessageReceivedAsync += m =>
        {
            home.Heard.Enqueue($"{m.ApplicationMessage.Topic} {m.ApplicationMessage.ConvertPayloadToString()}");
            return Task.CompletedTask;
        };
        var connected = await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", _door.Port).WithClientId("mqttjs_1")
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311).WithCredentials(access.UserName, access.Password)
            .WithTlsOptions(o => o.WithCertificateValidationHandler(_ => true)).Build());
        Assert.Equal(MqttClientConnectResultCode.Success, connected.ResultCode);
        await client.SubscribeAsync("zigbee2mqtt/#");
        return home;
    }

    private static string? Contact(DeviceView door) => door.Elements.Single(e => e.Kind == "contact").State?["contact"];

    private static string Fixture([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", "zigbee2mqtt-devices.json"));

    private static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> ready)
    {
        for (var i = 0; ; i++)
        {
            var value = await read();
            if (ready(value)) return value;
            Assert.True(i < 150, $"Toujours pas : {JsonSerializer.Serialize(value, Json)}");
            await Task.Delay(100);
        }
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private sealed record Home(HttpClient User, Guid Place, string Id, IMqttClient Client)
    {
        public ConcurrentQueue<string> Heard { get; } = [];

        public Task SayAsync(string topic, string text) => Client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"zigbee2mqtt/{topic}")
            .WithPayload(Encoding.UTF8.GetBytes(text)).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());

        public async Task<HomeView> ViewAsync() => (await User.GetFromJsonAsync<List<HomeView>>("/api/homes", Json))!.Single();
        public async Task<int> DeviceCountAsync() => (await User.GetFromJsonAsync<JsonElement>("/api/devices")).GetProperty("page").GetProperty("total").GetInt32();
        public async Task<DeviceView> DeviceAsync(string id) => (await User.GetFromJsonAsync<DeviceView>($"/api/devices/{id}", Json))!;

        public async Task<string> AddAsync(string ieee)
        {
            var response = await User.PostAsJsonAsync($"/api/homes/{Id}/devices", new ZigbeeAddRequest([new(ieee)]));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await ViewAsync()).Devices.Single(d => d.Ieee == ieee).DeviceId!;
        }

        public Task<HttpResponseMessage> TryOrderAsync(string device, string type, string element, string value) =>
            User.PostAsJsonAsync($"/api/devices/{device}/commands", new CommandRequest(type, new() { ["element"] = element, ["value"] = value }));

        public async Task<Guid> OrderAsync(string device, string type, string element, string value) =>
            (await ReadAsync<DeviceCommandView>(TryOrderAsync(device, type, element, value))).Id;

        public async Task<DeviceCommandView> CommandAsync(string device, Guid id) =>
            (await User.GetFromJsonAsync<Page<DeviceCommandView>>($"/api/devices/{device}/commands", Json))!.Items.Single(c => c.Id == id);
    }
}
