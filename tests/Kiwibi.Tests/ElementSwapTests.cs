using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Remplacer une ampoule : tout ce qui citait l'ancienne vise la nouvelle.</summary>
[Collection(nameof(CloudCollection))]
public class ElementSwapTests(CloudFixture cloud)
{
    private const string Salon = "a4c138963672c25b", New = "0017880104abcd12";

    /// <summary>Ce qui raconte le passé, ou ce que dit la carte : l'ancienne ampoule y garde son nom.</summary>
    private static readonly string[] Past = ["Devices", "Events", "Commands", "ElementChanges", "Alerts", "SettingChanges", "ScheduleRuns", "WebhookDeliveries"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} : {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static ScenarioStep Lamp(string device, string code, string value, string element = Salon) =>
        new(device, $"light.{code}", new() { ["value"] = value, [Elements.DataKey] = element });

    /// <summary>Chaque table et chaque colonne de la base où cet identifiant est encore écrit pour ce compte.</summary>
    private static async Task<List<string>> WrittenAsync(KiwibiDbContext db, Guid account)
    {
        var columns = await db.Database.SqlQuery<string>($"""
            SELECT c.table_name || '.' || c.column_name AS "Value" FROM information_schema.columns c JOIN information_schema.tables t USING (table_schema, table_name)
            WHERE c.table_schema = 'public' AND t.table_type = 'BASE TABLE' AND c.data_type IN ('text', 'character varying', 'jsonb', 'ARRAY')
              AND EXISTS (SELECT 1 FROM information_schema.columns a WHERE a.table_schema = 'public' AND a.table_name = c.table_name AND a.column_name = 'AccountId')
              AND NOT EXISTS (SELECT 1 FROM pg_inherits i JOIN pg_class p ON p.oid = i.inhrelid WHERE p.relname = c.table_name)
            """).ToListAsync();
        var found = new List<string>();
        foreach (var column in columns)
        {
            var parts = column.Split('.');
            var sql = $"""SELECT count(*)::int AS "Value" FROM "{parts[0]}" WHERE "AccountId" = '{account}' AND "{parts[1]}"::text LIKE '%{Salon}%'""";
            if (await db.Database.SqlQueryRaw<int>(sql).SingleAsync() > 0) found.Add(column);
        }
        return found;
    }

    [Fact]
    public async Task Tout_ce_qui_citait_l_ancienne_ampoule_vise_la_nouvelle()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements.Count == 2, "les ampoules");

