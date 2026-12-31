using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Application.Trash;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les lumières d'une pièce, ou une ambiance, commandées par une programmation ou un scénario.</summary>
[Collection(nameof(CloudCollection))]
public sealed class RoomAutomationTests(CloudFixture cloud)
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
        Assert.True(expected == response.StatusCode, $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static Dictionary<string, string> Turn(string value) => new() { ["lights"] = value };
    private static ScheduleRequest Evening(RoomTarget room, string value = "off") => new("lights", Turn(value), null, "1234567", "23:00", "Europe/Paris", Room: room);
    private static ScenarioStep Step(RoomTarget room, string value = "off") => new(null, "lights", Turn(value), Room: room);

    private sealed record Home(HttpClient User, Guid Place, Guid Living, Guid Bedroom, Guid Cellar, string Gateway, string Lamp);

    /// <summary>
    /// Au salon : une lampe allumée, une autre éteinte, une prise allumée, et une passerelle qui porte un plafonnier allumé,
    /// une ampoule coupée au mur, et celle de la chambre. Rien à la cave.
    /// </summary>
    private async Task<Home> HomeAsync()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        async Task<Guid> RoomAsync(string name) => (await ReadAsync<RoomView>(user.PostAsJsonAsync("/api/rooms", new RoomRequest(place, name)))).Id;
        var (living, bedroom, cellar) = (await RoomAsync("Salon"), await RoomAsync("Chambre"), await RoomAsync("Cave"));
        async Task<string> DeviceAsync(string name, string category, string? state)
        {
            var id = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null, RoomId: living)))).DeviceId;
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Online, true).SetProperty(d => d.LastSeenAt, DateTimeOffset.UtcNow).SetProperty(d => d.FirstSeenAt, DateTimeOffset.UtcNow)
                .SetProperty(d => d.Category, category).SetProperty(d => d.Capabilities, state == null ? Array.Empty<string>() : new[] { "switch" })
                .SetProperty(d => d.State, state == null ? new() : new Dictionary<string, string> { ["switch"] = state })));
            return id;
        }
        var lamp = await DeviceAsync("Lampadaire", "light", "on");
        await DeviceAsync("Applique", "light", "off");
        await DeviceAsync("Congélateur", "plug", "on");
        var gateway = await DeviceAsync("Passerelle", "gateway", null);
        var contract = DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(ElementRuleTests.Gateway)).Value;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == gateway).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Contract, contract).SetProperty(d => d.Elements, new List<Element>
            {
                new("plafond", "light", "Plafonnier", true, new() { ["on"] = "on" }),
                new("mur", "light", "Coupée au mur", false, new() { ["on"] = "off" }),
                new("chevet", "light", "Chevet", true, new() { ["on"] = "on" }),
            })));
        foreach (var (lampId, room) in new[] { ("plafond", living), ("mur", living), ("chevet", bedroom) })
            await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(room, lampId)));
        return new(user, place, living, bedroom, cellar, gateway, lamp);
    }

    private static async Task<List<ScheduleView>> SchedulesAsync(Home home) => (await AutomationsAsync(home)).Schedules;
    private static Task<AutomationsView> AutomationsAsync(Home home) => ReadAsync<AutomationsView>(home.User.GetAsync("/api/automations"));

    private Task PlanAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(now, CancellationToken.None);

    /// <summary>« Lampadaire off », « plafond off » : ce qui est parti dans ce lieu, dans l'ordre.</summary>
    private Task<List<string>> SentAsync(Home home) => cloud.QueryAsync(async db =>
        (await db.Commands.IgnoreQueryFilters().AsNoTracking().Join(db.Devices.IgnoreQueryFilters().Where(d => d.PlaceId == home.Place), c => c.DeviceId, d => d.Id,
            (c, d) => new { c.Id, d.Name, c.Data }).OrderBy(c => c.Id).ToListAsync())
        .ConvertAll(c => $"{c.Data.GetValueOrDefault("element") ?? c.Name} {c.Data.First(d => d.Key != "element").Value}"));

    private Task AnswerAsync(Home home) => cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => db.Devices.IgnoreQueryFilters().Any(d => d.Id == c.DeviceId && d.PlaceId == home.Place))
        .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommandStatus.Done)));

    [Fact]
    public async Task A_l_heure_dite_seules_les_lumieres_allumees_de_la_piece_s_eteignent()
    {
        var home = await HomeAsync();
        var room = new RoomTarget(home.Place, home.Living);
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(room), Json));
        var planned = Assert.Single(await SchedulesAsync(home));
        Assert.Equal((null, room, "lights", "off"), (planned.DeviceId, planned.Room, planned.Type, planned.Data["lights"]));

        // La prise n'est pas une lumière, l'ampoule coupée au mur est déjà éteinte, et le chevet a sa pièce à lui.
        var at = planned.NextAt!.Value;
        await PlanAsync(at.AddSeconds(5));
        await PlanAsync(at.AddSeconds(15));
        Assert.Equal(["Lampadaire off", "plafond off"], await SentAsync(home));
        await AnswerAsync(home);
        await PlanAsync(at.AddSeconds(30));
        Assert.Equal((ScheduleResult.Done, null), (Assert.Single(await SchedulesAsync(home)) is var done ? (done.LastResult, done.LastError) : default));

        // Rangée là depuis, une lampe est comprise ; tout éteint, rien ne part, et cela se dit.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/devices/{home.Gateway}/room", new InRoomRequest(home.Living, "chevet")));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == home.Lamp)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off" })));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == home.Gateway).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Elements, new List<Element> { new("plafond", "light", "Plafonnier", true, new() { ["on"] = "off" }), new("chevet", "light", "Chevet", true, new() { ["on"] = "on" }) })));
        await PlanAsync(at.AddDays(1).AddSeconds(5));
        Assert.Equal("chevet off", (await SentAsync(home))[2]);
        await AnswerAsync(home);
        await PlanAsync(at.AddDays(1).AddSeconds(30));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == home.Gateway)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Elements, new List<Element>())));
        await PlanAsync(at.AddDays(2).AddSeconds(5));
        Assert.Equal(3, (await SentAsync(home)).Count);
        Assert.Equal(ScheduleResult.Nothing, Assert.Single(await SchedulesAsync(home)).LastResult);
    }

    [Fact]
    public async Task Allumer_toute_la_maison_nomme_les_lumieres_qui_ne_repondent_pas()
    {
        var home = await HomeAsync();
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(new(home.Place, null), "on"), Json));
        var at = Assert.Single(await SchedulesAsync(home)).NextAt!.Value;
        await PlanAsync(at.AddSeconds(5));
        Assert.Equal(["Applique on"], await SentAsync(home));
        await AnswerAsync(home);
        await PlanAsync(at.AddSeconds(30));
        var after = Assert.Single(await SchedulesAsync(home));
        Assert.Equal((ScheduleResult.Failed, "Coupée au mur : La lumière est injoignable."), (after.LastResult, after.LastError));

        // Le lieu en pause : rien ne part.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync("/api/pauses", new { placeId = home.Place, until = DateTimeOffset.UtcNow.AddDays(3) }));
        await PlanAsync(at.AddDays(1).AddSeconds(5));
        Assert.Single(await SentAsync(home));
        Assert.Equal(ScheduleResult.Held, Assert.Single(await SchedulesAsync(home)).LastResult);
    }

    [Fact]
    public async Task Une_piece_se_choisit_dans_un_lieu_permis_et_seulement_si_elle_a_des_lumieres()
    {
        var home = await HomeAsync();
        var stranger = await cloud.NewUserAsync();
        foreach (var bad in new[]
                 {
                     Evening(new(home.Place, home.Cellar)), Evening(new(home.Place, Guid.NewGuid())), Evening(new(Guid.NewGuid(), null)),
                     Evening(new(home.Place, home.Living), "peut-être"), Evening(new(home.Place, home.Living)) with { Type = "switch" },
                 })
            await StatusAsync(HttpStatusCode.BadRequest, home.User.PostAsJsonAsync("/api/schedules", bad, Json));
        await StatusAsync(HttpStatusCode.BadRequest, stranger.PostAsJsonAsync("/api/schedules", Evening(new(home.Place, home.Living)), Json));

        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(new(home.Place, home.Living)), Json));
        var id = Assert.Single(await SchedulesAsync(home)).Id;
        // Modifiée, elle peut changer de pièce, mais pas pour un lieu d'un autre ; sans pièce donnée, elle garde la sienne.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{id}", Evening(new(home.Place, null), "on"), Json));
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PutAsJsonAsync($"/api/schedules/{id}", Evening(new(Guid.NewGuid(), null)), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{id}", Evening(null!, "on"), Json));
        var changed = Assert.Single(await SchedulesAsync(home));
        Assert.Equal((new RoomTarget(home.Place, null), "on"), (changed.Room, changed.Data["lights"]));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{id}", Evening(new(home.Place, home.Living)), Json));

        // Un administrateur d'un autre lieu ne la voit pas ; un utilisateur de ce lieu la voit, sans pouvoir la changer.
        var other = (await ReadAsync<PlaceView>(home.User.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null)))).Id;
        var elsewhere = await cloud.MemberAsync(home.User, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, other);
        Assert.Empty((await ReadAsync<AutomationsView>(elsewhere.GetAsync("/api/automations"))).Schedules);
        await StatusAsync(HttpStatusCode.NotFound, elsewhere.DeleteAsync($"/api/schedules/{id}"));
        var member = await cloud.MemberAsync(home.User, $"{Guid.NewGuid():N}@example.com", MemberRole.User, home.Place);
        Assert.Single((await ReadAsync<AutomationsView>(member.GetAsync("/api/automations"))).Schedules);
        await StatusAsync(HttpStatusCode.Forbidden, member.DeleteAsync($"/api/schedules/{id}"));

        // La corbeille la nomme par sa pièce, et la rend.
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/schedules/{id}"));
        Assert.Empty(await SchedulesAsync(home));
        var thrown = Assert.Single((await ReadAsync<Application.Page<TrashItemView>>(home.User.GetAsync("/api/trash"))).Items);
        Assert.Equal((TrashKind.Schedule, "Salon", null, "Maison"), (thrown.Kind, thrown.Name, thrown.Device, thrown.Place));
    }

    [Fact]
    public async Task Le_calendrier_signale_une_piece_et_une_de_ses_lampes_qui_se_contredisent()
    {
        var home = await HomeAsync();
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(new(home.Place, home.Living)), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync($"/api/devices/{home.Lamp}/schedules",
            new ScheduleRequest("switch", new() { ["state"] = "on" }, null, "1234567", "23:00", "Europe/Paris"), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(new(home.Place, home.Bedroom), "on"), Json));

        var now = DateTimeOffset.UtcNow;
        string Say(DateTimeOffset at) => Uri.EscapeDataString(at.ToString("O"));
        var read = await ReadAsync<ScheduleCalendar>(home.User.GetAsync($"/api/schedules/calendar?from={Say(now)}&to={Say(now.AddDays(1))}"));
        var (living, lamp, bedroom) = (read.Schedules.Single(s => s.Room?.RoomId == home.Living).Id, read.Schedules.Single(s => s.DeviceId is not null).Id,
            read.Schedules.Single(s => s.Room?.RoomId == home.Bedroom).Id);
        Assert.Equal(lamp, read.Times.Single(t => t.ScheduleId == living).ConflictWith);
        Assert.Equal(living, read.Times.Single(t => t.ScheduleId == lamp).ConflictWith);
        Assert.Null(read.Times.Single(t => t.ScheduleId == bedroom).ConflictWith);
    }

    /// <summary>« Le lampadaire chauffe : … » : une mesure suffit à le faire partir.</summary>
    private async Task<SaveScenario> HotAsync(Home home, params ScenarioStep[] steps)
    {
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At")
            SELECT "AccountId", "Id", 'temperature', 30, {DateTimeOffset.UtcNow} FROM "Devices" WHERE "Id" = {home.Lamp}
            ON CONFLICT DO NOTHING
            """));
        return new SaveScenario(null, "Trop chaud", home.Lamp, AlertKind.Measure, "temperature", Comparison.Above, 25, 0, null, steps, null, true);
    }

    private async Task<ScenarioView> OnlyAsync(Home home) => Assert.Single((await AutomationsAsync(home)).Scenarios);
    private Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScenarioRunner>().RunAsync(now, CancellationToken.None);

    [Fact]
    public async Task Un_scenario_commande_une_piece_et_dit_ce_qu_il_a_fait_de_chaque_lumiere()
    {
        var home = await HomeAsync();
        var (living, house) = (new RoomTarget(home.Place, home.Living), new RoomTarget(home.Place, null));
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PostAsJsonAsync("/api/scenarios", await HotAsync(home, Step(new(home.Place, home.Cellar))), Json));

        // L'essai nomme les lumières, sans rien envoyer.
        var draft = await HotAsync(home, Step(living), Step(house, "on"));
        var trial = await ReadAsync<ScenarioTrial>(home.User.PostAsJsonAsync("/api/scenarios/try", draft, Json));
        Assert.Equal(["Lampadaire", "Plafonnier"], trial.Steps[0].Lights!);
        Assert.Empty(trial.Steps[0].Missed!);
        Assert.Equal(["Applique"], trial.Steps[1].Lights!);
        Assert.Equal(["Coupée au mur"], trial.Steps[1].Missed!);
        Assert.Empty(await SentAsync(home));

        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/scenarios", await HotAsync(home, Step(living)), Json));
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(["Lampadaire off", "plafond off"], await SentAsync(home));
        await AnswerAsync(home);
        await RunAsync(DateTimeOffset.UtcNow);
        var last = (await OnlyAsync(home)).Last!;
        Assert.Equal(ScenarioResult.Done, last.Result);
        Assert.Equal((null, living), (last.Steps[0].DeviceId, last.Steps[0].Room));
        Assert.Equal(["Applique", "Coupée au mur"], last.Steps[0].Already!.Order());
        Assert.Equal([(home.Lamp, null), (home.Gateway, "plafond")], last.Steps[1..].Select(s => (s.DeviceId, s.Element)));
    }

    [Fact]
    public async Task Une_piece_supprimee_suspend_ses_automatismes_sans_les_elargir()
    {
        var home = await HomeAsync();
        var living = new RoomTarget(home.Place, home.Living);
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(living), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", Evening(new(home.Place, null)), Json));
        var scenario = await HotAsync(home, Step(living));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/scenarios", scenario with { Threshold = 50 }, Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/rooms/{home.Living}"));

        var stopped = (await SchedulesAsync(home)).Single(s => s.Room!.RoomId is not null);
        Assert.Equal((false, null, ScheduleResult.Refused, "La pièce qu'il commandait a été supprimée."),
            (stopped.Enabled, stopped.NextAt, stopped.LastResult, stopped.LastError));
        Assert.True((await SchedulesAsync(home)).Single(s => s.Room!.RoomId is null).Enabled);
        var held = await OnlyAsync(home);
        Assert.Equal((false, "La pièce qu'il commandait a été supprimée."), (held.Enabled, held.Suspended));
        var titles = await cloud.QueryAsync(db => db.Notices.Where(n => n.UserId == stopped.Author!.Id).Select(n => n.Title).ToListAsync());
        Assert.Equal(["Commande programmée : éteindre les lumières", "Scénario : Trop chaud"], titles.Order());

        // Reprendre est refusé, et le dit.
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PutAsJsonAsync($"/api/schedules/{stopped.Id}/enabled", new EnableRequest(true)));
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PutAsJsonAsync($"/api/scenarios/{held.Id}/enabled", new EnableRequest(true)));
        Assert.Empty(await SentAsync(home));

        // Une autre pièce la remplace, et tout repart.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{stopped.Id}", Evening(new(home.Place, home.Bedroom)), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{stopped.Id}/enabled", new EnableRequest(true)));
        var moved = (await SchedulesAsync(home)).Single(s => s.Id == stopped.Id);
        Assert.Equal((true, home.Bedroom), (moved.Enabled, moved.Room!.RoomId!.Value));
    }

    /// <summary>Le lampadaire s'éteint, le plafonnier est déjà allumé, et l'ampoule coupée au mur ne répondra pas.</summary>
    private static async Task<Guid> SceneAsync(Home home)
    {
        ScenarioStep Bulb(string id) => new(home.Gateway, "light.on", new() { ["value"] = "on", ["element"] = id });
        return (await ReadAsync<SceneView>(home.User.PostAsJsonAsync("/api/scenes",
            new SceneRequest(home.Place, "Film", "film", [new(home.Lamp, "switch", new() { ["state"] = "off" }), Bulb("plafond"), Bulb("mur")]), Json))).Id;
    }

    private static ScheduleRequest At(Guid scene) => new("scene", [], null, "1234567", "23:00", "Europe/Paris", Scene: scene);

    [Fact]
    public async Task Une_ambiance_part_a_l_heure_dite_et_nomme_ce_qui_ne_repond_pas()
    {
        var home = await HomeAsync();
        var scene = await SceneAsync(home);
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PostAsJsonAsync("/api/schedules", At(Guid.NewGuid()), Json));
        var stranger = await cloud.NewUserAsync();
        await StatusAsync(HttpStatusCode.BadRequest, stranger.PostAsJsonAsync("/api/schedules", At(scene), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/schedules", At(scene), Json));
        var planned = Assert.Single(await SchedulesAsync(home));
        Assert.Equal((null, null, scene, "scene"), (planned.DeviceId, planned.Room, planned.Scene, planned.Type));

        // Le calendrier voit qu'elle éteint ce qu'une autre programmation allume.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync($"/api/devices/{home.Lamp}/schedules",
            new ScheduleRequest("switch", new() { ["state"] = "on" }, null, "1234567", "23:00", "Europe/Paris"), Json));
        var lamp = (await SchedulesAsync(home)).Single(s => s.DeviceId is not null).Id;
        var now = DateTimeOffset.UtcNow;
        string Say(DateTimeOffset at) => Uri.EscapeDataString(at.ToString("O"));
        var read = await ReadAsync<ScheduleCalendar>(home.User.GetAsync($"/api/schedules/calendar?from={Say(now)}&to={Say(now.AddDays(1))}"));
        Assert.Equal(lamp, read.Times.Single(t => t.ScheduleId == planned.Id).ConflictWith);
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/schedules/{lamp}"));

        var at = planned.NextAt!.Value;
        await PlanAsync(at.AddSeconds(5));
        await PlanAsync(at.AddSeconds(15));
        Assert.Equal(["Lampadaire off"], await SentAsync(home));
        await AnswerAsync(home);
        await PlanAsync(at.AddSeconds(30));
        var after = Assert.Single(await SchedulesAsync(home));
        Assert.Equal(ScheduleResult.Failed, after.LastResult);
        Assert.StartsWith("Coupée au mur (Passerelle) : ", after.LastError);

        // À la corbeille : rien ne change tout de suite ; à l'heure suivante, la programmation s'arrête et dit pourquoi.
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/scenes/{scene}"));
        Assert.True(Assert.Single(await SchedulesAsync(home)).Enabled);
        await PlanAsync(at.AddDays(1).AddSeconds(5));
        var stopped = Assert.Single(await SchedulesAsync(home));
        Assert.Equal((false, ScheduleResult.Refused, "L'ambiance à lancer a été supprimée."), (stopped.Enabled, stopped.LastResult, stopped.LastError));
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PutAsJsonAsync($"/api/schedules/{stopped.Id}/enabled", new EnableRequest(true)));
        Assert.Single(await SentAsync(home));

        // Une autre ambiance la remplace ; la corbeille la nomme.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{stopped.Id}", At(await SceneAsync(home)), Json));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/schedules/{stopped.Id}/enabled", new EnableRequest(true)));
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/schedules/{stopped.Id}"));
        var thrown = (await ReadAsync<Application.Page<TrashItemView>>(home.User.GetAsync("/api/trash"))).Items.Where(i => i.Kind == TrashKind.Schedule);
        Assert.Contains(thrown, i => i is { Name: "Film", Place: "Maison", Order: "scene" });
    }

    [Fact]
    public async Task Un_scenario_lance_une_ambiance_et_dit_ce_que_chaque_appareil_a_fait()
    {
        var home = await HomeAsync();
        var scene = await SceneAsync(home);
        ScenarioStep Launch(Guid id) => new(null, "scene", [], Scene: id);
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PostAsJsonAsync("/api/scenarios", await HotAsync(home, Launch(Guid.NewGuid())), Json));

        var draft = await HotAsync(home, Launch(scene));
        var trial = Assert.Single((await ReadAsync<ScenarioTrial>(home.User.PostAsJsonAsync("/api/scenarios/try", draft, Json))).Steps);
        Assert.Equal(["Lampadaire"], trial.Lights!);
        Assert.Equal(["Coupée au mur (Passerelle)"], trial.Missed!);
        Assert.Empty(await SentAsync(home));

        await StatusAsync(HttpStatusCode.NoContent, home.User.PostAsJsonAsync("/api/scenarios", draft, Json));
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(["Lampadaire off"], await SentAsync(home));
        await AnswerAsync(home);
        await RunAsync(DateTimeOffset.UtcNow);
        var last = (await OnlyAsync(home)).Last!;
        Assert.Equal(ScenarioResult.Failed, last.Result);
        Assert.All(last.Steps, s => Assert.Equal(scene, s.Scene));
        Assert.Null(last.Steps[0].DeviceId);
        Assert.Equal(["Plafonnier (Passerelle)"], last.Steps[0].Already!);
        Assert.Equal([(home.Lamp, true), (home.Gateway, false)], last.Steps[1..].Select(s => (s.DeviceId!, s.Error is null)));

        // Supprimée avant un nouveau départ : il s'arrête, sans rien envoyer.
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/scenes/{scene}"));
        await cloud.QueryAsync(db => db.Scenarios.IgnoreQueryFilters().Where(x => x.DeviceId == home.Lamp)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Fired, false).SetProperty(x => x.DepartedAt, (DateTimeOffset?)null)));
        await RunAsync(DateTimeOffset.UtcNow);
        var held = await OnlyAsync(home);
        Assert.Equal((false, "L'ambiance à lancer a été supprimée."), (held.Enabled, held.Suspended));
        Assert.Single(await SentAsync(home));
    }

    [Fact]
    public async Task Les_lumieres_de_chaque_piece_se_lisent_sans_les_prises()
    {
        var home = await HomeAsync();
        var lights = await ReadAsync<List<RoomLightView>>(home.User.GetAsync("/api/rooms/lights"));
        Assert.Equal(["Applique", "Coupée au mur", "Lampadaire", "Plafonnier"], lights.Where(l => l.RoomId == home.Living).Select(l => l.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Chevet", Assert.Single(lights, l => l.RoomId == home.Bedroom).Name);
        var stranger = await cloud.NewUserAsync();
        Assert.Empty(await ReadAsync<List<RoomLightView>>(stranger.GetAsync("/api/rooms/lights")));
    }

    private static Task<List<AlertRuleView>> RulesAsync(Home home, string query = "") => ReadAsync<List<AlertRuleView>>(home.User.GetAsync("/api/alert-rules" + query));
    private static Task CreateRuleAsync(Home home, AlertRuleRequest rule) => ReadOkAsync(home.User.PostAsJsonAsync("/api/alert-rules", rule, Json));
    private static async Task ReadOkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private Task WatchAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(now, CancellationToken.None);
    private Task<List<string>> OpenAsync(Home home) => cloud.QueryAsync(db => db.Alerts.IgnoreQueryFilters()
        .Where(a => db.Devices.IgnoreQueryFilters().Any(d => d.Id == a.DeviceId && d.PlaceId == home.Place) && a.OpenedAt != null && a.ClosedAt == null).Select(a => a.ElementName ?? db.Devices.IgnoreQueryFilters().Where(d => d.Id == a.DeviceId).Select(d => d.Name).First()).Order().ToListAsync());

    [Fact]
    public async Task Une_regle_de_piece_suit_ce_qui_y_est_range()
    {
        var home = await HomeAsync();
        var rule = new AlertRuleRequest("Salon muet", home.Place, null, AlertKind.Offline, null, null, null, 10, RoomId: home.Living);
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PostAsJsonAsync("/api/alert-rules", rule with { PlaceId = null, DeviceId = home.Lamp }, Json));
        await StatusAsync(HttpStatusCode.BadRequest, home.User.PostAsJsonAsync("/api/alert-rules", rule with { RoomId = Guid.NewGuid() }, Json));
        await CreateRuleAsync(home, rule);
        Assert.Equal(("Salon, Maison", home.Living), (Assert.Single(await RulesAsync(home)) is var kept ? (kept.Target, kept.RoomId!.Value) : default));
        Assert.Single(await RulesAsync(home, $"?device={home.Lamp}"));

        // Deux lampes muettes, dont une à la cave : seule celle du salon prévient.
        var cellar = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.PlaceId == home.Place && d.Name == "Applique").Select(d => d.Id).SingleAsync());
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/devices/{cellar}/room", new InRoomRequest(home.Cellar)));
        Assert.Empty(await RulesAsync(home, $"?device={cellar}"));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == home.Lamp || d.Id == cellar).ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, false)));
        await WatchAsync(DateTimeOffset.UtcNow.AddMinutes(20));
        Assert.Equal(["Lampadaire"], await OpenAsync(home));

        // Les deux échangent leur place : l'alerte suit la pièce.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/devices/{home.Lamp}/room", new InRoomRequest(home.Cellar)));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/devices/{cellar}/room", new InRoomRequest(home.Living)));
        await WatchAsync(DateTimeOffset.UtcNow.AddMinutes(21));
        Assert.Equal(["Applique"], await OpenAsync(home));
    }

    [Fact]
    public async Task Une_regle_d_etat_suit_la_piece_de_chaque_ampoule()
    {
        var home = await HomeAsync();
        await CreateRuleAsync(home, new("Chambre allumée", home.Place, null, AlertKind.State, "light.on", null, null, 10, State: "on", RoomId: home.Bedroom));
        // La passerelle est au salon, le chevet qu'elle porte est dans la chambre.
        Assert.Single(await RulesAsync(home, $"?device={home.Gateway}"));
        Assert.Empty(await RulesAsync(home, $"?device={home.Lamp}"));
        var start = DateTimeOffset.UtcNow;
        await WatchAsync(start);
        await WatchAsync(start.AddMinutes(11));
        Assert.Equal(["Chevet"], await OpenAsync(home));
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/devices/{home.Gateway}/room", new InRoomRequest(home.Living, "chevet")));
        await WatchAsync(start.AddMinutes(12));
        Assert.Empty(await OpenAsync(home));

        // Sans affectation, il ne suit pas sa carte : la règle du salon ne le voit pas.
        await StatusAsync(HttpStatusCode.NoContent, home.User.PutAsJsonAsync($"/api/devices/{home.Gateway}/room", new InRoomRequest(null, "chevet")));
        await CreateRuleAsync(home, new("Salon allumé", home.Place, null, AlertKind.State, "light.on", null, null, 10, State: "on", RoomId: home.Living));
        await WatchAsync(start.AddMinutes(13));
        await WatchAsync(start.AddMinutes(25));
        Assert.Equal(["Plafonnier"], await OpenAsync(home));
    }

    [Fact]
    public async Task Une_piece_supprimee_suspend_ses_regles_et_previent()
    {
        var home = await HomeAsync();
        await CreateRuleAsync(home, new("Salon muet", home.Place, null, AlertKind.Offline, null, null, null, 10, RoomId: home.Living));
        await CreateRuleAsync(home, new("Maison muette", home.Place, null, AlertKind.Offline, null, null, null, 10));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == home.Lamp).ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, false)));
        await WatchAsync(DateTimeOffset.UtcNow.AddMinutes(15));
        Assert.Equal(2, (await OpenAsync(home)).Count);
        await StatusAsync(HttpStatusCode.NoContent, home.User.DeleteAsync($"/api/rooms/{home.Living}"));
        Assert.Single(await OpenAsync(home));

        var held = (await RulesAsync(home)).Single(r => r.RoomId is not null);
        Assert.Equal((false, ""), (held.Enabled, held.Target));
        Assert.True((await RulesAsync(home)).Single(r => r.RoomId is null).Enabled);
        Assert.Equal(["Règle d'alerte : Salon muet"], await cloud.QueryAsync(db => db.Notices
            .Where(n => db.Memberships.IgnoreQueryFilters().Any(m => m.UserId == n.UserId && db.Places.IgnoreQueryFilters().Any(p => p.Id == home.Place && p.AccountId == m.AccountId)))
            .Select(n => n.Title).ToListAsync()));
        await WatchAsync(DateTimeOffset.UtcNow.AddMinutes(20));
        Assert.Equal(["Lampadaire"], await OpenAsync(home));   // celle de la maison, elle, veille toujours
    }
}
