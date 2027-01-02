using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Dashboard;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Favorites;
using Kiwibi.Application.Home;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Application.Weather;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Home;
using Kiwibi.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les règles de forme d'un accueil composé.</summary>
public class HomeLayoutRuleTests
{
    private static readonly Guid One = Guid.NewGuid();

    [Fact]
    public void Un_widget_ne_garde_que_ce_qui_sert_a_sa_sorte()
    {
        Assert.Equal(new HomeWidget(HomeKind.Scene, 2, One), HomeLayouts.Clean(new(HomeKind.Scene, 2, One, One, "carte", "temperature")));
        Assert.Equal(new HomeWidget(HomeKind.Chart, 4, DeviceId: "carte", Metric: "temperature"), HomeLayouts.Clean(new(HomeKind.Chart, 4, One, One, " carte ", "temperature")));
        // Une pièce sans identifiant : ce qui n'a pas de pièce dans ce lieu.
        Assert.Equal(new HomeWidget(HomeKind.Room, PlaceId: One), HomeLayouts.Clean(new(HomeKind.Room, PlaceId: One)));
        foreach (var bad in new HomeWidget?[]
                 {
                     null, new(HomeKind.Scene), new(HomeKind.Room, Id: One), new(HomeKind.Value, DeviceId: "carte"), new(HomeKind.Photo), new(HomeKind.Weather),
                     new(HomeKind.Scene, 4, One), new(HomeKind.Map, 1), new(HomeKind.Today, 3), new((HomeKind)99),
                 })
            Assert.Null(HomeLayouts.Clean(bad));
    }

    [Fact]
    public void Un_accueil_n_a_ni_doublon_ni_plus_de_48_widgets()
    {
        var (layout, _) = HomeLayouts.Check([new(HomeKind.Scene, 2, One), new(HomeKind.Today, 4), new(HomeKind.Scene, 1, One)], [HomeGroup.Rooms, HomeGroup.Rooms, (HomeGroup)9]);
        Assert.Equal([new(HomeKind.Scene, 2, One), new(HomeKind.Today, 4)], layout!.Widgets);
        Assert.Equal([HomeGroup.Rooms], layout.Follows);
        Assert.Empty(HomeLayouts.Check(null, null).Layout!.Widgets);   // tout retirer est permis
        List<HomeWidget> Many(int count) => [.. Enumerable.Range(0, count).Select(_ => new HomeWidget(HomeKind.Favorite, 1, Guid.NewGuid()))];
        Assert.Equal(48, HomeLayouts.Check(Many(48), []).Layout!.Widgets.Count);
        Assert.Equal("too-many", HomeLayouts.Check(Many(49), []).Problem);
        Assert.Equal("incomplete", HomeLayouts.Check([new(HomeKind.Scene)], []).Problem);
    }
}

/// <summary>L'accueil que chacun se compose.</summary>
[Collection(nameof(CloudCollection))]
public class HomeLayoutTests(CloudFixture cloud)
{
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerOptions.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<DashboardView> HomeAsync(HttpClient user) => ReadAsync<DashboardView>(user.GetAsync("/api/dashboard"));

    private static async Task SaveAsync(HttpClient user, List<HomeWidget> widgets, params List<HomeGroup> follows) =>
        Assert.Equal(HttpStatusCode.NoContent, (await user.PutAsJsonAsync("/api/me/home", new SaveHome(widgets, follows), Json)).StatusCode);

