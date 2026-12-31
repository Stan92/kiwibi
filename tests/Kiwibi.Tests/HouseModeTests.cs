using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Modes;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Walls;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.History;
using Kiwibi.Core.Modes;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Le mode de la maison : présent, absent, nuit, vacances.</summary>
[Collection(nameof(CloudCollection))]
public class HouseModeTests(CloudFixture cloud)
{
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

    private static ModeSettings On(string? from = null, string? to = null, Dictionary<HouseMode, Guid>? scenes = null) =>
        new(true, from, to, "Europe/Paris", scenes, false);

    private static Task<HttpResponseMessage> SettleAsync(HttpClient user, Guid place, ModeSettings settings) =>
        user.PutAsJsonAsync($"/api/modes/{place}/settings", settings, Json);

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient user, Guid place, HouseMode mode, DateTimeOffset? until = null) =>
        user.PostAsJsonAsync($"/api/modes/{place}", new ModeRequest(mode, until), Json);

    private static async Task<ModeView> SeeAsync(HttpClient user) => Assert.Single(await ReadAsync<List<ModeView>>(user.GetAsync("/api/modes")));

    private Task TickAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ModeClock>().RunAsync(now, CancellationToken.None);
    private Task WatchAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(now, CancellationToken.None);

    [Fact]
    public async Task Le_mode_est_eteint_par_defaut_se_change_a_la_main_et_ne_se_voit_que_du_lieu()
    {
        var owner = await cloud.NewUserAsync();
        var (place, other) = (await PlaceAsync(owner), await PlaceAsync(owner, "Atelier"));
        var guest = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        var away = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, other);

        Assert.All(await ReadAsync<List<ModeView>>(owner.GetAsync("/api/modes")), m => Assert.False(m.Enabled));
        Assert.Empty(await ReadAsync<List<ModeView>>(guest.GetAsync("/api/modes")));
        await StatusAsync(HttpStatusCode.NotFound, ChangeAsync(owner, place, HouseMode.Away));
        await StatusAsync(HttpStatusCode.Forbidden, SettleAsync(guest, place, On()));
        await StatusAsync(HttpStatusCode.NotFound, SettleAsync(away, place, On()));
        await StatusAsync(HttpStatusCode.BadRequest, SettleAsync(owner, place, On("23:00")));
        await StatusAsync(HttpStatusCode.BadRequest, SettleAsync(owner, place, On("23:00", "23:00")));
        await StatusAsync(HttpStatusCode.BadRequest, SettleAsync(owner, place, On(scenes: new() { [HouseMode.Away] = Guid.NewGuid() })));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(owner, place, On()));

        // Un simple utilisateur le change, sans voir les réglages.
        await ReadAsync<ModeChanged>(ChangeAsync(guest, place, HouseMode.Away));
        Assert.True(await SeeAsync(guest) is { Mode: HouseMode.Away, Origin: ModeOrigin.Person, By: not null, Settings: null });
        Assert.DoesNotContain(await ReadAsync<List<ModeView>>(away.GetAsync("/api/modes")), m => m.PlaceId == place);
        await StatusAsync(HttpStatusCode.NotFound, ChangeAsync(away, place, HouseMode.Present));
        await StatusAsync(HttpStatusCode.NotFound, away.GetAsync($"/api/modes/{place}/preview?mode=present"));
        Assert.Empty((await ReadAsync<Page<ModeChangeView>>(away.GetAsync($"/api/modes/{place}/changes"))).Items);

        await StatusAsync(HttpStatusCode.BadRequest, ChangeAsync(guest, place, HouseMode.Night, DateTimeOffset.UtcNow.AddHours(1)));
        await StatusAsync(HttpStatusCode.BadRequest, ChangeAsync(guest, place, HouseMode.Vacation, DateTimeOffset.UtcNow.AddHours(-1)));
        // Le même mode, avec une fin : ce n'est pas un changement de plus.
        await ReadAsync<ModeChanged>(ChangeAsync(guest, place, HouseMode.Away, DateTimeOffset.UtcNow.AddDays(2)));
        Assert.NotNull((await SeeAsync(guest)).Until);
        var change = Assert.Single((await ReadAsync<Page<ModeChangeView>>(owner.GetAsync($"/api/modes/{place}/changes"))).Items);
        Assert.Equal((HouseMode.Present, HouseMode.Away), (change.From, change.To));
    }

    [Fact]
    public async Task Les_reglages_du_mode_entrent_dans_l_historique_mais_jamais_le_mode()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On()));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On("23:00", "07:00") with { ForAssistant = true }));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On("23:00", "07:00") with { ForAssistant = true }));
        await ReadAsync<ModeChanged>(ChangeAsync(user, place, HouseMode.Away));

        var lines = await cloud.QueryAsync(db => db.SettingChanges.IgnoreQueryFilters().Where(c => c.TargetId == place.ToString())
            .OrderBy(c => c.Id).ToListAsync());
        Assert.Equal([ChangeAction.Created, ChangeAction.Updated, ChangeAction.Updated], lines.Select(l => l.Action));
        Assert.All(lines, l => Assert.Equal("Maison", l.TargetName));
        Assert.Equal([new FieldChange("name", null, "Maison")], lines[0].Fields);
        Assert.Equal([new FieldChange("mode-enabled", "false", "true")], lines[1].Fields);
        Assert.Equal([new FieldChange("mode-night", null, "•"), new FieldChange("mode-assistant", "false", "true")], lines[2].Fields);
    }

    [Fact]
    public async Task L_heure_et_la_date_de_retour_changent_le_mode()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var now = DateTimeOffset.UtcNow;
        // Une nuit qui commence dans deux heures et en dure huit, à l'heure de Paris.
        var paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
        string Hour(double after) => TimeZoneInfo.ConvertTime(now.AddHours(after), paris).ToString("HH:mm");
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On(Hour(2), Hour(10))));

        await TickAsync(now.AddHours(1));
        Assert.Equal(HouseMode.Present, (await SeeAsync(user)).Mode);
        await TickAsync(now.AddHours(3));
        Assert.True(await SeeAsync(user) is { Mode: HouseMode.Night, Origin: ModeOrigin.Hours, By: null });
        await TickAsync(now.AddHours(11));
        Assert.Equal(HouseMode.Present, (await SeeAsync(user)).Mode);

        await ReadAsync<ModeChanged>(ChangeAsync(user, place, HouseMode.Vacation, now.AddDays(3)));
        await TickAsync(now.AddDays(2).AddHours(3));
        Assert.Equal(HouseMode.Vacation, (await SeeAsync(user)).Mode);
        await TickAsync(now.AddDays(3).AddMinutes(1));
        Assert.True(await SeeAsync(user) is { Mode: HouseMode.Present, Origin: ModeOrigin.End, Until: null });
    }

    [Fact]
    public async Task Entrer_dans_un_mode_lance_son_ambiance_et_l_apercu_le_dit_avant()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var plug = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Prise du sapin", place, null)));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == plug.DeviceId).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch" }).SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "on" })));
        var scene = await ReadAsync<SceneView>(user.PostAsJsonAsync("/api/scenes", new SceneRequest(place, "Je pars", "film",
            [new ScenarioStep(plug.DeviceId, "switch", new() { ["state"] = "off" })]), Json));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On(scenes: new() { [HouseMode.Away] = scene.Id })));

        var preview = await ReadAsync<ModePreview>(user.GetAsync($"/api/modes/{place}/preview?mode=away"));
        Assert.Equal(("Je pars", "Prise du sapin"), (preview.Scene, Assert.Single(preview.Missed)));
        Assert.Null((await ReadAsync<ModePreview>(user.GetAsync($"/api/modes/{place}/preview?mode=night"))).Scene);

        // Hors ligne, la prise est nommée ; le mode, lui, a changé.
        var changed = await ReadAsync<ModeChanged>(ChangeAsync(user, place, HouseMode.Away));
        Assert.NotNull(Assert.Single(changed.Run!.Lines).Error);
        Assert.Equal(HouseMode.Away, (await SeeAsync(user)).Mode);
    }

    [Fact]
    public async Task Une_regle_limitee_a_un_mode_ne_surveille_que_la()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var probe = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", place, null)));
        var now = DateTimeOffset.UtcNow;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == probe.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenAt, now.AddHours(-1))));
        AlertRuleRequest Rule(params HouseMode[] modes) => new("Sonde muette", place, null, AlertKind.Offline, null, null, null, 5, Modes: modes);
        Task<HttpResponseMessage> Save(AlertRuleRequest rule) => user.PostAsJsonAsync("/api/alert-rules", rule, Json);
        async Task<int> OpenAsync() => (await ReadAsync<Page<AlertView>>(user.GetAsync("/api/alerts?open=true"))).Items.Count(a => a.ClosedAt is null);

        await StatusAsync(HttpStatusCode.BadRequest, Save(Rule(HouseMode.Away)));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On()));
        await StatusAsync(HttpStatusCode.NoContent, Save(Rule(HouseMode.Away)));
        Assert.Equal([HouseMode.Away], Assert.Single(await ReadAsync<List<AlertRuleView>>(user.GetAsync("/api/alert-rules"))).Modes!);

        await WatchAsync(now);
        Assert.Equal(0, await OpenAsync());
        Assert.Equal(["Sonde muette"], (await ReadAsync<ModePreview>(user.GetAsync($"/api/modes/{place}/preview?mode=away"))).Starting);
        await ReadAsync<ModeChanged>(ChangeAsync(user, place, HouseMode.Away));
        await WatchAsync(now);
        Assert.Equal(1, await OpenAsync());
        await ReadAsync<ModeChanged>(ChangeAsync(user, place, HouseMode.Present));
        await WatchAsync(now);
        Assert.Equal(0, await OpenAsync());

        // La règle en dépend : le mode ne s'éteint pas en silence.
        await StatusAsync(HttpStatusCode.Conflict, SettleAsync(user, place, On() with { Enabled = false }));
    }

    private Task ActAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScenarioRunner>().RunAsync(now, CancellationToken.None);

    private static ScenarioRequest When(string name, Guid place, HouseMode mode, params ScenarioStep[] steps) => new(
        name, null, AlertKind.Mode, null, null, null, 0, null, steps, null, true, State: mode.ToString().ToLowerInvariant(), PlaceId: place);

    private static ScenarioStep Into(Guid place, HouseMode mode) => new(null, null, null, Mode: new(place, mode));
    private static ScenarioStep Tell(string text) => new(null, null, null, new(null, text));

    private static async Task<List<ScenarioRunView>> RunsAsync(HttpClient user, Guid scenario) =>
        (await ReadAsync<Page<ScenarioRunView>>(user.GetAsync($"/api/scenarios/{scenario}/runs"))).Items;

    private static async Task<ScenarioView> ScenarioAsync(HttpClient user, string name) =>
        Assert.Single((await ReadAsync<AutomationsView>(user.GetAsync("/api/automations"))).Scenarios, s => s.Name == name);

    [Fact]
    public async Task Un_scenario_part_quand_la_maison_change_de_mode_et_peut_le_changer()
    {
        var user = await cloud.NewUserAsync();
        var (home, shed) = (await PlaceAsync(user), await PlaceAsync(user, "Atelier"));
        Task<HttpResponseMessage> Save(ScenarioRequest r) => user.PostAsJsonAsync("/api/scenarios", r, Json);
        await StatusAsync(HttpStatusCode.BadRequest, Save(When("Départ", home, HouseMode.Away, Tell("Parti"))));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, home, On()));
        await StatusAsync(HttpStatusCode.BadRequest, Save(When("Départ", home, HouseMode.Away, Into(shed, HouseMode.Away))));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, shed, On()));
        await StatusAsync(HttpStatusCode.BadRequest, Save(When("Départ", home, HouseMode.Away, Tell("Parti")) with { State = "parti" }));
        await StatusAsync(HttpStatusCode.BadRequest, Save(When("Départ", home, HouseMode.Away, Tell("Parti")) with { Modes = [HouseMode.Away] }));
        // Déjà absent au moment de l'enregistrer : ce n'est pas un changement.
        await ReadAsync<ModeChanged>(ChangeAsync(user, home, HouseMode.Away));
        await StatusAsync(HttpStatusCode.NoContent, Save(When("Départ", home, HouseMode.Away, Tell("{appareil} : parti"), Into(shed, HouseMode.Away))));
        var saved = await ScenarioAsync(user, "Départ");
        Assert.Equal((null, home, "away"), (saved.DeviceId, saved.PlaceId, saved.State));

        var now = DateTimeOffset.UtcNow;
        await ActAsync(now);
        Assert.Empty(await RunsAsync(user, saved.Id));
        await ReadAsync<ModeChanged>(ChangeAsync(user, home, HouseMode.Present));
        await ActAsync(now);
        Assert.Empty(await RunsAsync(user, saved.Id));
        await ReadAsync<ModeChanged>(ChangeAsync(user, home, HouseMode.Away));
        await ActAsync(DateTimeOffset.UtcNow);
        await ActAsync(DateTimeOffset.UtcNow);
        var run = Assert.Single(await RunsAsync(user, saved.Id));
        Assert.Equal(ScenarioResult.Done, run.Result);
        Assert.Equal(HouseMode.Away, run.Steps[1].Mode?.Mode);
        var modes = await ReadAsync<List<ModeView>>(user.GetAsync("/api/modes"));
        Assert.True(modes.Single(m => m.PlaceId == shed) is { Mode: HouseMode.Away, Origin: ModeOrigin.Scenario, By: null });
        Assert.True(await cloud.QueryAsync(db => db.Notices.IgnoreQueryFilters().AnyAsync(n => n.Title.Contains("Départ"))));

        // Les deux lieux s'en servent encore : le mode ne s'éteint pas.
        await StatusAsync(HttpStatusCode.Conflict, SettleAsync(user, home, On() with { Enabled = false }));
        await StatusAsync(HttpStatusCode.Conflict, SettleAsync(user, shed, On() with { Enabled = false }));
        // À la corbeille, puis de retour.
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/scenarios/{saved.Id}"));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, shed, On() with { Enabled = false }));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync($"/api/trash/scenario/{saved.Id}/restore", null));
        // Deux départs sont séparés d'une minute : le premier date maintenant d'une heure.
        await cloud.QueryAsync(db => db.Scenarios.IgnoreQueryFilters().Where(x => x.Id == saved.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(y => y.DepartedAt, DateTimeOffset.UtcNow.AddHours(-1))));
        // L'atelier ne se sert plus des modes : le scénario le dit et s'arrête, au lieu d'échouer chaque fois.
        await ReadAsync<ModeChanged>(ChangeAsync(user, home, HouseMode.Present));
        await ReadAsync<ModeChanged>(ChangeAsync(user, home, HouseMode.Away));
        await ActAsync(DateTimeOffset.UtcNow);
        Assert.True(await ScenarioAsync(user, "Départ") is { Enabled: false, Suspended: "Ce lieu ne se sert plus des modes de la maison." });
    }

    [Fact]
    public async Task Seulement_si_retient_un_scenario_hors_de_ses_modes()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var probe = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", place, null)));
        var now = DateTimeOffset.UtcNow;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == probe.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenAt, now.AddHours(-1))));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, place, On()));
        var asked = new ScenarioRequest("Sonde muette", probe.DeviceId, AlertKind.Offline, null, null, null, 5, null, [Tell("Muette")], null, true, Modes: [HouseMode.Vacation, HouseMode.Away]);
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync("/api/scenarios", asked, Json));
        var saved = await ScenarioAsync(user, "Sonde muette");
        Assert.Equal([HouseMode.Away, HouseMode.Vacation], saved.Modes!);

        var trial = await ReadAsync<ScenarioTrial>(user.PostAsJsonAsync("/api/scenarios/try", asked, Json));
        Assert.True(trial is { Leaves: false, Gates: [{ Kind: ScenarioGateKind.Mode, Met: false, Value: null }] });
        await ActAsync(now);
        Assert.True(Assert.Single(await RunsAsync(user, saved.Id)) is { Result: ScenarioResult.Held, Why.Kind: ScenarioGateKind.Mode });
        await ReadAsync<ModeChanged>(ChangeAsync(user, place, HouseMode.Away));
        await ActAsync(now.AddSeconds(10));
        Assert.Contains(await RunsAsync(user, saved.Id), r => r.Result == ScenarioResult.Done);

        // Un collaborateur de Kiwibi lit le réglage, jamais ce qui dirait où en est la maison.
        var helper = await cloud.AssistanceAsync(user);
        await StatusAsync(HttpStatusCode.Forbidden, helper.GetAsync("/api/modes"));
        await StatusAsync(HttpStatusCode.Forbidden, helper.GetAsync($"/api/modes/{place}/changes"));
        Assert.Null((await ScenarioAsync(helper, "Sonde muette")).Last);
        Assert.Empty(await RunsAsync(helper, saved.Id));
        Assert.Empty((await ReadAsync<ScenarioTrial>(helper.PostAsJsonAsync("/api/scenarios/try", asked, Json))).Gates);
    }

    [Fact]
    public async Task Une_tablette_change_le_mode_du_lieu_de_son_widget_et_de_lui_seul()
    {
        var user = await cloud.NewUserAsync();
        var (home, other) = (await PlaceAsync(user), await PlaceAsync(user, "Atelier"));
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, home, On()));
        WallSettings Screen(bool commands, Guid? place) => new("Entrée", commands, null, null, [new(WidgetKind.Clock), new(WidgetKind.Mode, PlaceId: place)]);
        // Il faut le droit de commander, un lieu, et que ce lieu se serve des modes.
        foreach (var (commands, place) in new (bool, Guid?)[] { (false, home), (true, null), (true, other) })
            await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/walls", Screen(commands, place)));
        var wall = await ReadAsync<WallScreenView>(user.PostAsJsonAsync("/api/walls", Screen(true, home)));
        var link = await ReadAsync<WallLinkView>(user.PostAsync($"/api/walls/{wall.Id}/link", null));
        var tablet = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(tablet, await tablet.PostAsJsonAsync("/api/auth/wall", new { code = link.Code }));
        async Task<List<WallModeView>> ShownAsync() => (await ReadAsync<WallView>(tablet.GetAsync("/api/wall"))).Modes;
        Task<HttpResponseMessage> Press(int index, Guid place, HouseMode mode) =>
            tablet.PostAsJsonAsync($"/api/wall/widgets/{index}/mode", new WallModeRequest(place, mode), Json);

        Assert.Equal(new WallModeView(1, home, "Maison", HouseMode.Present), Assert.Single(await ShownAsync()));
        Assert.True(await ReadAsync<WallSceneResult>(Press(1, home, HouseMode.Away)) is { Missed: [] });
        Assert.Equal(HouseMode.Away, Assert.Single(await ShownAsync()).Mode);
        // Une vieille image, un autre widget, et l'adresse d'une personne : refusés.
        await StatusAsync(HttpStatusCode.NotFound, Press(1, other, HouseMode.Night));
        await StatusAsync(HttpStatusCode.NotFound, Press(0, home, HouseMode.Night));
        await StatusAsync(HttpStatusCode.Forbidden, ChangeAsync(tablet, home, HouseMode.Night));

        // Le lieu ne s'en sert plus : le widget n'a plus rien à montrer, et ne commande plus.
        await StatusAsync(HttpStatusCode.NoContent, SettleAsync(user, home, On() with { Enabled = false }));
        Assert.Empty(await ShownAsync());
        await StatusAsync(HttpStatusCode.NotFound, Press(1, home, HouseMode.Night));
    }
}
