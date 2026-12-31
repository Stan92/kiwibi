using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Passes;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Walls;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.History;
using Kiwibi.Core.Passes;
using Kiwibi.Core.Walls;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>L'accès de passage : quelques boutons confiés quelques jours, à un seul téléphone, sans compte.</summary>
[Collection(nameof(CloudCollection))]
public class PassTests(CloudFixture cloud)
{
    private const string Bulb = "a4c138963672c25b";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    private static readonly DateTimeOffset Noon = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1, 1, null, null, PassPhase.Open)]
    [InlineData(1, 2, null, null, PassPhase.Upcoming)]
    [InlineData(-2, 0, null, null, PassPhase.Ended)]
    [InlineData(-1, 1, "08:00", "20:00", PassPhase.Open)]
    [InlineData(-1, 1, "14:00", "20:00", PassPhase.Closed)]
    [InlineData(-1, 1, "20:00", "14:00", PassPhase.Open)]   // les heures peuvent passer minuit ; il est 13 h à Paris
    public void Un_acces_n_est_ouvert_qu_a_ses_dates_et_a_ses_heures(int start, int end, string? from, string? to, PassPhase expected)
    {
        var hours = from is null ? null : new PassHours(TimeOnly.Parse(from), TimeOnly.Parse(to!), TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));
        Assert.Equal(expected, PassRules.PhaseOf(Noon, Noon.AddDays(start), Noon.AddDays(end), null, hours));
        Assert.Equal(PassPhase.Ended, PassRules.PhaseOf(Noon, Noon.AddDays(start), Noon.AddDays(end), Noon, hours));
    }

    [Fact]
    public void Un_acces_dure_trente_jours_au_plus_et_ne_montre_jamais_une_camera_ni_le_mode()
    {
        Assert.True(PassRules.IsValidPeriod(Noon, Noon.AddDays(30), Noon));
        Assert.False(PassRules.IsValidPeriod(Noon, Noon.AddDays(31), Noon));
        Assert.False(PassRules.IsValidPeriod(Noon, Noon, Noon));
        Assert.False(PassRules.IsValidPeriod(Noon.AddDays(-3), Noon.AddDays(-1), Noon));
        Assert.Equal([WidgetKind.Value, WidgetKind.Button, WidgetKind.Scene], Enum.GetValues<WidgetKind>().Where(PassRules.Fits));
    }

    [Fact]
    public async Task L_invite_ne_voit_et_ne_commande_que_ce_qui_lui_est_confie()
    {
        var (owner, place, gateway) = await HouseAsync();
        var other = (await ReadAsync<DeviceKeyView>(owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Coffre", place, null)))).DeviceId;
        var scene = await SceneAsync(owner, place, gateway);
        var link = await GiveAsync(owner, Settings(place, Button(gateway, "switch"), Button(gateway, "light", Bulb),
            new(WidgetKind.Value, 1, gateway, Metric: "temperature"), new(WidgetKind.Scene, 1, SceneId: scene)));
        var guest = await OpenAsync(link.Code);

        var text = await guest.GetStringAsync("/api/pass");
        var page = JsonSerializer.Deserialize<GuestView>(text, Json)!;
        Assert.Equal(("Voisine", "Test", "Maison", PassPhase.Open), (page.Name, page.Host, page.PlaceName, page.Phase));
        Assert.Equal([0, 1], page.Buttons.Select(b => b.Index));
        Assert.Equal(21.5, page.Values.Single().Value);
        Assert.Null(page.Scenes.Single().BackSeconds);
        // De la carte, seulement le réglage confié ; du lieu, seulement cet appareil.
        Assert.Equal(["switch"], page.Buttons[0].State.Keys);
        Assert.DoesNotContain("Coffre", text);
        Assert.DoesNotContain("secret", text);
        var catalog = (await guest.GetFromJsonAsync<CatalogView>("/api/pass/catalog", Json))!;
        Assert.Equal(gateway, catalog.Contracts.Single().Key);
        Assert.Equal(("", 0), (catalog.Contracts[gateway].Model, catalog.Contracts[gateway].About.Count));

        async Task<HttpStatusCode> Press(int index, string type, Dictionary<string, string> data) =>
            (await guest.PostAsJsonAsync($"/api/pass/buttons/{index}", new CommandRequest(type, data))).StatusCode;
        Assert.Equal(HttpStatusCode.NoContent, await Press(0, "switch", new() { ["state"] = "on" }));
        Assert.Equal(HttpStatusCode.NoContent, await Press(1, "light.on", new() { ["value"] = "on", ["element"] = Bulb }));
        Assert.True((await guest.PostAsJsonAsync("/api/pass/widgets/3/scene", new PassSceneRequest(scene))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await Press(0, "message", new() { ["text"] = "x" }));
        Assert.Equal(HttpStatusCode.Forbidden, await Press(1, "light.on", new() { ["value"] = "on", ["element"] = "autre" }));
        Assert.Equal(HttpStatusCode.NotFound, await Press(2, "switch", new() { ["state"] = "on" }));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync("/api/pass/widgets/3/scene", new PassSceneRequest(Guid.NewGuid()))).StatusCode);

        // Tout le reste lui est refusé, même en tapant l'adresse.
        foreach (var url in new[] { "/api/me", "/api/devices", "/api/places", "/api/catalog", "/api/scenes", "/api/wall", "/api/passes", "/api/alerts", "/api/modes", "/api/dashboard", $"/api/devices/{other}" })
            Assert.Equal(HttpStatusCode.Forbidden, (await guest.GetAsync(url)).StatusCode);
        Assert.Contains(PassAccess.Refused, await (await guest.GetAsync("/api/me")).Content.ReadAsStringAsync());
        // Ni la liaison en direct, qui dirait quand un détecteur s'active.
        await using var live = new HubConnectionBuilder().WithUrl(new Uri(cloud.Server.BaseAddress, LiveHub.Path), options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => cloud.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult(guest.DefaultRequestHeaders.Authorization!.Parameter);
        }).Build();
        try { await live.StartAsync(); await Task.Delay(500); } catch (Exception) { /* coupée dès l'arrivée */ }
        Assert.NotEqual(HubConnectionState.Connected, live.State);

        // Tout est noté à son nom.
        var listed = Assert.Single(await PassesAsync(owner));
        Assert.True(listed is { Linked: true, Phase: PassPhase.Open, Commands: >= 2 } && listed.LastSeenAt is not null);
        Assert.Equal(4, listed.Things.Length);
        Assert.Contains("Salon", listed.Things);
        Assert.Contains("Voisine (accès de passage)", await owner.GetStringAsync($"/api/devices/{gateway}/commands"));
    }

    [Fact]
    public async Task Un_lien_ne_sert_qu_a_un_telephone_et_qui_l_a_donne_est_prevenu()
    {
        var (owner, place, gateway) = await HouseAsync();
        var link = await GiveAsync(owner, Settings(place, Button(gateway, "switch")));
        var opened = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => cloud.CreateClient().PostAsJsonAsync("/api/auth/pass", new { code = link.Code })));
        Assert.Single(opened, r => r.IsSuccessStatusCode);
        Assert.Equal(3, opened.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
        var first = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(first, opened.Single(r => r.IsSuccessStatusCode));
        var giver = await cloud.QueryAsync(db => db.Passes.IgnoreQueryFilters().Where(p => p.Id == link.Id).Select(p => p.GivenBy).SingleAsync());

        // Un nouveau lien coupe le premier téléphone quand un autre l'ouvre, pas avant.
        var again = await ReadAsync<PassLinkView>(owner.PostAsync($"/api/passes/{link.Id}/link", null));
        Assert.True((await first.GetAsync("/api/pass")).IsSuccessStatusCode);
        var second = await OpenAsync(again.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/pass")).StatusCode);

        // Retiré : tout de suite, et pour de bon.
        Assert.True((await owner.DeleteAsync($"/api/passes/{link.Id}")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/pass")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync($"/api/passes/{link.Id}/link", null)).StatusCode);
        Assert.Equal(PassPhase.Ended, Assert.Single(await PassesAsync(owner)).Phase);

        var lines = await cloud.QueryAsync(db => db.SettingChanges.IgnoreQueryFilters().Where(c => c.TargetId == link.Id.ToString()).OrderBy(c => c.Id).ToListAsync());
        Assert.Equal([(ChangeSubject.Pass, ChangeAction.Created), (ChangeSubject.Pass, ChangeAction.Deleted)], lines.Select(l => (l.Subject, l.Action)));
        // Prévenu : le message attend son envoi, ou est déjà parti par e-mail.
        var address = await cloud.QueryAsync(db => db.Users.Where(u => u.Id == giver).Select(u => u.Email!).SingleAsync());
        Assert.True(await cloud.QueryAsync(db => db.Notices.AnyAsync(n => n.UserId == giver && n.Title == "Accès de passage : Voisine"))
            || cloud.Mails.AllTo(address).Count > 0);
    }

    [Fact]
    public async Task Hors_de_ses_dates_l_invite_ne_voit_rien_de_la_maison()
    {
        var (owner, place, gateway) = await HouseAsync();
        var now = DateTimeOffset.UtcNow;
        var link = await GiveAsync(owner, Settings(place, Button(gateway, "switch")) with { StartsAt = now.AddDays(2), EndsAt = now.AddDays(4) });
        var guest = await OpenAsync(link.Code);
        var page = (await guest.GetFromJsonAsync<GuestView>("/api/pass", Json))!;
        Assert.Equal((PassPhase.Upcoming, 0), (page.Phase, page.Buttons.Count));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/pass/catalog")).StatusCode);
        var press = new CommandRequest("switch", new() { ["state"] = "on" });
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsJsonAsync("/api/pass/buttons/0", press)).StatusCode);

        await SetAsync(link.Id, p => p.SetProperty(x => x.StartsAt, now.AddDays(-1)));
        Assert.True((await guest.PostAsJsonAsync("/api/pass/buttons/0", press)).IsSuccessStatusCode);
        await SetAsync(link.Id, p => p.SetProperty(x => x.EndsAt, now.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/pass")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync("/api/pass/buttons/0", press)).StatusCode);
    }

    [Fact]
    public async Task Un_administrateur_ne_confie_que_ses_lieux_et_l_acces_suit_ses_droits()
    {
        var (owner, place, gateway) = await HouseAsync();
        var elsewhere = (await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null)))).Id;
        var admin = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, place);
        var user = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        var asked = Settings(place, Button(gateway, "switch"));

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/passes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/passes", asked, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/passes", asked with { PlaceId = elsewhere }, Json)).StatusCode);
        var link = await GiveAsync(admin, asked);
        var guest = await OpenAsync(link.Code);
        Assert.True((await guest.GetAsync("/api/pass")).IsSuccessStatusCode);

        await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters()
            .Where(m => db.Passes.IgnoreQueryFilters().Any(p => p.Id == link.Id && p.GivenBy == m.UserId))
            .ExecuteUpdateAsync(m => m.SetProperty(x => x.Role, MemberRole.User)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/pass")).StatusCode);
    }

    [Fact]
    public async Task Ce_qui_ne_se_confie_pas_est_refuse()
    {
        var (owner, place, gateway) = await HouseAsync();
        var elsewhere = (await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null)))).Id;
        var good = Settings(place, Button(gateway, "switch"));
        foreach (var wrong in new[]
        {
            good with { Name = " " }, good with { Things = [] }, good with { PlaceId = elsewhere },
            good with { EndsAt = good.StartsAt.AddDays(31) }, good with { HourFrom = "08:00" }, good with { TimeZone = "Nulle/Part" },
            good with { Things = [Button(gateway, "message")] }, good with { Things = [new(WidgetKind.Photo, 1, gateway)] },
            good with { Things = [new(WidgetKind.Mode, 1, PlaceId: place)] }, good with { Things = [new(WidgetKind.Place, 1, PlaceId: place)] },
            good with { Things = [new(WidgetKind.Value, 1, gateway, Metric: "inconnue")] }, good with { Things = [new(WidgetKind.Scene, 1, SceneId: Guid.NewGuid())] },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/passes", wrong, Json)).StatusCode);

        for (var i = 0; i < PassRules.MaxOpen; i++) await GiveAsync(owner, good);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync("/api/passes", good, Json)).StatusCode);

        // Le compte supprimé emporte ses invités.
        var users = await cloud.QueryAsync(db => db.Passes.IgnoreQueryFilters().Where(p => p.PlaceId == place).Select(p => p.UserId).ToListAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/me/delete", new ConfirmRequest(CloudFixture.Password))).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.Users.AnyAsync(u => users.Contains(u.Id))));
    }

    /// <summary>Une maison, et sa passerelle : un interrupteur, une ampoule, une température, et un réglage qui ne regarde personne.</summary>
    private async Task<(HttpClient Owner, Guid Place, string Gateway)> HouseAsync()
    {
        var owner = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var gateway = (await ReadAsync<DeviceKeyView>(owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Passerelle", place, null)))).DeviceId;
        var contract = DeviceContract.Read(Encoding.UTF8.GetBytes(ElementRuleTests.Gateway)).Value!;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == gateway).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch", "message" })
            .SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off", ["alarm_label"] = "secret" })
            .SetProperty(d => d.Contract, contract)
            .SetProperty(d => d.Online, true)
            .SetProperty(d => d.Elements, new List<Element> { new(Bulb, "light", "Salon", true, new() { ["on"] = "off" }) })));
        await cloud.AsAccountOfAsync(gateway, db =>
        {
            db.LatestValues.Add(new LatestValue { DeviceId = gateway, Metric = "temperature", Value = 21.5, At = DateTimeOffset.UtcNow });
            return Task.CompletedTask;
        });
        return (owner, place, gateway);
    }

    private static async Task<Guid> SceneAsync(HttpClient owner, Guid place, string gateway) =>
        (await ReadAsync<SceneView>(owner.PostAsJsonAsync("/api/scenes", new
        {
            placeId = place, name = "Je pars", icon = "leave",
            steps = new[] { new { deviceId = gateway, type = "switch", data = new Dictionary<string, string> { ["state"] = "off" } } },
        }, Json))).Id;

    private Task SetAsync(Guid pass, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Pass>> change) =>
        cloud.QueryAsync(db => db.Passes.IgnoreQueryFilters().Where(p => p.Id == pass).ExecuteUpdateAsync(change));

    private static WallWidget Button(string device, string type, string? element = null) => new(WidgetKind.Button, 1, device, Type: type, Element: element);

    private static PassSettings Settings(Guid place, params WallWidget[] things) =>
        new("Voisine", place, [.. things], DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(7), null, null, "Europe/Paris");

    private static Task<PassLinkView> GiveAsync(HttpClient owner, PassSettings settings) =>
        ReadAsync<PassLinkView>(owner.PostAsJsonAsync("/api/passes", settings, Json));

    private static async Task<List<PassView>> PassesAsync(HttpClient owner) => (await owner.GetFromJsonAsync<List<PassView>>("/api/passes", Json))!;

    private async Task<HttpClient> OpenAsync(string code)
    {
        var guest = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(guest, await guest.PostAsJsonAsync("/api/auth/pass", new { code }));
        return guest;
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} : {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }
}
