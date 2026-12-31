using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Pauses;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Schedules;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Mettre ses automatismes en pause, et ne les laisser partir que si un autre appareil le permet.</summary>
[Collection(nameof(CloudCollection))]
public partial class PauseAndConditionTests(CloudFixture cloud)
{
    private const string Window = "24d660fffe000001";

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
        Assert.True(expected == response.StatusCode, $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<Guid> PlaceAsync(HttpClient user, string name = "Maison") =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name) =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));

    private static Task<DeviceView> OfAsync(HttpClient user, string device) => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{device}"));

    private async Task<global::Kiwibi.Simulator.SimulatedDevice> PlugAsync(HttpClient user, DeviceKeyView access, string? contract = null)
    {
        var card = cloud.Connectable(access);
        if (contract is not null) card.Contract = contract;
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await OfAsync(user, access.DeviceId)).Online, "le passage en ligne");
        return card;
    }

    private static async Task MeasureAsync(HttpClient user, global::Kiwibi.Simulator.SimulatedDevice card, string device, double value)
    {
        await card.MeasureAsync(new() { ["temperature"] = value });
        await CloudFixture.UntilAsync(async () => (await OfAsync(user, device)).Latest.Any(l => l.Value == value), "la mesure");
    }

    private static ScenarioStep Turn(string device, string state = "on") => new(device, "switch", new() { ["state"] = state });

    private static ScenarioRequest Heat(string sensor, string lamp, params ScenarioCondition[] conditions) => new(
        "Trop chaud", sensor, AlertKind.Measure, "temperature", Comparison.Above, 30, 0, null, [Turn(lamp)], new(25, Turn(lamp, "off")), true, Conditions: conditions);

    private static Task<HttpResponseMessage> SaveAsync(HttpClient user, ScenarioRequest scenario) => user.PostAsJsonAsync("/api/scenarios", scenario, Json);

    private static async Task<ScenarioView> OnlyAsync(HttpClient user) =>
        Assert.Single((await ReadAsync<AutomationsView>(user.GetAsync("/api/automations"))).Scenarios);

    private Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScenarioRunner>().RunAsync(now, CancellationToken.None);

    private Task<List<string>> SentAsync(string device) => cloud.QueryAsync(async db =>
        (await db.Commands.IgnoreQueryFilters().AsNoTracking().Where(c => c.DeviceId == device).OrderBy(c => c.Id).ToListAsync())
        .ConvertAll(c => c.Data["state"]));

    private static Task<HttpResponseMessage> PauseAsync(HttpClient user, Guid? place, DateTimeOffset? until) =>
        user.PutAsJsonAsync("/api/pauses", new PauseRequest(place, until));

    private static Task<List<PauseView>> PausesAsync(HttpClient user) => ReadAsync<List<PauseView>>(user.GetAsync("/api/pauses"));

    [Fact]
    public async Task En_pause_rien_ne_part_mais_ce_qui_a_commence_se_termine()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var fan = await PlugAsync(user, lamp);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId)));
        await MeasureAsync(user, thermometer, sensor.DeviceId, 32);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(now);
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));

        // La commande de retour part quand même : rien ne reste allumé.
        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(user, null, now.AddHours(1)));
        await MeasureAsync(user, thermometer, sensor.DeviceId, 20);
        await RunAsync(now.AddMinutes(2));
        Assert.Equal(["on", "off"], await SentAsync(lamp.DeviceId));

        await MeasureAsync(user, thermometer, sensor.DeviceId, 33);
        await RunAsync(now.AddMinutes(4));
        Assert.Equal(2, (await SentAsync(lamp.DeviceId)).Count);
        // La pause finie, il fait toujours trop chaud : il part, sans que personne ne la termine.
        await MeasureAsync(user, thermometer, sensor.DeviceId, 34);
        await cloud.QueryAsync(db => db.LatestValues.IgnoreQueryFilters().Where(l => l.DeviceId == sensor.DeviceId)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.At, now.AddMinutes(50))));
        await RunAsync(now.AddMinutes(61));
        Assert.Equal(["on", "off", "on"], await SentAsync(lamp.DeviceId));
    }

    [Fact]
    public async Task Une_pause_vaut_pour_ses_lieux_seulement_et_garde_son_auteur()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss), await PlaceAsync(boss, "Bureau"));
        async Task<HttpClient> InviteAsync(MemberRole role)
        {
            var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync(
                "/api/users", new AddUserRequest("Camille", $"{Guid.NewGuid():N}@example.com", role, [home]), Json));
            var client = cloud.CreateClient();
            await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync("/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
            return client;
        }
        var (admin, reader) = (await InviteAsync(MemberRole.Administrator), await InviteAsync(MemberRole.User));
        var soon = DateTimeOffset.UtcNow.AddHours(3);

        await StatusAsync(HttpStatusCode.Forbidden, PauseAsync(reader, null, soon));
        await StatusAsync(HttpStatusCode.NotFound, PauseAsync(admin, office, soon));
        await StatusAsync(HttpStatusCode.BadRequest, PauseAsync(boss, null, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await StatusAsync(HttpStatusCode.BadRequest, PauseAsync(boss, null, DateTimeOffset.UtcNow.AddDays(40)));
        Assert.Empty(await PausesAsync(boss));

        // « Tous mes lieux », pour cette personne, n'est que le sien.
        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(admin, null, soon));
        var pause = Assert.Single(await PausesAsync(boss));
        Assert.Equal((home, "Maison", "Camille"), (pause.PlaceId, pause.PlaceName, pause.By));
        Assert.Single(await PausesAsync(reader));

        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(boss, null, soon));
        Assert.Equal(["Bureau", "Maison"], (await PausesAsync(boss)).Select(p => p.PlaceName));
        Assert.Single(await PausesAsync(admin));
        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(boss, office, null));
        Assert.Equal("Maison", Assert.Single(await PausesAsync(boss)).PlaceName);
        Assert.Empty(await PausesAsync(await cloud.NewUserAsync()));
    }

    [Fact]
    public async Task Une_programmation_en_pause_laisse_passer_sa_fois_et_le_calendrier_le_montre()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var lamp = await DeviceAsync(user, place, "Lampe");
        await using var card = await PlugAsync(user, lamp);
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync($"/api/devices/{lamp.DeviceId}/schedules",
            new ScheduleRequest("switch", new() { ["state"] = "on" }, null, "1234567", "22:00", "Europe/Paris"), Json));
        async Task<ScheduleView> ScheduleAsync() => Assert.Single(await ReadAsync<List<ScheduleView>>(user.GetAsync($"/api/devices/{lamp.DeviceId}/schedules")));
        var first = (await ScheduleAsync()).NextAt!.Value;
        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(user, place, first.AddHours(1)));

        async Task<List<CalendarTime>> TimesAsync() => (await ReadAsync<ScheduleCalendar>(user.GetAsync(
            $"/api/schedules/calendar?from={Uri.EscapeDataString(first.AddHours(-1).ToString("O"))}&to={Uri.EscapeDataString(first.AddHours(26).ToString("O"))}"))).Times;
        Assert.Equal([CalendarState.Held, CalendarState.Coming], (await TimesAsync()).Select(t => t.State));

        await cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(first.AddSeconds(5), CancellationToken.None);
        Assert.Empty(await SentAsync(lamp.DeviceId));
        var schedule = await ScheduleAsync();
        Assert.Equal((true, ScheduleResult.Held), (schedule.Enabled, schedule.LastResult));
        Assert.True(schedule.NextAt > first);
        Assert.Equal(CalendarState.Held, (await TimesAsync())[0].State);
    }

    [Fact]
    public async Task Seulement_si_un_autre_appareil_le_permet_et_sinon_rien_ne_part()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp, contact, outside) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"),
            await DeviceAsync(user, place, "Fenêtres"), await DeviceAsync(user, place, "Jardin"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var fan = await PlugAsync(user, lamp);
        await using var garden = await PlugAsync(user, outside);
        await using var windows = cloud.Connectable(contact);
        windows.Contract = ElementRuleTests.Doors;
        Element State(string? value) => new(Window, "door", "Fenêtre", true, value is null ? [] : new() { ["contact"] = value });
        windows.Elements.Add(State("open"));
        await windows.ConnectAsync();
        async Task SayAsync(string? value)
        {
            lock (windows.Elements) windows.Elements[0] = State(value);
            await windows.PublishElementsAsync(CancellationToken.None);
            await CloudFixture.UntilAsync(async () => (await OfAsync(user, contact.DeviceId)).Elements is [var e] && e.State?.GetValueOrDefault("contact") == value, "la fenêtre");
        }
        await SayAsync("open");
        await MeasureAsync(user, garden, outside.DeviceId, 12);

        var closed = new ScenarioCondition(contact.DeviceId, AlertKind.State, "door.contact", State: "closed", Element: Window);
        var cool = new ScenarioCondition(outside.DeviceId, AlertKind.Measure, "temperature", Comparison.Below, 20);
        foreach (var bad in new[]
                 {
                     closed with { Element = null }, closed with { State = "ajar" }, closed with { DeviceId = "absent" }, closed with { DeviceId = null },
                     closed with { Kind = AlertKind.Offline }, cool with { Threshold = null }, cool with { Signal = "licornes" },
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId, bad)));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId, cool, cool, cool, cool)));
        // Hors ligne, l'appareil surveillé ne peut plus rien dire de lui-même.
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, new(
            "Muette", outside.DeviceId, AlertKind.Offline, null, null, null, 10, null, [Turn(lamp.DeviceId)], null, true, Conditions: [cool])));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId, closed, cool)));
        Assert.Equal([closed, cool], (await OnlyAsync(user)).Conditions!);

        // Trop chaud, mais la fenêtre est ouverte ; puis on n'en sait rien : rien ne part.
        await MeasureAsync(user, thermometer, sensor.DeviceId, 32);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(now);
        await SayAsync(null);
        await RunAsync(now.AddMinutes(2));
        Assert.Empty(await SentAsync(lamp.DeviceId));
        // Fermée, mais il fait trop chaud dehors : il faut que tout soit vrai.
        await MeasureAsync(user, garden, outside.DeviceId, 26);
        await SayAsync("closed");
        await RunAsync(now.AddMinutes(4));
        Assert.Empty(await SentAsync(lamp.DeviceId));
        await MeasureAsync(user, garden, outside.DeviceId, 15);
        await RunAsync(now.AddMinutes(6));
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));

        // Le retour ne demande rien à la fenêtre.
        await SayAsync("open");
        await MeasureAsync(user, thermometer, sensor.DeviceId, 20);
        await RunAsync(now.AddMinutes(8));
        Assert.Equal(["on", "off"], await SentAsync(lamp.DeviceId));

        // L'appareil d'une condition disparaît : le scénario s'arrête et le dit, il ne part pas sans elle.
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/devices/{contact.DeviceId}"));
        await MeasureAsync(user, thermometer, sensor.DeviceId, 33);
        await RunAsync(now.AddMinutes(10));
        Assert.Equal(2, (await SentAsync(lamp.DeviceId)).Count);
        var stopped = await OnlyAsync(user);
        Assert.False(stopped.Enabled);
        Assert.Contains("Seulement si", stopped.Suspended);
    }
}
