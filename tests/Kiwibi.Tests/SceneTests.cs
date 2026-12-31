using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Trash;
using Kiwibi.Application.Walls;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les ambiances : plusieurs réglages d'un lieu, d'un seul geste.</summary>
[Collection(nameof(CloudCollection))]
public class SceneTests(CloudFixture cloud)
{
    private const string Salon = "a4c138963672c25b";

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

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<Guid> PlaceAsync(HttpClient user, string name = "Maison") =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name) =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));

    private static Task<DeviceView> SeeAsync(HttpClient user, string id) => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));

    private static Task<HttpResponseMessage> SaveAsync(HttpClient user, Guid place, params ScenarioStep[] steps) =>
        user.PostAsJsonAsync("/api/scenes", new SceneRequest(place, "Soirée film", "film", steps), Json);

    private static Task<HttpResponseMessage> RunAsync(HttpClient user, Guid scene) => user.PostAsync($"/api/scenes/{scene}/run", null);
    private static Task<HttpResponseMessage> UndoAsync(HttpClient user, Guid scene) => user.PostAsync($"/api/scenes/{scene}/undo", null);

    private static ScenarioStep Lamp(string device, string code, string value) =>
        new(device, $"light.{code}", new() { ["value"] = value, [Elements.DataKey] = Salon });

    private static async Task<bool> LampIsAsync(HttpClient user, string device, params (string Code, string Value)[] values)
    {
        var state = (await SeeAsync(user, device)).Elements.Single(e => e.Id == Salon).State!;
        return values.All(v => state.GetValueOrDefault(v.Code) == v.Value);
    }

    private async Task<global::Kiwibi.Simulator.SimulatedDevice> GatewayAsync(HttpClient user, DeviceKeyView access)
    {
        var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await SeeAsync(user, access.DeviceId)).Elements.Count == 2, "les ampoules");
        return gateway;
    }

    [Fact]
    public async Task Une_ambiance_reprend_les_reglages_du_moment_se_lance_et_se_defait()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (home, absent) = (await DeviceAsync(user, place, "Home"), await DeviceAsync(user, place, "Prise du sapin"));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == absent.DeviceId).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch", "shutdown", "drawing" }).SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off" })));
        await using var gateway = await GatewayAsync(user, home);

        // Ce que l'on peut y mettre, tel que c'est : l'ampoule allumée d'un bloc, la prise. Rien qu'on ne saurait remettre.
        var things = await ReadAsync<List<SceneThing>>(user.GetAsync("/api/scenes/things"));
        Assert.Equal(["light.on", "light.brightness", "light.white"], things.Single(t => t.Element == Salon).Steps.Select(s => s.Type));
        Assert.Equal(["light.on", "light.brightness", "light.white", "light.color"], things.Single(t => t.Element == Salon).Orders);
        Assert.Equal("switch", Assert.Single(things, t => t.DeviceId == absent.DeviceId).Steps.Single().Type);
        Assert.DoesNotContain(things, t => t.Steps.Any(s => s.Type is "shutdown" or "drawing"));

        var scene = await ReadAsync<SceneView>(SaveAsync(user, place, Lamp(home.DeviceId, "on", "on"), Lamp(home.DeviceId, "brightness", "20"),
            Lamp(home.DeviceId, "color", "ff8800"), new ScenarioStep(absent.DeviceId, "switch", new() { ["state"] = "on" })));
        await StatusAsync(HttpStatusCode.Conflict, UndoAsync(user, scene.Id));

        // L'ampoule est réglée ; la prise hors ligne est nommée, sans arrêter le reste ni rien recevoir plus tard.
        var run = await ReadAsync<SceneRunView>(RunAsync(user, scene.Id));
        Assert.Equal(["Salon (Home)", "Prise du sapin"], run.Lines.Select(l => l.Name));
        Assert.True(run.Lines[0] is { Error: null, Commands.Length: 2 }, "déjà allumée : seules la luminosité et la couleur partent");
        Assert.True(run.Lines[1] is { Error: not null, Commands.Length: 0 });
        Assert.NotNull(run.BackUntil);
        await CloudFixture.UntilAsync(() => LampIsAsync(user, home.DeviceId, ("brightness", "20"), ("color", "ff8800")), "l'ambiance");

        // Un second appui ne change rien, et n'oublie pas ce qu'il y avait avant le premier.
        run = await ReadAsync<SceneRunView>(RunAsync(user, scene.Id));
        Assert.Empty(run.Lines[0].Commands);
        Assert.NotNull(Assert.Single(await ReadAsync<List<SceneView>>(user.GetAsync("/api/scenes"))).BackUntil);

        run = await ReadAsync<SceneRunView>(UndoAsync(user, scene.Id));
        Assert.Null(Assert.Single(run.Lines).Error);
        await CloudFixture.UntilAsync(() => LampIsAsync(user, home.DeviceId, ("brightness", "80"), ("white", "2703")), "le retour");
        await StatusAsync(HttpStatusCode.Conflict, UndoAsync(user, scene.Id));
    }

    [Fact]
    public async Task Defaire_laisse_ce_que_quelqu_un_a_change_depuis_et_ne_vaut_que_dix_minutes()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var home = await DeviceAsync(user, place, "Home");
        await using var gateway = await GatewayAsync(user, home);
        var scene = await ReadAsync<SceneView>(SaveAsync(user, place, Lamp(home.DeviceId, "brightness", "20")));
        await ReadAsync<SceneRunView>(RunAsync(user, scene.Id));
        await CloudFixture.UntilAsync(() => LampIsAsync(user, home.DeviceId, ("brightness", "20")), "l'ambiance");

        await ReadAsync<DeviceCommandView>(user.PostAsJsonAsync($"/api/devices/{home.DeviceId}/commands",
            new CommandRequest("light.brightness", new() { ["value"] = "55", [Elements.DataKey] = Salon }), Json));
        await CloudFixture.UntilAsync(() => LampIsAsync(user, home.DeviceId, ("brightness", "55")), "le changement à la main");
        var undone = Assert.Single((await ReadAsync<SceneRunView>(UndoAsync(user, scene.Id))).Lines);
        Assert.True(undone is { Error: not null, Commands.Length: 0 });

        await ReadAsync<SceneRunView>(RunAsync(user, scene.Id));
        await cloud.AsAccountOfAsync(home.DeviceId, async db =>
        {
            var kept = await db.Scenes.SingleAsync(s => s.Id == scene.Id);
            kept.Last = kept.Last! with { At = DateTimeOffset.UtcNow.AddMinutes(-11) };
            await db.SaveChangesAsync();
        });
        Assert.Null(Assert.Single(await ReadAsync<List<SceneView>>(user.GetAsync("/api/scenes"))).BackUntil);
        await StatusAsync(HttpStatusCode.Conflict, UndoAsync(user, scene.Id));
    }

    [Fact]
    public async Task Un_simple_utilisateur_lance_celles_de_ses_lieux_sans_pouvoir_les_regler()
    {
        var owner = await cloud.NewUserAsync();
        var (place, other) = (await PlaceAsync(owner), await PlaceAsync(owner, "Atelier"));
        var home = await DeviceAsync(owner, place, "Home");
        await using var gateway = await GatewayAsync(owner, home);
        var scene = await ReadAsync<SceneView>(SaveAsync(owner, place, Lamp(home.DeviceId, "brightness", "20")));

        var guest = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        Assert.Empty(Assert.Single(await ReadAsync<List<SceneView>>(guest.GetAsync("/api/scenes"))).Steps);
        await StatusAsync(HttpStatusCode.Forbidden, guest.GetAsync("/api/scenes/things"));
        await StatusAsync(HttpStatusCode.Forbidden, SaveAsync(guest, place, Lamp(home.DeviceId, "brightness", "5")));
        await StatusAsync(HttpStatusCode.Forbidden, guest.DeleteAsync($"/api/scenes/{scene.Id}"));
        await ReadAsync<SceneRunView>(RunAsync(guest, scene.Id));
        await CloudFixture.UntilAsync(() => LampIsAsync(owner, home.DeviceId, ("brightness", "20")), "l'ambiance");
        // Commander autrement lui reste fermé.
        await StatusAsync(HttpStatusCode.Forbidden, guest.PostAsJsonAsync($"/api/devices/{home.DeviceId}/commands",
            new CommandRequest("light.brightness", new() { ["value"] = "55", [Elements.DataKey] = Salon }), Json));

        foreach (var stranger in new[] { await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, other), await cloud.NewUserAsync() })
        {
            Assert.Empty(await ReadAsync<List<SceneView>>(stranger.GetAsync("/api/scenes")));
            await StatusAsync(HttpStatusCode.NotFound, RunAsync(stranger, scene.Id));
            await StatusAsync(HttpStatusCode.NotFound, UndoAsync(stranger, scene.Id));
        }
    }

    [Fact]
    public async Task Un_ecran_mural_lance_seulement_l_ambiance_choisie_pour_lui()
    {
        var user = await cloud.NewUserAsync();
        var (place, other) = (await PlaceAsync(user), await PlaceAsync(user, "Atelier"));
        var (home, bench) = (await DeviceAsync(user, place, "Home"), await DeviceAsync(user, other, "Établi"));
        await using var gateway = await GatewayAsync(user, home);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == bench.DeviceId).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch" }).SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off" })));
        var film = await ReadAsync<SceneView>(SaveAsync(user, place, Lamp(home.DeviceId, "brightness", "20")));
        var hidden = await ReadAsync<SceneView>(SaveAsync(user, place, Lamp(home.DeviceId, "brightness", "5")));
        var away = await ReadAsync<SceneView>(SaveAsync(user, other, new ScenarioStep(bench.DeviceId, "switch", new() { ["state"] = "on" })));

        WallSettings Screen(bool commands, params Guid?[] scenes) =>
            new("Salon", commands, null, null, [new(WidgetKind.Clock), .. scenes.Select(s => new WallWidget(WidgetKind.Scene, SceneId: s))]);
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/walls", Screen(false, film.Id)));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/walls", Screen(true, (Guid?)null)));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/walls", Screen(true, Guid.NewGuid())));
        // Un administrateur ne montre que les ambiances de ses lieux.
        var admin = await cloud.MemberAsync(user, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, place);
        await StatusAsync(HttpStatusCode.BadRequest, admin.PostAsJsonAsync("/api/walls", Screen(true, away.Id)));

        var wall = await ReadAsync<WallScreenView>(user.PostAsJsonAsync("/api/walls", Screen(true, film.Id, away.Id)));
        Assert.Equal(new[] { place, other }.Order(), wall.PlaceIds.Order());
        var link = await ReadAsync<WallLinkView>(user.PostAsync($"/api/walls/{wall.Id}/link", null));
        var tablet = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(tablet, await tablet.PostAsJsonAsync("/api/auth/wall", new { code = link.Code }));
        async Task<List<WallSceneView>> ShownAsync() => (await ReadAsync<WallView>(tablet.GetAsync("/api/wall"))).Scenes;
        Task<HttpResponseMessage> Press(int index, Guid scene, bool undo = false) =>
            tablet.PostAsJsonAsync($"/api/wall/widgets/{index}/scene", new WallSceneRequest(scene, undo));

        Assert.Equal([(1, film.Id, "film", (int?)null), (2, away.Id, "film", null)], (await ShownAsync()).Select(s => (s.Index, s.Id, s.Icon, s.BackSeconds)));
        // Ni une autre ambiance, ni un autre widget, ni les adresses d'une personne.
        await StatusAsync(HttpStatusCode.NotFound, Press(1, hidden.Id));
        await StatusAsync(HttpStatusCode.NotFound, Press(0, film.Id));
        await StatusAsync(HttpStatusCode.NotFound, Press(9, film.Id));
        await StatusAsync(HttpStatusCode.Forbidden, RunAsync(tablet, film.Id));
        await StatusAsync(HttpStatusCode.Forbidden, tablet.GetAsync("/api/scenes"));

        Assert.True(await ReadAsync<WallSceneResult>(Press(1, film.Id)) is { Sent: true, Missed: [] });
        await CloudFixture.UntilAsync(() => LampIsAsync(user, home.DeviceId, ("brightness", "20")), "l'ambiance");
        Assert.InRange((await ShownAsync())[0].BackSeconds ?? 0, 1, 600);
        // L'auteur est l'écran.
        var author = await cloud.QueryAsync(db => db.WallScreens.IgnoreQueryFilters().Where(w => w.Id == wall.Id).Select(w => w.UserId).SingleAsync());
        Assert.True(await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().AnyAsync(c => c.DeviceId == home.DeviceId && c.CreatedBy == author)));
        Assert.True(await ReadAsync<WallSceneResult>(Press(1, film.Id, undo: true)) is { Sent: true, Missed: [] });
        await CloudFixture.UntilAsync(() => LampIsAsync(user, home.DeviceId, ("brightness", "80")), "le retour");
        await StatusAsync(HttpStatusCode.Conflict, Press(1, film.Id, undo: true));
        // Une carte hors ligne est nommée.
        Assert.True(await ReadAsync<WallSceneResult>(Press(2, away.Id)) is { Sent: false, Missed: ["Établi"] });

        // À la corbeille, elle quitte l'écran ; l'écran ne s'enregistre plus avec elle.
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/scenes/{film.Id}"));
        Assert.Equal(away.Id, Assert.Single(await ShownAsync()).Id);
        await StatusAsync(HttpStatusCode.NotFound, Press(1, film.Id));
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync($"/api/walls/{wall.Id}", Screen(true, film.Id)));
    }

    [Fact]
    public async Task Une_ambiance_impossible_est_refusee_et_une_supprimee_revient_de_la_corbeille()
    {
        var user = await cloud.NewUserAsync();
        var (place, other) = (await PlaceAsync(user), await PlaceAsync(user, "Atelier"));
        var home = await DeviceAsync(user, place, "Home");
        await using var gateway = await GatewayAsync(user, home);
        var good = Lamp(home.DeviceId, "brightness", "20");

        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, place));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, other, good));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, place, good, Lamp(home.DeviceId, "brightness", "30")));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, place, Lamp(home.DeviceId, "brightness", "400")));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, place, new ScenarioStep(home.DeviceId, "light_pairing", [])));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, place, good with { Data = new() { ["value"] = "20", [Elements.DataKey] = Elements.All } }));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/scenes", new SceneRequest(place, "Soirée", "inconnue", [good]), Json));

        var scene = await ReadAsync<SceneView>(SaveAsync(user, place, good));
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/scenes/{scene.Id}"));
        Assert.Empty(await ReadAsync<List<SceneView>>(user.GetAsync("/api/scenes")));
        await StatusAsync(HttpStatusCode.NotFound, RunAsync(user, scene.Id));
        var item = Assert.Single((await ReadAsync<Page<TrashItemView>>(user.GetAsync("/api/trash"))).Items);
        Assert.True(item is { Kind: TrashKind.Scene, Name: "Soirée film", Place: "Maison" });
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync($"/api/trash/scene/{scene.Id}/restore", null));
        Assert.Single(await ReadAsync<List<SceneView>>(user.GetAsync("/api/scenes")));
    }
}
