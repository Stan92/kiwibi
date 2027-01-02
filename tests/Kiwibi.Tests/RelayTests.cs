using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Sensors;
using Kiwibi.Application.Trash;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Sensors;
using Kiwibi.Intake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>Les envois par le web, jusqu'aux mesures : vraie entrée HTTP, vraie base, et le rôle limité de la porte.</summary>
[Collection(nameof(CloudCollection))]
public sealed class RelayTests(CloudFixture cloud) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    private static readonly ValueRule Temperature = new("up", "temperature", ValueUse.Measure, "temperature", Unit: "°C");

    private readonly HttpClient _http = new();
    private NpgsqlDataSource _database = null!;
    private HttpDoor _door = null!;

    public async Task InitializeAsync()
    {
        _database = NpgsqlDataSource.Create($"{CloudFixture.Connection("kiwibi_intake")};Password={cloud.IntakeRolePassword};Maximum Pool Size=20");
        var (desk, settings) = (new SensorDesk(_database), new DoorSettings { BatchesPerMinute = 100 });
        _door = new HttpDoor(new IPEndPoint(IPAddress.Loopback, 0), settings, desk, desk, new DoorLimits(settings, TimeProvider.System), NullLogger<HttpDoor>.Instance);
        await _door.StartAsync(default);
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _door.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Un_serveur_LoRaWAN_est_un_appareil_et_ses_capteurs_attendent_d_etre_qualifies()
    {
        var (user, place) = await NewPlaceAsync();
        var relay = await RelayAsync(user, place);
        Assert.Equal("https://capteurs.kiwibi.example", relay.Url);
        Assert.Empty((await DeskAsync(user)).Sensors);
        Assert.False((await DeviceAsync(user, relay.Id)).Online);

        Assert.Equal("accepted", await SayAsync(relay, RelayedMessagesTests.ChirpStack("0101010101010101", number: "a", time: Now(-1))));
        Assert.Equal("duplicate", await SayAsync(relay, RelayedMessagesTests.ChirpStack("0101010101010101", number: "a", time: Now(-1))));
        Assert.Equal("accepted", await SayAsync(relay, RelayedMessagesTests.Actility("20635F0106000123", Now(-1))));
        // Une arrivée sur le réseau : rien à garder.
        Assert.Equal("ignored", await SayAsync(relay, """{"deduplicationId":"z","deviceInfo":{"devEui":"0202020202020202"},"devAddr":"01"}"""));

        var sensors = (await DeskAsync(user)).Sensors;
        Assert.Equal([("Chambre froide 2", "20635F0106000123", 1L), ("Frigo du bas", "0101010101010101", 1L)], sensors.Select(s => (s.Name, s.Serial!, s.Messages)));
        Assert.All(sensors, s => Assert.Equal(("ChirpStack usine", place, false), (s.Source, s.PlaceId, s.Relay)));
        await ReadMessagesAsync();
        Assert.True((await DeviceAsync(user, relay.Id)).Online);
        Assert.True((await user.GetFromJsonAsync<SensorView>($"/api/sensors/{relay.Id}", Json))!.Relay);

        var fridge = sensors[1].Id;
        var values = (await user.GetFromJsonAsync<SensorValuesView>($"/api/sensors/{fridge}/values", Json))!;
        Assert.Equal([("up", "temperature", ValueUse.Measure), ("up", "humidity", ValueUse.Measure)], values.Values.Select(v => (v.Rule.Topic, v.Rule.Path, v.Rule.Use)));
        await QualifyAsync(user, fridge, Temperature);
        await ReadMessagesAsync();
        Assert.Equal(21.5, (await DeviceAsync(user, fridge)).Latest.Single().Value);

        // Le suivant du même modèle arrive déjà rempli. Ni lui ni le serveur ne se qualifient ou ne changent de mot de passe à sa place.
        await SayAsync(relay, RelayedMessagesTests.ChirpStack("0303030303030303", number: "c", name: "Frigo du haut"));
        var next = (await DeskAsync(user)).Sensors.Single(s => s.Serial == "0303030303030303");
        Assert.Equal("Frigo du bas", (await user.GetFromJsonAsync<SensorValuesView>($"/api/sensors/{next.Id}/values", Json))!.Like);
        Assert.Equal(HttpStatusCode.NotFound, (await user.PostAsync($"/api/sensors/{next.Id}/password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.PutAsJsonAsync($"/api/sensors/{relay.Id}/rule", new SensorRuleRequest(null, [Temperature]), Json)).StatusCode);
    }

    [Fact]
    public async Task Cent_envois_du_meme_message_en_meme_temps_n_en_font_qu_un()
    {
        var (user, place) = await NewPlaceAsync();
        var relay = await RelayAsync(user, place);
        var text = RelayedMessagesTests.ChirpStack("0101010101010101", number: "a");
        var said = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => SayAsync(relay, text)));
        Assert.Equal((1, 99), (said.Count(s => s == "accepted"), said.Count(s => s == "duplicate")));
        Assert.Equal(1, Assert.Single((await DeskAsync(user)).Sensors).Messages);
    }

    [Fact]
    public async Task Un_envoi_groupe_range_chaque_mesure_a_son_heure_et_le_renvoyer_ne_change_rien()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/sensors", new SensorRequest("Four", place)));
        await SayAsync(access, """{"t":20,"porte":"fermee"}""", "/v1/messages/four");
        await DoneAsync(user.PutAsJsonAsync($"/api/sensors/{access.Id}/rule", new SensorRuleRequest(null,
            [Temperature with { Topic = "four", Path = "t" }, new("four", "porte", ValueUse.Opening, Name: "Porte", On: "ouverte", Off: "fermee")]), Json));
        await ReadMessagesAsync();

        // Trois heures de coupure, dans le désordre, avec un élément faux.
        // Au début d'une minute : douze secondes plus tard, c'est encore la même.
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(-3).ToUnixTimeSeconds() / 60 * 60);
        string One(string id, double minutes, int value, string door) => $$"""{"topic":"four","id":"{{id}}","time":"{{start.AddMinutes(minutes):O}}","data":{"t":{{value}},"porte":"{{door}}"} }""";
        var batch = $"[{One("b", 20, 102, "ouverte")},{One("a", 10, 101, "ouverte")},{One("c", 20.2, 90, "ouverte")},{{\"time\":\"hier\",\"data\":1}}]";
        var first = JsonDocument.Parse(await TextAsync(access, batch, "/v1/batch")).RootElement;
        Assert.Equal((3, 0, 1), (first.GetProperty("accepted").GetInt32(), first.GetProperty("duplicates").GetInt32(), first.GetProperty("rejected").GetArrayLength()));
        await ReadMessagesAsync();
        var second = JsonDocument.Parse(await TextAsync(access, batch, "/v1/batch")).RootElement;
        Assert.Equal((0, 3), (second.GetProperty("accepted").GetInt32(), second.GetProperty("duplicates").GetInt32()));
        // Sans numéro d'envoi, une mesure de la même minute élargit sa ligne sans en ajouter.
        await TextAsync(access, $$"""[{"topic":"four","time":"{{start.AddMinutes(10):O}}","data":{"t":101} }]""", "/v1/batch");
        await ReadMessagesAsync();

        var kept = await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters().Where(m => m.DeviceId == access.Id).OrderBy(m => m.At).Select(m => new { m.At, m.Value, m.Low, m.High }).ToListAsync());
        Assert.Equal([101, 102, 20], kept.Select(m => m.Value));
        Assert.Equal(start.AddMinutes(10), kept[0].At, TimeSpan.FromMilliseconds(1));
        Assert.Equal(90, kept[1].Low);
        // La dernière valeur et l'état du moment ne reculent pas.
        var device = await DeviceAsync(user, access.Id);
        Assert.Equal((20, "closed"), (device.Latest.Single().Value, Assert.Single(device.Elements).State!.Values.Single()));
        // Arrivées en retard : les règles d'alerte les reliront, et la fiche le dit.
        Assert.Equal(4, await cloud.QueryAsync(db => db.ReadingHours.IgnoreQueryFilters().Where(h => h.DeviceId == access.Id).SumAsync(h => h.Late)));
        Assert.Equal(start.AddMinutes(10), (await cloud.QueryAsync(db => db.LateReadings.IgnoreQueryFilters().SingleAsync(l => l.DeviceId == access.Id))).From, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Changer_la_regle_refait_aussi_les_mesures_arrivees_en_retard()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/sensors", new SensorRequest("Cuve", place)));
        var at = DateTimeOffset.UtcNow.AddHours(-5).ToUnixTimeSeconds();
        await SayAsync(access, $$"""{"v":40,"ts":{{at}}}""", "/v1/messages/x");
        await QualifyAsync(user, access.Id, Temperature with { Topic = "x", Path = "v" }, new("x", "ts", ValueUse.Moment));
        await ReadMessagesAsync();
        Assert.Equal([(40, at)], await MeasuresAsync());

        // Sans son heure à lui, c'est celle de la réception : l'ancienne ligne s'en va.
        await QualifyAsync(user, access.Id, Temperature with { Topic = "x", Path = "v", Factor = 0.5 });
        await ReadMessagesAsync();
        var moved = Assert.Single(await MeasuresAsync());
        Assert.Equal(20, moved.Value);
        Assert.InRange(moved.At, DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        async Task<List<(double Value, long At)>> MeasuresAsync() =>
            (await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters().Where(m => m.DeviceId == access.Id).ToListAsync())).ConvertAll(m => (m.Value, m.At.ToUnixTimeSeconds()));
    }

    [Fact]
    public async Task Un_capteur_ignore_n_entre_plus_et_un_nouveau_serveur_reprend_les_siens()
    {
        var (user, place) = await NewPlaceAsync();
        var relay = await RelayAsync(user, place);
        await SayAsync(relay, RelayedMessagesTests.ChirpStack("0101010101010101", number: "a"));
        await SayAsync(relay, RelayedMessagesTests.ChirpStack("0202020202020202", number: "b", name: "Voisin"));
        var (fridge, other) = ((await DeskAsync(user)).Sensors.Single(s => s.Name == "Frigo du bas"), (await DeskAsync(user)).Sensors.Single(s => s.Name == "Voisin"));
        await DoneAsync(user.PostAsJsonAsync($"/api/sensors/{other.Id}/suspend", new SensorSuspendRequest(true)));
        Assert.Equal("ignored", await SayAsync(relay, RelayedMessagesTests.ChirpStack("0202020202020202", number: "c")));
        await QualifyAsync(user, fridge.Id, Temperature);
        // Ceux qui attendent n'empêchent pas le lieu de partir : leur serveur, oui.
        Assert.Equal(HttpStatusCode.Conflict, (await user.DeleteAsync($"/api/places/{place}")).StatusCode);

        // À la corbeille, puis effacé : ceux que personne n'a qualifiés partent avec lui, les autres gardent leur passé.
        await DoneAsync(user.DeleteAsync($"/api/devices/{relay.Id}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(relay, RelayedMessagesTests.ChirpStack("0101010101010101", number: "d"))).StatusCode);
        await cloud.InAccountOfAsync(fridge.Id, services => services.GetRequiredService<TrashBin>()
            .EraseDevicesAsync(services.GetRequiredService<Kiwibi.Application.Infrastructure.Persistence.KiwibiDbContext>().Devices.IgnoreQueryFilters().Where(d => d.Id == relay.Id), default));
        Assert.Empty((await DeskAsync(user)).Sensors);
        Assert.Equal("Frigo du bas", (await DeviceAsync(user, fridge.Id)).Name);

        var again = await RelayAsync(user, place);
        Assert.Equal("accepted", await SayAsync(again, RelayedMessagesTests.ChirpStack("0101010101010101", """{"temperature":3}""", "e")));
        Assert.Empty((await DeskAsync(user)).Sensors);
        await ReadMessagesAsync();
        Assert.Equal(3, (await DeviceAsync(user, fridge.Id)).Latest.Single().Value);

        // Le même numéro dans un autre compte est un autre capteur.
        var (stranger, elsewhere) = await NewPlaceAsync();
        await SayAsync(await RelayAsync(stranger, elsewhere), RelayedMessagesTests.ChirpStack("0101010101010101", number: "f"));
        Assert.Single((await DeskAsync(stranger)).Sensors);
        Assert.Equal(3, (await DeviceAsync(user, fridge.Id)).Latest.Single().Value);
    }

    [Fact]
    public async Task Un_serveur_a_500_capteurs_au_plus()
    {
        var (user, place) = await NewPlaceAsync();
        var relay = await RelayAsync(user, place);
        var batch = $"[{string.Join(',', Enumerable.Range(0, 501).Select(i => $"{{\"data\":{RelayedMessagesTests.ChirpStack($"{i:X16}", number: $"{i}")}}}"))}]";
        var said = JsonDocument.Parse(await TextAsync(relay, batch, "/v1/batch")).RootElement;
        Assert.Equal((500, 1), (said.GetProperty("accepted").GetInt32(), said.GetProperty("ignored").GetInt32()));
        Assert.True((await user.GetFromJsonAsync<SensorView>($"/api/sensors/{relay.Id}", Json))!.Full);
    }

    [Fact]
    public async Task Une_journee_pleine_est_dite_a_qui_envoie()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/sensors", new SensorRequest("Bavard", place)));
        var batch = $"[{string.Join(',', Enumerable.Repeat("{\"data\":1}", 800))}]";
        await TextAsync(access, batch, "/v1/batch");
        var said = JsonDocument.Parse(await TextAsync(access, batch, "/v1/batch")).RootElement;
        Assert.Equal((640, 160), (said.GetProperty("accepted").GetInt32(), said.GetProperty("ignored").GetInt32()));
        Assert.Equal("full", await SayAsync(access, "1"));
    }

    [Fact]
    public async Task Une_adresse_avec_cle_se_permet_se_change_et_se_retire_sans_toucher_au_mot_de_passe()
    {
        var (user, place) = await NewPlaceAsync();
        var access = await ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/sensors", new SensorRequest("Shelly", place)));
        Assert.False((await user.GetFromJsonAsync<SensorView>($"/api/sensors/{access.Id}", Json))!.Keyed);

        var first = await KeyAsync(user, access.Id);
        Assert.StartsWith("https://capteurs.kiwibi.example/v1/k/", first);
        Assert.Equal(HttpStatusCode.Accepted, await CallAsync(first, "?hum=48&temp=21.4"));
        Assert.True((await DeskAsync(user)).Sensors.Single().Keyed);
        await QualifyAsync(user, access.Id, Temperature with { Topic = "", Path = "temp" });
        await ReadMessagesAsync();
        Assert.Equal(21.4, (await DeviceAsync(user, access.Id)).Latest.Single().Value);

        // Devenu un appareil, sa clé se change encore ; l'ancienne ne marche plus.
        var second = await KeyAsync(user, access.Id);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Accepted), (await CallAsync(first, "?temp=1"), await CallAsync(second, "?temp=22")));
        await DoneAsync(user.PostAsJsonAsync($"/api/sensors/{access.Id}/suspend", new SensorSuspendRequest(true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(second, "?temp=1"));
        await DoneAsync(user.PostAsJsonAsync($"/api/sensors/{access.Id}/suspend", new SensorSuspendRequest(false)));

        await DoneAsync(user.DeleteAsync($"/api/sensors/{access.Id}/key"));
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(second, "?temp=1"));
        Assert.Equal("accepted", await SayAsync(access, "5"));

        // Un serveur LoRaWAN sait s'identifier. Et personne d'autre que les responsables de ce capteur.
        Assert.Equal(HttpStatusCode.NotFound, (await user.PostAsync($"/api/sensors/{(await RelayAsync(user, place)).Id}/key", null)).StatusCode);
        var (stranger, _) = await NewPlaceAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/sensors/{access.Id}/key", null)).StatusCode);
    }

    private static async Task<string> KeyAsync(HttpClient user, string id) => (await ReadAsync<SensorKeyView>(user.PostAsync($"/api/sensors/{id}/key", null))).Address;

    private async Task<HttpStatusCode> CallAsync(string address, string values)
    {
        using var answer = await _http.GetAsync(new Uri(_door.Address, new Uri(address).AbsolutePath + values));
        return answer.StatusCode;
    }

    private static string Now(int minutes) => DateTimeOffset.UtcNow.AddMinutes(minutes).ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");

    private async Task<(HttpClient User, Guid Place)> NewPlaceAsync()
    {
        var user = await cloud.NewUserAsync();
        return (user, (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Usine", null)))).Id);
    }

    private static Task<SensorAccessView> RelayAsync(HttpClient user, Guid place) => ReadAsync<SensorAccessView>(user.PostAsJsonAsync("/api/relays", new SensorRequest("ChirpStack usine", place)));
    private static async Task<SensorDeskView> DeskAsync(HttpClient user) => (await user.GetFromJsonAsync<SensorDeskView>("/api/sensors", Json))!;
    private static async Task<DeviceView> DeviceAsync(HttpClient user, string id) => (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{id}", Json))!;
    private Task ReadMessagesAsync() => cloud.Services.GetRequiredService<SensorReader>().RunAsync(default);

    private static Task QualifyAsync(HttpClient user, string id, params ValueRule[] values) =>
        DoneAsync(user.PutAsJsonAsync($"/api/sensors/{id}/rule", new SensorRuleRequest("EM300", [.. values]), Json));

    private Task<HttpResponseMessage> SendAsync(SensorAccessView access, string text, string path = "/v1/messages")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_door.Address, path)) { Content = new StringContent(text) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{access.UserName}:{access.Password}")));
        return _http.SendAsync(request);
    }

    private async Task<string> TextAsync(SensorAccessView access, string text, string path)
    {
        using var answer = await SendAsync(access, text, path);
        var said = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode} {said}");
        return said;
    }

    private async Task<string?> SayAsync(SensorAccessView access, string text, string path = "/v1/messages") =>
        JsonDocument.Parse(await TextAsync(access, text, path)).RootElement.GetProperty("status").GetString();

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
}
