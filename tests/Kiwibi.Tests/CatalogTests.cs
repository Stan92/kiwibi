using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les règles du catalogue, sans réseau ni base.</summary>
public class CatalogRuleTests
{
    private static readonly OrderParameter Text = new("text", "Message", ParameterKind.Text, true, null, 5, []);
    private static readonly OrderParameter Level = new("level", "Niveau", ParameterKind.Number, false, 0, 100, []);
    private static readonly OrderParameter State = new("state", "État", ParameterKind.Choice, true, null, null, [new("on", "Allumer"), new("off", "Éteindre")]);

    private static string? Refusal(OrderParameter parameter, string value) =>
        new Order("test", "Test", 30, true, [parameter]).Read(new Dictionary<string, string> { [parameter.Code] = value }).Error?.ToString();

    [Fact]
    public void Un_ordre_verifie_ses_parametres()
    {
        Assert.Null(Refusal(Text, "salut"));
        Assert.NotNull(Refusal(Text, "   "));
        Assert.NotNull(Refusal(Text, "trop long"));
        Assert.Null(Refusal(Level, ""));
        Assert.Null(Refusal(Level, "12.5"));
        Assert.NotNull(Refusal(Level, "101"));
        Assert.NotNull(Refusal(Level, "NaN"));
        Assert.Null(Refusal(State, "on"));
        Assert.NotNull(Refusal(State, "toggle"));
        Assert.Null(Refusal(Text with { Kind = ParameterKind.Time }, "07:30"));
        Assert.NotNull(Refusal(Text with { Kind = ParameterKind.Time }, "24:00"));
        Assert.Null(Refusal(Text with { Kind = ParameterKind.Days }, "135"));
        Assert.NotNull(Refusal(Text with { Kind = ParameterKind.Days }, "118"));
        Assert.Null(Refusal(Text with { Kind = ParameterKind.Switch }, "off"));
        var drawing = Text with { Kind = ParameterKind.Drawing };
        Assert.Null(Refusal(drawing, "10a0b2040.3ffff"));
        foreach (var bad in new[] { ".", "1", "10a0b20", "60a0b", "10a0g", "10a0b.", "10a0b 20a0b" }) Assert.NotNull(Refusal(drawing, bad));
        Assert.Null(Refusal(drawing, "0" + string.Concat(Enumerable.Repeat("1020", Drawing.MaxPoints))));
        Assert.NotNull(Refusal(drawing, "0" + string.Concat(Enumerable.Repeat("1020", Drawing.MaxPoints + 1))));
        Assert.Null(Refusal(drawing, string.Join('.', Enumerable.Repeat("01020", Drawing.MaxStrokes))));
        Assert.NotNull(Refusal(drawing, string.Join('.', Enumerable.Repeat("01020", Drawing.MaxStrokes + 1))));
        Assert.NotNull(Refusal(Text with { Kind = ParameterKind.Switch }, "oui"));
        var stations = Text with { Kind = ParameterKind.Stations };
        const string fip = "FIP\thttps://radio.test/fip.mp3";
        Assert.Null(Refusal(stations, $"{fip}\nÉté\thttp://radio.test/ete"));
        Assert.Null(Refusal(stations, string.Join('\n', Enumerable.Repeat(fip, Stations.Max))));
        Assert.NotNull(Refusal(stations, string.Join('\n', Enumerable.Repeat(fip, Stations.Max + 1))));
        foreach (var bad in new[] { "FIP", "FIP\tftp://radio.test/fip", "FIP\t", "FIP\thttp://a b", $"{new string('é', 21)}\thttp://radio.test/" })
            Assert.NotNull(Refusal(stations, bad));
        var longest = "Radio\thttp://radio.test/" + new string('a', 200);
        Assert.NotNull(Refusal(stations, string.Join('\n', Enumerable.Repeat(longest.Replace("aaaa", "a&a&"), 12))));
        Assert.Empty(new Order("reboot", "Redémarrer", 30, false, []).Read(new Dictionary<string, string> { ["x"] = "y" }).Data);
    }

    [Fact]
    public void Une_definition_absurde_est_refusee()
    {
        var signal = new Signal("co2", SignalKind.Measure, "CO₂", "ppm", 0, 0, 40_000, false);
        Assert.Null(signal.Check());
        Assert.NotNull((signal with { Code = "CO2" }).Check());
        Assert.NotNull((signal with { Code = "co2.salon" }).Check());
        Assert.NotNull((signal with { Min = 50_000 }).Check());
        Assert.NotNull((signal with { Kind = SignalKind.Event }).Check());
        Assert.NotNull(new Order("x", "X", 1, true, []).Check());
        Assert.NotNull(new Order("x", "X", 30, true, [Text, Text]).Check());
        Assert.NotNull(new Order("x", "X", 30, true, [State with { Choices = [] }]).Check());
        Assert.Null(new Order("x", "X", 30, true, [Text, Level, State]).Check());
        Assert.Null(new Order("x", "X", 30, true, [State with { Choices = [new("300", "5 min")] }]).Check());
        Assert.NotNull(new Order("x", "X", 30, true, [State with { Choices = [new("5 min", "5 min")] }]).Check());
    }

    [Theory]
    [InlineData("temperature", true)]
    [InlineData("temperature.outside", true)]
    [InlineData("temperature.", false)]
    [InlineData(".outside", false)]
    [InlineData("a.b.c", false)]
    public void Un_point_distingue_deux_capteurs(string name, bool valid) => Assert.Equal(valid, DeviceMessages.IsSignal(name));

