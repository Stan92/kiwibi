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
using Kiwibi.Application.Scenes;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Modes;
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
}