    [Fact]
    public async Task Chacun_compose_son_accueil_et_peut_revenir_a_celui_d_origine()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Serre", null)));
        var camera = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Caméra", place.Id, null)))).DeviceId;
        var now = DateTimeOffset.UtcNow;
        await cloud.AsAccountOfAsync(camera, db =>
        {
            db.LatestValues.Add(new LatestValue { DeviceId = camera, Metric = "temperature", Value = 12.6, At = now });
            foreach (var at in new[] { now.AddMinutes(-9), now.AddMinutes(-1) })
            {
                var seen = new DeviceEvent { DeviceId = camera, Type = EventType.Reported, Signal = "motion", Data = [], At = at };
                db.Events.Add(seen);
                db.Photos.Add(new Photo { EventId = seen.Id, DeviceId = camera, At = at, Signal = "motion", Content = cloud.Services.GetRequiredService<PhotoSafe>().Close(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }) });
            }
            return Task.CompletedTask;
        });
        Assert.Null((await HomeAsync(user)).Layout);

        List<HomeWidget> mine = [new(HomeKind.Photo, 2, DeviceId: camera), new(HomeKind.Value, DeviceId: camera, Metric: "temperature"), new(HomeKind.Room, PlaceId: place.Id), new(HomeKind.Photo, 2, DeviceId: "parti")];
        await SaveAsync(user, mine, HomeGroup.Rooms);
        var home = await HomeAsync(user);
        Assert.Equal(mine, home.Layout!.Widgets);
        Assert.Equal([HomeGroup.Rooms], home.Layout.Follows);
        // Un seul appareil, pour ses deux widgets ; celui qui n'existe plus n'y est pas.
        var shown = Assert.Single(home.Devices!);
        Assert.Equal((camera, "Caméra", 12.6), (shown.Id, shown.Name, Assert.Single(shown.Latest).Value));
        Assert.True(now.AddMinutes(-2) < shown.PhotoAt);
        Assert.Equal("image/jpeg", (await user.GetAsync($"/api/photos/{shown.PhotoId}")).Content.Headers.ContentType?.MediaType);

        // Refusé, l'accueil ne change pas.
        foreach (var bad in new List<HomeWidget>[] { [new(HomeKind.Scene)], [.. Enumerable.Range(0, 49).Select(_ => new HomeWidget(HomeKind.Scene, 1, Guid.NewGuid()))] })
            Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsJsonAsync("/api/me/home", new SaveHome(bad, []), Json)).StatusCode);
        Assert.Equal(4, (await HomeAsync(user)).Layout!.Widgets.Count);

        // Un autre membre garde le sien, et un appareil d'un lieu qu'il ne voit pas ne lui est pas montré.
        var elsewhere = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Cave", null)));
        var invitation = await ReadAsync<InvitationView>(user.PostAsJsonAsync("/api/users", new AddUserRequest("Camille", $"{Guid.NewGuid():N}@example.com", MemberRole.User, [elsewhere.Id])));
        var member = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(member, await member.PostAsJsonAsync("/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        Assert.Null((await HomeAsync(member)).Layout);
        await SaveAsync(member, mine);
        Assert.Empty((await HomeAsync(member)).Devices!);

        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync("/api/me/home")).StatusCode);
        Assert.Null((await HomeAsync(user)).Layout);
        Assert.NotNull((await HomeAsync(member)).Layout);
    }

    [Fact]
    public async Task Un_favori_ajoute_dit_s_il_se_voit_sur_l_accueil_et_s_y_met_d_un_geste()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null)));
        var device = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place.Id, null)))).DeviceId;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).ExecuteUpdateAsync(s => s.SetProperty(d => d.Capabilities, new[] { "switch", "reboot" })));
        Task<FavoriteAdded> AddAsync(string type) => ReadAsync<FavoriteAdded>(user.PostAsJsonAsync("/api/favorites", new FavoriteRequest(device, type, null)));

        await SaveAsync(user, [new(HomeKind.Today, 4)], HomeGroup.Favorites);
        Assert.True((await AddAsync("switch")).OnHome);
        // Choisis un par un : le nouveau n'y est pas, sauf si on le demande.
        await SaveAsync(user, [new(HomeKind.Today, 4)]);
        var added = await AddAsync("reboot");
        Assert.False(added.OnHome);
        for (var twice = 0; twice < 2; twice++)
            Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/me/home/favorites/{added.Id}", null)).StatusCode);
        Assert.Equal([new(HomeKind.Today, 4), new(HomeKind.Favorite, 1, added.Id)], (await HomeAsync(user)).Layout!.Widgets);
        Assert.True((await AddAsync("reboot")).OnHome);

        Assert.Equal(HttpStatusCode.NotFound, (await user.PostAsync($"/api/me/home/favorites/{Guid.NewGuid()}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await cloud.NewUserAsync()).PostAsync($"/api/me/home/favorites/{added.Id}", null)).StatusCode);
    }

    [Fact]
    public async Task La_meteo_d_un_lieu_se_lit_si_on_le_voit_et_s_il_est_place()
    {
        var user = await cloud.NewUserAsync();
        var placed = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Jardin", new Position(45.7512, 4.8534))));
        var unplaced = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Cave", null)));
        Assert.NotNull((await ReadAsync<Forecast>(user.GetAsync($"/api/places/{placed.Id}/weather"))).Now);
        Assert.Contains((45.75, 4.85), cloud.Weather.Asked);   // jamais la position exacte
        Assert.Equal(HttpStatusCode.NoContent, (await user.GetAsync($"/api/places/{unplaced.Id}/weather")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await (await cloud.NewUserAsync()).GetAsync($"/api/places/{placed.Id}/weather")).StatusCode);
    }
}