    [Theory]
    [InlineData("""{ "id": "e1", "type": "motion", "data": { "score": 84, "zone": "porte" } }""", true)]
    [InlineData("""{ "id": "e1", "type": "motion" }""", true)]
    [InlineData("""{ "type": "motion" }""", false)]
    [InlineData("""{ "id": "e1" }""", false)]
    [InlineData("""{ "id": "e1", "type": "motion", "data": { "x": { "y": 1 } } }""", false)]
    public void Un_evenement_est_lu_ou_refuse(string json, bool accepted) =>
        Assert.Equal(accepted, DeviceMessages.ReadReport(Encoding.UTF8.GetBytes(json)).Value is not null);
}

/// <summary>Le catalogue appliqué à ce qui arrive des cartes.</summary>
[Collection(nameof(CloudCollection))]
public class CatalogTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<DeviceKeyView> NewDeviceAsync(HttpClient user)
    {
        var place = await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<PlaceView>();
        return (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Station", place!.Id, null))).Content.ReadFromJsonAsync<DeviceKeyView>())!;
    }

    [Fact]
    public async Task Le_vocabulaire_commun_connait_la_batterie()
    {
        var user = await cloud.NewUserAsync();
        var catalog = (await user.GetFromJsonAsync<CatalogView>("/api/catalog", new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } }))!;
        Assert.Contains(catalog.Signals, s => s is { Code: "battery", Kind: SignalKind.Measure, Unit: "%", Decimals: 0, Min: 0, Max: 100 });
        Assert.Contains(catalog.Signals, s => s is { Code: "battery_voltage", Kind: SignalKind.Measure, Unit: "V", Decimals: 2 });
    }

    [Fact]
    public async Task Une_valeur_impossible_est_ecartee_et_une_grandeur_inconnue_gardee()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 900, ["temperature.outside"] = -4, ["humidity"] = 48, ["radon"] = 12 });
        string[] metrics = [];
        await CloudFixture.UntilAsync(async () =>
        {
            var view = await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json);
            metrics = [.. view!.Latest.Select(l => l.Metric)];
            return metrics.Length > 0;
        }, "les mesures");
        Assert.Equal(["humidity", "radon", "temperature.outside"], metrics.Order());
        await CloudFixture.UntilAsync(() => Task.FromResult(device.WaitingCount == 0), "l'accusé : la carte n'a pas à renvoyer le message");
    }

    [Fact]
    public async Task Un_evenement_annonce_par_la_carte_est_note_une_seule_fois()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.ReportAsync("gas_alarm", new() { ["level"] = "72" }, "alarme-1");
        await device.ReportAsync("gas_alarm", new() { ["level"] = "72" }, "alarme-1");
        await device.ReportAsync("motion", messageId: "mouvement-1");

        List<DeviceEvent> Reported(List<DeviceEvent> all) => [.. all.Where(e => e.Type == EventType.Reported)];
        List<DeviceEvent> events = [];
        await CloudFixture.UntilAsync(async () =>
        {
            events = Reported(await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().Where(e => e.DeviceId == access.DeviceId).ToListAsync()));
            return events.Any(e => e.Signal == "motion");
        }, "les événements");
        Assert.Equal(["gas_alarm", "motion"], events.Select(e => e.Signal).Order());
        Assert.Equal("72", events.Single(e => e.Signal == "gas_alarm").Data["level"]);
        // Du gaz n'est pas une panne de matériel : il reste une alerte parmi les événements.
        using var dashboard = JsonDocument.Parse(await user.GetStringAsync("/api/dashboard"));
        Assert.Equal(0, dashboard.RootElement.GetProperty("problems").GetInt32());
    }

    [Fact]
    public async Task Un_appareil_ne_prend_qu_une_categorie_connue_et_celle_de_la_carte_l_emporte()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user);
        var place = (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json))!.PlaceId;
        Assert.Equal(HttpStatusCode.BadRequest,
            (await user.PutAsJsonAsync($"/api/devices/{access.DeviceId}", new DeviceRequest("Station", place, null, "inconnu"))).StatusCode);
        var catalog = await user.GetFromJsonAsync<JsonElement>("/api/catalog");
        Assert.Equal(15, catalog.GetProperty("categories").GetArrayLength());
        Assert.Contains(catalog.GetProperty("categories").EnumerateArray(),
            c => c.GetProperty("code").GetString() == "watch" && c.GetProperty("icon").GetString() == "bi-smartwatch");

        Assert.True((await user.PutAsJsonAsync($"/api/devices/{access.DeviceId}", new DeviceRequest("Station", place, null, "watch"))).IsSuccessStatusCode);
        var chosen = (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json))!;
        Assert.Equal(("watch", "watch", "bi-smartwatch"), (chosen.Category, chosen.Kind.Category, chosen.Kind.Icon));

        // La carte annonce la sienne : elle passe avant le choix de l'administrateur, qui reste gardé.
        await using var device = cloud.Connectable(access);
        device.Contract = ContractRuleTests.Lamp.Replace("\"maker\": \"Atelier\",", "\"maker\": \"Atelier\", \"category\": \"light\",");
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json))!.Kind.Category == "light",
            "la catégorie de la carte");
        var announced = (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json))!;
        Assert.Equal(("watch", "bi-lightbulb"), (announced.Category, announced.Kind.Icon));
        Assert.Equal("light", (await user.GetFromJsonAsync<CatalogView>("/api/catalog", Json))!.Contracts[access.DeviceId].Category);
    }
}
