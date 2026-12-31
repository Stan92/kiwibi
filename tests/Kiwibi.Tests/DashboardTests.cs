using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Dashboard;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class DashboardTests(CloudFixture cloud)
{
    private static async Task<T> CreateAsync<T>(HttpClient user, string url, object body)
    {
        var response = await user.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Les_premiers_pas_suivent_le_branchement_et_disparaissent_quand_une_carte_est_vue()
    {
        var boss = await cloud.NewUserAsync();
        Task<FirstStepsView?> StepsAsync(HttpClient who) => who.GetFromJsonAsync<DashboardView>("/api/dashboard").ContinueWith(t => t.Result!.FirstSteps);

        Assert.Equal(new FirstStepsView(false, null), await StepsAsync(boss));
        var place = await CreateAsync<PlaceView>(boss, "/api/places", new PlaceRequest("Maison", null));
        Assert.Equal(new FirstStepsView(true, null), await StepsAsync(boss));
        await CreateAsync<DeviceKeyView>(boss, "/api/devices", new DeviceRequest("Ancienne", place.Id, null));
        var access = await CreateAsync<DeviceKeyView>(boss, "/api/devices", new DeviceRequest("Lampe", place.Id, null));
        Assert.Equal(new FirstStepsView(true, new WaitingDeviceView(access.DeviceId, "Lampe")), await StepsAsync(boss));

        // Un simple utilisateur ne peut ni créer de lieu ni ajouter d'appareil : il n'a pas ces étapes.
        var member = await cloud.MemberAsync(boss, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place.Id);
        Assert.Null(await StepsAsync(member));

        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => await StepsAsync(boss) is null, "la carte vue");
    }

    /// <summary>Un appareil relié et déjà vu, comme si sa carte avait parlé.</summary>
    private async Task<string> SeenAsync(HttpClient user, Guid place, string name, bool online, DateTimeOffset at, Guid? room = null)
    {
        var id = (await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest(name, place, null, RoomId: room))).DeviceId;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Online, online).SetProperty(d => d.LastSeenAt, at).SetProperty(d => d.FirstSeenAt, at)));
        return id;
    }

    private Task MeasureAsync(string device, string metric, double value, DateTimeOffset at) => cloud.QueryAsync(db =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At")
            SELECT "AccountId", "Id", {metric}, {value}, {at} FROM "Devices" WHERE "Id" = {device}
            """));

    private static async Task<DashboardView> ReadAsync(HttpClient user) => (await user.GetFromJsonAsync<DashboardView>("/api/dashboard", Json))!;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    [Fact]
    public async Task L_accueil_signale_un_appareil_muet_depuis_une_heure_sauf_s_il_est_eteint_expres()
    {
        var user = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var now = DateTimeOffset.UtcNow;
        await SeenAsync(user, place.Id, "Salon", true, now);
        await SeenAsync(user, place.Id, "Redémarre", false, now.AddMinutes(-50));
        var silent = await SeenAsync(user, place.Id, "Garage", false, now.AddMinutes(-70));
        await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest("Neuf", place.Id, null));   // jamais branché

        var view = await ReadAsync(user);
        Assert.Equal((3, 1), (view.Expected, view.Answering));
        Assert.Equal(["Garage"], view.Watch.Offline.Select(d => d.Name));
        // Un autre compte n'en sait rien, et ne peut rien en dire.
        var stranger = await cloud.NewUserAsync();
        Assert.Empty((await ReadAsync(stranger)).Watch.Offline);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/devices/{silent}/expected-offline", null)).StatusCode);
        var member = await cloud.MemberAsync(user, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/devices/{silent}/expected-offline", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/devices/{silent}/expected-offline", null)).StatusCode);
        view = await ReadAsync(user);
        Assert.Equal((2, 1), (view.Expected, view.Answering));
        Assert.Empty(view.Watch.Offline);
        Assert.Equal(1, Assert.Single(view.Rooms).Offline);   // celui qui redémarre, seulement
    }

    [Fact]
    public async Task C_est_voulu_s_efface_au_retour_de_la_carte()
    {
        var user = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var access = await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest("Guirlande", place.Id, null));
        Task<bool> ExpectedAsync() => cloud.QueryAsync(db =>
            db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId).Select(d => d.OffExpected).SingleAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/devices/{access.DeviceId}/expected-offline", null)).StatusCode);
        Assert.True(await ExpectedAsync());

        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => !await ExpectedAsync(), "le retour de la carte");
        // En ligne, il n'y a rien à excuser.
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/devices/{access.DeviceId}/expected-offline", null)).StatusCode);
        Assert.False(await ExpectedAsync());
    }

    [Fact]
    public async Task Une_piece_montre_la_mesure_la_plus_recente_et_ce_qui_s_y_allume()
    {
        var user = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var living = await CreateAsync<RoomView>(user, "/api/rooms", new RoomRequest(place.Id, "Salon"));
        var bedroom = await CreateAsync<RoomView>(user, "/api/rooms", new RoomRequest(place.Id, "Chambre"));
        await CreateAsync<RoomView>(user, "/api/rooms", new RoomRequest(place.Id, "Vide"));
        var now = DateTimeOffset.UtcNow;
        var old = await SeenAsync(user, place.Id, "Ancien", false, now.AddHours(-3), living.Id);
        var recent = await SeenAsync(user, place.Id, "Récent", true, now, living.Id);
        var gateway = await SeenAsync(user, place.Id, "Passerelle", true, now, living.Id);
        await MeasureAsync(old, "temperature", 30, now.AddHours(-3));
        await MeasureAsync(recent, "temperature", 20.5, now);
        await MeasureAsync(old, "humidity", 60, now.AddHours(-3));
        await MeasureAsync(old, "battery", 7, now.AddHours(-3));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == recent).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch", "volume" })
            .SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "on", ["volume"] = "3" })));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == gateway).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Elements, new List<Element>
            {
                new("porte", "door", "Porte", true, new() { ["contact"] = "open", ["battery"] = "9" }),
                new("chevet", "light", "Chevet", true, new() { ["on"] = "off" }),
                new("plafond", "light", "Plafonnier", true, new() { ["on"] = "on" }),
            })));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(bedroom.Id, "chevet"));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(living.Id, "porte"));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(living.Id, "plafond"));

        var view = await ReadAsync(user);
        Assert.Equal(2, view.Rooms.Count);   // rien pour une pièce vide
        var card = view.Rooms.Single(r => r.RoomId == living.Id);
        // Jamais une moyenne ; une ancienne mesure garde son heure.
        Assert.Equal([("temperature", 20.5), ("humidity", 60)], card.Readings.Select(r => (r.Metric, r.Value)));
        Assert.True(card.Readings[1].At < now.AddHours(-2));
        // Ce qui s'allume d'abord, puis ce qui se lit.
        Assert.Equal(["Plafonnier", "Récent", "Porte"], card.Things.Select(t => t.Name));
        Assert.Equal([null, true, null], card.Things.Select(t => t.On));
        Assert.Equal((2, 1), (card.Others, card.Offline));   // l'ancien et la passerelle elle-même
        Assert.Equal("Chevet", Assert.Single(view.Rooms.Single(r => r.RoomId == bedroom.Id).Things).Name);
        Assert.Equal([("Ancien", 7), ("Porte", 9)], view.Watch.Batteries.Select(b => (b.Name, b.Percent)));
    }

    [Fact]
    public async Task Une_porte_dit_la_derniere_chose_annoncee()
    {
        var user = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var now = DateTimeOffset.UtcNow;
        var (door, mute) = (await SeenAsync(user, place.Id, "Porte", true, now), await SeenAsync(user, place.Id, "Trappe", true, now));
        await SeenAsync(user, place.Id, "Sonde", true, now);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == door || d.Id == mute)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Category, "contact")));
        foreach (var (device, signal, at) in new[]
                 { (door, "door_opened", now.AddHours(-2)), (door, "door_closed", now.AddHours(-1)), (door, "restarted", now), (mute, "door_opened", now.AddDays(-40)) })
            await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "Type", "Signal", "Data", "At")
                SELECT {Guid.NewGuid()}, "AccountId", "Id", 'Reported', {signal}, jsonb_build_object(), {at} FROM "Devices" WHERE "Id" = {device}
                """));

        var card = Assert.Single((await ReadAsync(user)).Rooms);
        Assert.Equal(["Porte", "Trappe"], card.Things.Select(t => t.Name));
        // Ni son redémarrage, ni ce qui date de plus d'un mois.
        Assert.Equal(["door_closed", null], card.Things.Select(t => t.Last?.Signal));
        Assert.All(card.Things, t => Assert.False(t.Switches));
        Assert.Equal(1, card.Others);   // la sonde : ses mesures sont déjà en tête de la carte
    }

    [Fact]
    public async Task Eteindre_une_piece_n_eteint_que_ses_lumieres_allumees_et_joignables()
    {
        var user = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var living = await CreateAsync<RoomView>(user, "/api/rooms", new RoomRequest(place.Id, "Salon"));
        var bedroom = await CreateAsync<RoomView>(user, "/api/rooms", new RoomRequest(place.Id, "Chambre"));
        var now = DateTimeOffset.UtcNow;
        async Task<string> SwitchAsync(string name, string category, bool online = true, string state = "on")
        {
            var id = await SeenAsync(user, place.Id, name, online, now, living.Id);
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Category, category).SetProperty(d => d.Capabilities, new[] { "switch" })
                .SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = state })));
            return id;
        }
        await SwitchAsync("Lampadaire", "light");
        await SwitchAsync("Applique", "light", state: "off");
        await SwitchAsync("Guirlande", "light", online: false);
        await SwitchAsync("Congélateur", "plug");
        var gateway = await SeenAsync(user, place.Id, "Passerelle", true, now, living.Id);
        var contract = DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(ElementRuleTests.Gateway)).Value;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == gateway).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Contract, contract).SetProperty(d => d.Elements, new List<Element>
            {
                new("plafond", "light", "Plafonnier", true, new() { ["on"] = "on" }),
                new("mur", "light", "Coupée au mur", false, new() { ["on"] = "on" }),
                new("chevet", "light", "Chevet", true, new() { ["on"] = "on" }),
            })));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(bedroom.Id, "chevet"));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(living.Id, "mur"));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(living.Id, "plafond"));

        var card = (await ReadAsync(user)).Rooms.Single(r => r.RoomId == living.Id);
        Assert.Equal((5, 2), (card.Lights, card.Lit));

        var member = await cloud.MemberAsync(user, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/dashboard/lights-out", new LightsOutRequest(place.Id, living.Id))).StatusCode);
        var stranger = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync("/api/dashboard/lights-out", new LightsOutRequest(place.Id, living.Id))).StatusCode);

        var sent = await CreateAsync<LightsOutView>(user, "/api/dashboard/lights-out", new LightsOutRequest(place.Id, living.Id));
        Assert.Equal(["Lampadaire", "Plafonnier"], sent.Sent.Select(s => s.Name));
        Assert.Empty(sent.Missed);
        var orders = await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => sent.Sent.Select(s => s.Command).Contains(c.Id))
            .OrderBy(c => c.Id).ToListAsync());
        Assert.Equal([("switch", null), ("light.on", "plafond")], orders.Select(c => (c.Type, c.Data.GetValueOrDefault("element"))));
        Assert.All(orders, c => Assert.Contains("off", c.Data.Values));

        var asked = string.Join('&', sent.Sent.Select(s => $"id={s.Command}"));
        Assert.Equal(2, (await user.GetFromJsonAsync<List<CommandStateView>>($"/api/commands?{asked}", Json))!.Count);
        Assert.Empty((await stranger.GetFromJsonAsync<List<CommandStateView>>($"/api/commands?{asked}", Json))!);
    }

    [Fact]
    public async Task Les_problemes_se_comptent_comme_leur_liste_et_un_scenario_suspendu_se_signale_a_qui_peut_le_reprendre()
    {
        var user = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var now = DateTimeOffset.UtcNow;
        var id = await SeenAsync(user, place.Id, "Grenier", false, now.AddHours(-2));
        await cloud.QueryAsync(async db =>
        {
            foreach (var (type, at) in new[]
                     { (EventType.Offline, now), (EventType.CommandExpired, now), (EventType.Online, now), (EventType.Offline, now.AddDays(-2)) })
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "Type", "Data", "At")
                    SELECT {Guid.NewGuid()}, "AccountId", "Id", {type.ToString()}, jsonb_build_object(), {at}
                    FROM "Devices" WHERE "Id" = {id}
                    """);
            return 0;
        });
        Assert.Equal(2, (await ReadAsync(user)).Problems);
        // La liste montre ce que le chiffre compte.
        using var problems = JsonDocument.Parse(await user.GetStringAsync("/api/events?problems=true"));
        Assert.Equal(["commandExpired", "offline"],
            problems.RootElement.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("type").GetString()).Order());

        // Une alerte cite déjà cet appareil : il n'est pas signalé deux fois.
        Assert.True((await user.PostAsJsonAsync("/api/alert-rules", new { name = "Absent", placeId = place.Id, kind = "offline", minutes = 5 })).IsSuccessStatusCode);
        await cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(now, CancellationToken.None);
        var watch = (await ReadAsync(user)).Watch;
        Assert.Equal("Grenier", Assert.Single(watch.Alerts).DeviceName);
        Assert.Empty(watch.Offline);

        var saved = await user.PostAsJsonAsync("/api/scenarios", new ScenarioRequest(
            "Trop froid", id, AlertKind.Offline, null, null, null, 5, null, [new(null, null, null, new(null, "Il ne répond plus"))], null, true), Json);
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        Assert.Empty((await ReadAsync(user)).Watch.Scenarios);
        await cloud.QueryAsync(db => db.Scenarios.IgnoreQueryFilters().Where(x => x.DeviceId == id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.Enabled, false).SetProperty(y => y.Suspended, "Trop de départs.")));
        Assert.Equal(("Trop froid", "Trop de départs."), Assert.Single((await ReadAsync(user)).Watch.Scenarios) is var one ? (one.Name, one.Reason) : default);
        var member = await cloud.MemberAsync(user, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place.Id);
        Assert.Empty((await ReadAsync(member)).Watch.Scenarios);
    }
}
