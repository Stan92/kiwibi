using System.Net;
using System.Text;
using System.Net.Http.Json;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application;
using Kiwibi.Application.Walls;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class WallTests(CloudFixture cloud)
{
    [Theory]
    [InlineData("23:00", true)]
    [InlineData("03:00", true)]
    [InlineData("07:00", false)]
    [InlineData("12:00", false)]
    public void La_nuit_peut_passer_minuit(string now, bool night) =>
        Assert.Equal(night, WallRules.IsNight(TimeOnly.Parse(now), WallRules.NightFrom, WallRules.NightTo));

    [Fact]
    public void Une_nuit_a_deux_heures_differentes_ou_aucune()
    {
        Assert.True(WallRules.IsValidNight(null, null));
        Assert.True(WallRules.IsValidNight(new(22, 0), new(7, 0)));
        Assert.False(WallRules.IsValidNight(new(22, 0), null));
        Assert.False(WallRules.IsValidNight(new(7, 0), new(7, 0)));
    }

    [Fact]
    public void Le_code_se_tape_sans_confusion_et_comme_on_veut()
    {
        var code = WallRules.NewLinkCode();
        Assert.Matches("^[A-HJKMNP-Z2-9]{4}-[A-HJKMNP-Z2-9]{4}$", code);
        Assert.NotEqual(code, WallRules.NewLinkCode());
        Assert.Equal(code, WallRules.NormalizeLinkCode(code.ToLowerInvariant().Replace("-", " ")));
        Assert.Equal("ABCD-EFGH", WallRules.NormalizeLinkCode(" abcd efgh "));
        Assert.Equal("ABC", WallRules.NormalizeLinkCode("a-b-c"));
    }

    [Fact]
    public async Task L_ecran_ne_voit_que_ses_lieux_et_n_ouvre_que_ses_adresses()
    {
        var owner = await cloud.NewUserAsync();
        var hall = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Entrée", null));
        var attic = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Grenier secret", null));
        var lamp = await CreateAsync<DeviceKeyView>(owner, "/api/devices", new DeviceRequest("Lampe de l'entrée", hall.Id, null));
        await CreateAsync<DeviceKeyView>(owner, "/api/devices", new DeviceRequest("Coffre", attic.Id, null));

        var wall = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Tablette de l'entrée", hall.Id));
        Assert.Equal("22:00", wall.NightFrom);
        Assert.False(wall.Linked);
        var screen = await LinkAsync(owner, wall.Id);

        var view = await screen.GetFromJsonAsync<WallView>("/api/wall");
        Assert.Equal("Tablette de l'entrée", view!.Name);
        Assert.Equal(["Entrée"], view.Places.Select(p => p.Name));
        Assert.Equal([lamp.DeviceId], view.Devices.Select(d => d.Id));
        // Tout le reste lui est refusé, même en tapant l'adresse.
        foreach (var url in new[] { "/api/devices", "/api/places", "/api/users", "/api/walls", "/api/sign-ins", "/api/alerts", $"/api/devices/{lamp.DeviceId}" })
            Assert.Equal(HttpStatusCode.Forbidden, (await screen.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await screen.DeleteAsync($"/api/devices/{lamp.DeviceId}")).StatusCode);
        Assert.Contains(WallAccess.Refused, await (await screen.GetAsync("/api/me")).Content.ReadAsStringAsync());

        // Le catalogue nomme les mesures ; la liaison en direct suit ses lieux.
        Assert.True((await screen.GetAsync("/api/catalog")).IsSuccessStatusCode);
        var live = new HubConnectionBuilder().WithUrl(new Uri(cloud.Server.BaseAddress, LiveHub.Path), options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => cloud.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult(screen.DefaultRequestHeaders.Authorization!.Parameter);
        }).Build();
        await live.StartAsync();
        await Task.Delay(500);
        Assert.Equal(HubConnectionState.Connected, live.State);
        await live.DisposeAsync();

        var listed = (await owner.GetFromJsonAsync<List<WallScreenView>>("/api/walls"))!.Single();
        Assert.True(listed.Linked);
        Assert.NotNull(listed.LastSeenAt);

        // Délier coupe la tablette ; l'écran garde ses réglages.
        Assert.True((await owner.PostAsync($"/api/walls/{wall.Id}/unlink", null)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await screen.GetAsync("/api/wall")).StatusCode);
        Assert.False((await owner.GetFromJsonAsync<List<WallScreenView>>("/api/walls"))!.Single().Linked);

        // Un écran, une tablette : la deuxième coupe la première.
        var first = await LinkAsync(owner, wall.Id);
        var second = await LinkAsync(owner, wall.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/wall")).StatusCode);
        Assert.True((await second.GetAsync("/api/wall")).IsSuccessStatusCode);

        // Supprimé : plus rien.
        Assert.True((await owner.DeleteAsync($"/api/walls/{wall.Id}")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/wall")).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<List<WallScreenView>>("/api/walls"))!);
    }

    [Fact]
    public async Task Le_code_ne_sert_qu_une_fois()
    {
        var owner = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Cuisine", null));
        var wall = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Cuisine", place.Id));
        var link = await CreateAsync<WallLinkView>(owner, $"/api/walls/{wall.Id}/link", null);
        // Tapé à la main : minuscules et espace au lieu du tiret.
        var typed = link.Code.ToLowerInvariant().Replace('-', ' ');
        Assert.True((await cloud.CreateClient().PostAsJsonAsync("/api/auth/wall", new { code = typed })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().PostAsJsonAsync("/api/auth/wall", new { code = link.Code })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().PostAsJsonAsync("/api/auth/wall", new { code = "faux" })).StatusCode);
    }

    [Fact]
    public async Task Les_reglages_sont_verifies()
    {
        var owner = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Salon", null));
        var other = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Garage", null));
        var tool = await CreateAsync<DeviceKeyView>(owner, "/api/devices", new DeviceRequest("Perceuse", other.Id, null));
        foreach (var wrong in new[]
        {
            Settings("", place.Id), Settings("Salon", place.Id) with { NightTo = null },
            Settings("Salon", place.Id) with { NightFrom = "25:00" },
            Settings("Salon", place.Id) with { Widgets = [] },
            Settings("Salon", place.Id) with { Widgets = [new(WidgetKind.Clock), new(WidgetKind.Clock)] },
            Settings("Salon", place.Id) with { Widgets = [new(WidgetKind.Clock, 3)] },
            Settings("Salon", place.Id) with { Widgets = [new(WidgetKind.Device)] },
            Settings("Salon", place.Id) with { Widgets = [new(WidgetKind.Value, 1, tool.DeviceId, Metric: "temperature")] },
            Settings("Salon", place.Id) with { Widgets = [new(WidgetKind.Device, 1, "inexistant")] },
            Settings("Salon", place.Id) with { Widgets = [.. Enumerable.Range(0, WallWidgets.Max + 1).Select(_ => new WallWidget(WidgetKind.Device, 1, tool.DeviceId))] },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/walls", wrong)).StatusCode);
        var none = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Salon", place.Id) with { NightFrom = null, NightTo = null });
        Assert.Null(none.NightFrom);
        // Les lieux de l'écran sont ceux de ses widgets.
        var both = await CreateAsync<WallScreenView>(owner, "/api/walls",
            Settings("Deux lieux", place.Id) with { Widgets = [new(WidgetKind.Place, 4, PlaceId: place.Id), new(WidgetKind.Device, 2, tool.DeviceId)] });
        Assert.Equal(new[] { place.Id, other.Id }.Order(), both.PlaceIds.Order());
        Assert.Equal([4, 2], both.Widgets.Select(w => w.Size));
    }

    [Fact]
    public async Task Un_administrateur_ne_regle_que_ses_lieux_et_l_ecran_suit_ses_droits()
    {
        var owner = await cloud.NewUserAsync();
        var mine = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Atelier", null));
        var theirs = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Bureau", null));
        var admin = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, mine.Id);
        var user = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, mine.Id);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/walls")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/walls", Settings("Atelier", mine.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/walls", Settings("Bureau", theirs.Id))).StatusCode);
        var wall = await CreateAsync<WallScreenView>(admin, "/api/walls", Settings("Atelier", mine.Id));
        // Le super administrateur voit aussi celui de l'administrateur ; l'administrateur ne voit pas un écran sur un autre lieu.
        await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Bureau", theirs.Id));
        Assert.Equal(2, (await owner.GetFromJsonAsync<List<WallScreenView>>("/api/walls"))!.Count);
        Assert.Equal([wall.Id], (await admin.GetFromJsonAsync<List<WallScreenView>>("/api/walls"))!.Select(w => w.Id));

        var screen = await LinkAsync(admin, wall.Id);
        Assert.Single((await screen.GetFromJsonAsync<WallView>("/api/wall"))!.Places);
        // L'administrateur n'est plus qu'utilisateur : l'écran qu'il a réglé ne montre plus rien.
        var manager = await cloud.QueryAsync(db => db.WallScreens.IgnoreQueryFilters().Where(w => w.Id == wall.Id).Select(w => w.ManagedBy).SingleAsync());
        await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == manager)
            .ExecuteUpdateAsync(m => m.SetProperty(x => x.Role, MemberRole.User)));
        Assert.Empty((await screen.GetFromJsonAsync<WallView>("/api/wall"))!.Places);
    }

    [Fact]
    public async Task La_meteo_ne_vient_que_si_l_ecran_la_montre_et_qu_un_lieu_est_place()
    {
        var owner = await cloud.NewUserAsync();
        var placed = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Jardin", new Position(45.75, 4.85)));
        var without = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Sans météo", placed.Id));
        Assert.Equal(HttpStatusCode.NoContent, (await (await LinkAsync(owner, without.Id)).GetAsync("/api/wall/weather")).StatusCode);
        var with = await CreateAsync<WallScreenView>(owner, "/api/walls",
            Settings("Avec météo", placed.Id) with { Widgets = [new(WidgetKind.Weather), new(WidgetKind.Place, 4, PlaceId: placed.Id)] });
        Assert.Equal(HttpStatusCode.OK, (await (await LinkAsync(owner, with.Id)).GetAsync("/api/wall/weather")).StatusCode);
    }

    [Fact]
    public async Task L_ecran_et_son_utilisateur_partent_avec_le_compte()
    {
        var owner = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Couloir", null));
        var wall = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Couloir", place.Id));
        var screen = await LinkAsync(owner, wall.Id);
        var user = await cloud.QueryAsync(db => db.WallScreens.IgnoreQueryFilters().Where(w => w.Id == wall.Id).Select(w => w.UserId).SingleAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/me/delete", new ConfirmRequest(CloudFixture.Password))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await screen.GetAsync("/api/wall")).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.Users.AnyAsync(u => u.Id == user)));
    }

    [Fact]
    public async Task Les_boutons_de_l_ecran_ne_commandent_que_ce_qui_a_ete_choisi()
    {
        const string salon = "a4c138963672c25b";
        var owner = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Salon", null));
        var lamp = (await CreateAsync<DeviceKeyView>(owner, "/api/devices", new DeviceRequest("Passerelle", place.Id, null))).DeviceId;
        var contract = DeviceContract.Read(Encoding.UTF8.GetBytes(ElementRuleTests.Gateway)).Value!;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == lamp).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch", "drawing", "message" })
            .SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off" })
            .SetProperty(d => d.Contract, contract)
            .SetProperty(d => d.Online, true)
            .SetProperty(d => d.Elements, new List<Element> { new(salon, "light", "Salon", true, new() { ["on"] = "off" }) })));

        // Les choix : l'interrupteur et l'ampoule ; jamais le dessin ni le message.
        var choices = (await owner.GetFromJsonAsync<List<WallButtonChoice>>("/api/walls/buttons"))!.Where(c => c.DeviceId == lamp).ToList();
        Assert.Contains(choices, c => c is { Type: "switch", Element: null });
        Assert.Contains(choices, c => c is { Type: "light", Element: salon, Name: "Salon" });
        Assert.DoesNotContain(choices, c => c.Type is "drawing" or "message");

        List<WallWidget> buttons = [new(WidgetKind.Clock, 2), Button(lamp, "switch"), Button(lamp, "light", salon)];
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/walls",
            Settings("Salon", place.Id) with { Commands = true, Widgets = [Button(lamp, "drawing")] })).StatusCode);
        // Sans commandes permises, pas de bouton.
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/walls", Settings("Sans boutons", place.Id) with { Widgets = buttons })).StatusCode);
        var quiet = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Sans boutons", place.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await LinkAsync(owner, quiet.Id)).PostAsJsonAsync("/api/wall/buttons/0",
            new CommandRequest("switch", new() { ["state"] = "on" }))).StatusCode);

        var wall = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Salon", place.Id) with { Commands = true, Widgets = buttons });
        var screen = await LinkAsync(owner, wall.Id);
        var shown = (await screen.GetFromJsonAsync<WallView>("/api/wall"))!.Buttons;
        Assert.Equal([(1, "switch", (string?)null), (2, "light", salon)], shown.Select(b => (b.Index, b.Type, b.ElementId)));
        Assert.Equal("Salon", shown[1].Element!.Name);

        Task<HttpResponseMessage> Press(int index, string type, Dictionary<string, string> data) =>
            screen.PostAsJsonAsync($"/api/wall/buttons/{index}", new CommandRequest(type, data));
        var sent = await Press(1, "switch", new() { ["state"] = "on" });
        Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync());
        Assert.True((await Press(2, "light.on", new() { ["value"] = "on", ["element"] = salon })).IsSuccessStatusCode);
        // Rien d'autre : un autre ordre, une autre ampoule, un widget qui n'est pas un bouton, un bouton qui n'existe pas, la page de l'appareil.
        Assert.Equal(HttpStatusCode.Forbidden, (await Press(1, "drawing", new() { ["value"] = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Press(2, "light.on", new() { ["value"] = "on", ["element"] = "autre" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Press(0, "switch", new() { ["state"] = "on" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Press(5, "switch", new() { ["state"] = "on" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await screen.PostAsJsonAsync($"/api/devices/{lamp}/commands",
            new CommandRequest("switch", new() { ["state"] = "on" }))).StatusCode);

        // L'auteur des commandes est l'écran lui-même.
        var author = await cloud.QueryAsync(db => db.WallScreens.IgnoreQueryFilters().Where(w => w.Id == wall.Id).Select(w => w.UserId).SingleAsync());
        Assert.Equal(2, await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().CountAsync(c => c.DeviceId == lamp && c.CreatedBy == author)));
    }

    [Fact]
    public async Task La_courbe_et_la_photo_ne_se_lisent_que_par_leur_widget()
    {
        var owner = await cloud.NewUserAsync();
        var place = await CreateAsync<PlaceView>(owner, "/api/places", new PlaceRequest("Salon", null));
        var camera = (await CreateAsync<DeviceKeyView>(owner, "/api/devices", new DeviceRequest("Caméra", place.Id, null))).DeviceId;
        var now = DateTimeOffset.UtcNow;
        await cloud.AsAccountOfAsync(camera, db =>
        {
            db.LatestValues.Add(new LatestValue { DeviceId = camera, Metric = "temperature", Value = 21.5, At = now });
            return Task.CompletedTask;
        });
        await PhotoAsync(camera, "motion", now.AddMinutes(-2));
        await PhotoAsync(camera, "person", now.AddSeconds(-10));

        var wall = await CreateAsync<WallScreenView>(owner, "/api/walls", Settings("Salon", place.Id) with
        {
            Widgets = [new(WidgetKind.Chart, 2, camera, Metric: "temperature"), new(WidgetKind.Photo, 2, camera), new(WidgetKind.Value, 1, camera, Metric: "temperature")],
        });
        var screen = await LinkAsync(owner, wall.Id);
        var view = (await screen.GetFromJsonAsync<WallView>("/api/wall"))!;
        Assert.Equal([WidgetKind.Chart, WidgetKind.Photo, WidgetKind.Value], view.Widgets.Select(w => w.Kind));
        Assert.Equal([camera], view.Devices.Select(d => d.Id));
        Assert.NotNull(view.Widgets[1].PhotoAt);
        Assert.Equal(view.Widgets[1].PhotoAt, view.Widgets[1].PassedAt);     // quelqu'un vient de passer

        Assert.True((await screen.GetAsync("/api/wall/widgets/0/chart")).IsSuccessStatusCode);
        var photo = await screen.GetAsync("/api/wall/widgets/1/photo");
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType?.MediaType);
        // Une autre sorte de widget, ou un rang qui n'existe pas : rien.
        Assert.Equal(HttpStatusCode.NotFound, (await screen.GetAsync("/api/wall/widgets/1/chart")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await screen.GetAsync("/api/wall/widgets/0/photo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await screen.GetAsync("/api/wall/widgets/9/photo")).StatusCode);

        // Un événement fermé (confidentiel) : sa photo n'est jamais montrée, l'écran montre la précédente.
        var latest = view.Widgets[1].PhotoAt;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == camera).ExecuteUpdateAsync(s => s.SetProperty(d => d.Closed, new[] { "person" })));
        Assert.Null((await screen.GetFromJsonAsync<WallView>("/api/wall"))!.Widgets[1].PassedAt);
        Assert.True((await screen.GetFromJsonAsync<WallView>("/api/wall"))!.Widgets[1].PhotoAt < latest);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == camera).ExecuteUpdateAsync(s => s.SetProperty(d => d.Closed, new[] { "person", "motion" })));
        Assert.Null((await screen.GetFromJsonAsync<WallView>("/api/wall"))!.Widgets[1].PhotoAt);
        Assert.Equal(HttpStatusCode.NotFound, (await screen.GetAsync("/api/wall/widgets/1/photo")).StatusCode);
    }

    private Task PhotoAsync(string device, string signal, DateTimeOffset at) => cloud.AsAccountOfAsync(device, db =>
    {
        var reported = new DeviceEvent { DeviceId = device, Type = EventType.Reported, Signal = signal, Data = [], At = at };
        db.Events.Add(reported);
        var safe = cloud.Services.GetRequiredService<Kiwibi.Application.Infrastructure.Security.PhotoSafe>();
        db.Photos.Add(new Photo { EventId = reported.Id, DeviceId = device, At = at, Signal = signal, Content = safe.Close(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }) });
        return Task.CompletedTask;
    });

    private static WallWidget Button(string device, string type, string? element = null) => new(WidgetKind.Button, 1, device, Type: type, Element: element);

    private static WallSettings Settings(string name, params Guid[] places) =>
        new(name, false, "22:00", "07:00", [new(WidgetKind.Clock, 2), new(WidgetKind.Troubles), .. places.Select(p => new WallWidget(WidgetKind.Place, 4, PlaceId: p))]);

    private async Task<HttpClient> LinkAsync(HttpClient owner, Guid wall)
    {
        var link = await CreateAsync<WallLinkView>(owner, $"/api/walls/{wall}/link", null);
        var screen = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(screen, await screen.PostAsJsonAsync("/api/auth/wall", new { code = link.Code }));
        return screen;
    }

    private static async Task<T> CreateAsync<T>(HttpClient client, string url, object? body)
    {
        var response = await client.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, $"{url} : {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