        var account = Guid.Empty;
        await cloud.AsAccountOfAsync(id, async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var author = await db.Memberships.Select(m => m.UserId).FirstAsync();
            account = await db.Devices.Where(d => d.Id == id).Select(d => d.AccountId).SingleAsync();
            var room = new Room { PlaceId = place, Name = "Salon", Icon = "sofa" };
            db.Rooms.Add(room);
            db.ElementRooms.Add(new ElementRoom { DeviceId = id, Element = Salon, RoomId = room.Id });
            db.Favorites.Add(new Favorite { UserId = author, DeviceId = id, Type = "light", Element = Salon });
            db.Favorites.Add(new Favorite { UserId = author, DeviceId = id, Type = "light", Element = New });
            db.Scenes.Add(new Scene { PlaceId = place, Name = "Film", Icon = "film", Steps = [Lamp(id, "on", "on"), Lamp(id, "color", "ff8800")], Last = new SceneRun(now, [new([Lamp(id, "on", "on")], [Lamp(id, "on", "off")])]) });
            // Dans la corbeille : il doit revenir en visant la nouvelle.
            db.Scenes.Add(new Scene { PlaceId = place, Name = "Jetée", Icon = "moon", Steps = [Lamp(id, "on", "off")], DeletedAt = now });
            var scenario = new Scenario
            {
                Name = "Le soir", DeviceId = id, Kind = AlertKind.State, Signal = "light.on", State = "on", Element = Salon, CreatedBy = author, Enabled = false,
                Conditions = [new(id, AlertKind.State, "light.on", State: "off", Element: Salon)],
                Steps = [Lamp(id, "brightness", "20"), Lamp(id, "on", "on", Elements.All)], ReturnStep = Lamp(id, "on", "off"),
            };
            db.Scenarios.Add(scenario);
            db.ScenarioRuns.Add(new ScenarioRun { ScenarioId = scenario.Id, At = now, Steps = [], Rest = new ScenarioRest([Lamp(id, "on", "off")], null, 0) });
            db.Schedules.Add(new Schedule { DeviceId = id, Type = "light.on", Data = Lamp(id, "on", "off").Data!, Days = "1234567", TimeZone = "Europe/Paris", CreatedBy = author, Enabled = false });
            db.Schedules.Add(new Schedule { DeviceId = id, Type = "light.on", Data = Lamp(id, "on", "off").Data!, Undoes = Lamp(id, "on", "on").Data!, TimeZone = "Europe/Paris", CreatedBy = author, NextAt = now.AddHours(5) });
            db.AlertRules.Add(new AlertRule { Name = "Restée allumée", DeviceId = id, Kind = AlertKind.State, Signal = "light.on", State = "on", Element = Salon, Enabled = false });
            db.AlertRules.Add(new AlertRule
            {
                Name = "Aucun signe", PlaceId = place, Kind = AlertKind.Silence, Enabled = false,
                Silence = new SilenceWatch(new(8, 0), new(20, 0), "Europe/Paris", [new Sign(id, "light.on", Salon).Key], "moi", now),
            });
            db.WallScreens.Add(new WallScreen { Name = "Entrée", UserId = author, ManagedBy = author, Widgets = [new(WidgetKind.Button, DeviceId: id, Type: "light", Element: Salon)] });
            db.Passes.Add(new Pass { Name = "Nièce", UserId = author, GivenBy = author, PlaceId = place, StartsAt = now, EndsAt = now.AddDays(1), Things = [new(WidgetKind.Button, DeviceId: id, Type: "light", Element: Salon)] });
            await db.SaveChangesAsync();
        });
        // L'essai doit remplir chaque endroit : sinon il ne prouverait rien de celui qui manque.
        var before = (await cloud.QueryAsync(db => WrittenAsync(db, account))).FindAll(c => !Past.Contains(c.Split('.')[0]));
        Assert.Equal(["AlertRules.Element", "AlertRules.Silence", "ElementRooms.Element", "Favorites.Element", "Passes.Things", "ScenarioRuns.Rest", "Scenarios.Conditions",
            "Scenarios.Element", "Scenarios.ReturnStep", "Scenarios.Steps", "Scenes.Last", "Scenes.Steps", "Schedules.Data", "Schedules.Undoes", "WallScreens.Widgets"], before.Order(StringComparer.Ordinal));

        var look = await ReadAsync<ElementSwapView>(user.GetAsync($"/api/devices/{id}/elements/{Salon}/replacement"));
        Assert.True(look is { Room: true, Candidates: [{ Id: New, Uses: 1 }] });
        Assert.Equal((1, 1, 1, 1), (look.Uses[CardUseKind.Scene], look.Uses[CardUseKind.Schedule], look.Uses[CardUseKind.Wall], look.Uses[CardUseKind.Pass]));

        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync($"/api/devices/{id}/elements/{Salon}/replacement", new ElementSwapRequest(Salon))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await cloud.NewUserAsync()).PostAsJsonAsync($"/api/devices/{id}/elements/{Salon}/replacement", new ElementSwapRequest(New))).StatusCode);
        Assert.True((await ReadAsync<ElementSwapped>(user.PostAsJsonAsync($"/api/devices/{id}/elements/{Salon}/replacement", new ElementSwapRequest(New)))).Renamed);

        Assert.Empty((await cloud.QueryAsync(db => WrittenAsync(db, account))).FindAll(c => !Past.Contains(c.Split('.')[0])));
        await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements.Single(e => e.Id == New).Name == "Salon", "le nom repris");
        await cloud.AsAccountOfAsync(id, async db =>
        {
            Assert.Single(await db.Favorites.ToListAsync());
            // « Toutes les ampoules » n'a pas bougé.
            Assert.Equal([New, Elements.All], (await db.Scenarios.SingleAsync()).Steps.Select(s => s.Data![Elements.DataKey]));
            Assert.Single(await db.Schedules.ToListAsync());
        });
    }
}
