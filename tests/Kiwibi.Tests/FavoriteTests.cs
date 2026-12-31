using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Favorites;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les favoris : ce que chacun garde sur son tableau de bord.</summary>
[Collection(nameof(CloudCollection))]
public class FavoriteTests(CloudFixture cloud)
{
    private const string Salon = "a4c138963672c25b";

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient user, string device, string? type, string? element = null) =>
        user.PostAsJsonAsync("/api/favorites", new FavoriteRequest(device, type, element));

    private static Task<List<FavoriteView>> ListAsync(HttpClient user) => ReadAsync<List<FavoriteView>>(user.GetAsync("/api/favorites"));

    private async Task<(Guid Place, string Device)> DeviceAsync(HttpClient user, string place)
    {
        var id = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(place, null)))).Id;
        var device = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", id, null)))).DeviceId;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Capabilities, new[] { "switch", "drawing", "reboot" })
            .SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "on" })
            .SetProperty(d => d.Elements, new List<Element> { new(Salon, "light", "Salon", true, new() { ["on"] = "on" }) })));
        return (id, device);
    }

    [Fact]
    public async Task Chacun_garde_ses_favoris_avec_ce_qu_il_faut_pour_commander()
    {
        var user = await cloud.NewUserAsync();
        var (place, device) = await DeviceAsync(user, "Salon");

        Assert.Equal(HttpStatusCode.NoContent, (await AddAsync(user, device, "switch")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AddAsync(user, device, "switch")).StatusCode);   // déjà là : rien de plus
        Assert.Equal(HttpStatusCode.NoContent, (await AddAsync(user, device, "light", Salon)).StatusCode);
        foreach (var (type, element) in new (string?, string?)[] { ("drawing", null), ("inconnu", null), ("light.on", null), (null, null), ("light", "autre"), ("camera", Salon) })
            Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(user, device, type, element)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AddAsync(user, "inconnu", "switch")).StatusCode);

        var mine = await ListAsync(user);
        Assert.Equal(2, mine.Count);
        Assert.Equal(("switch", "Lampe", place, "on", null), (mine[0].Type, mine[0].DeviceName, mine[0].PlaceId, mine[0].State["switch"], mine[0].ElementId));
        Assert.Equal(("light", Salon, "Salon"), (mine[1].Type, mine[1].ElementId, mine[1].Element!.Name));

        // Un autre membre ne les voit pas, et ne peut pas les retirer.
        var (member, _) = await MemberAsync(user, MemberRole.User, place);
        Assert.Empty(await ListAsync(member));
        Assert.Equal(HttpStatusCode.NotFound, (await member.DeleteAsync($"/api/favorites/{mine[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AddAsync(member, device, "switch")).StatusCode);   // un simple utilisateur aussi
        Assert.Single(await ListAsync(member));

        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync($"/api/favorites/{mine[0].Id}")).StatusCode);
        Assert.Single(await ListAsync(user));

        // L'appareil supprimé emporte les favoris qui le visent.
        Assert.True((await user.DeleteAsync($"/api/devices/{device}")).IsSuccessStatusCode);
        Assert.Empty(await ListAsync(user));
        Assert.Empty(await ListAsync(member));
    }

    [Fact]
    public async Task Sans_acces_au_lieu_un_favori_ne_se_voit_plus()
    {
        var user = await cloud.NewUserAsync();
        var (salon, lamp) = await DeviceAsync(user, "Salon");
        var (cave, elsewhere) = await DeviceAsync(user, "Cave");
        var (member, id) = await MemberAsync(user, MemberRole.User, salon, cave);
        await AddAsync(member, lamp, "switch");
        await AddAsync(member, elsewhere, "switch");
        Assert.Equal(2, (await ListAsync(member)).Count);

        Assert.True((await user.PutAsJsonAsync($"/api/users/{id}", new UpdateUserRequest(MemberRole.User, [salon]))).IsSuccessStatusCode);
        Assert.Equal(lamp, Assert.Single(await ListAsync(member)).DeviceId);
        Assert.Equal(HttpStatusCode.NotFound, (await AddAsync(member, elsewhere, "switch")).StatusCode);
    }

    [Fact]
    public async Task Chacun_range_ses_favoris_et_un_nouveau_se_met_a_la_fin()
    {
        var user = await cloud.NewUserAsync();
        var (_, device) = await DeviceAsync(user, "Salon");
        await AddAsync(user, device, "switch");
        await AddAsync(user, device, "light", Salon);
        await AddAsync(user, device, "reboot");
        var ids = (await ListAsync(user)).Select(f => f.Id).ToList();

        // Le dernier en tête ; le deuxième, que la liste oublie (ajouté ailleurs entre-temps), se met après. Un inconnu est ignoré.
        Assert.Equal(HttpStatusCode.NoContent,
            (await user.PutAsJsonAsync("/api/favorites/order", new ArrangeFavorites([ids[2], Guid.NewGuid(), ids[0]]))).StatusCode);
        Assert.Equal([ids[2], ids[0], ids[1]], (await ListAsync(user)).Select(f => f.Id));

        await AddAsync(user, device, "drawing");   // refusé : ne compte pas
        var (_, other) = await DeviceAsync(user, "Cave");
        await AddAsync(user, other, "switch");
        var now = await ListAsync(user);
        Assert.Equal(4, now.Count);
        Assert.Equal(other, now[^1].DeviceId);

        // Un autre membre ne range que les siens.
        var (member, _) = await MemberAsync(user, MemberRole.User, now[0].PlaceId, now[^1].PlaceId);
        Assert.Equal(HttpStatusCode.NoContent,
            (await member.PutAsJsonAsync("/api/favorites/order", new ArrangeFavorites([.. now.Select(f => f.Id).Reverse()]))).StatusCode);
        Assert.Equal(now.Select(f => f.Id), (await ListAsync(user)).Select(f => f.Id));
    }

    /// <summary>Un membre invité, connecté.</summary>
    private async Task<(HttpClient Client, Guid Id)> MemberAsync(HttpClient by, MemberRole role, params Guid[] places)
    {
        var invitation = await ReadAsync<InvitationView>(by.PostAsJsonAsync(
            "/api/users", new AddUserRequest("Camille", $"{Guid.NewGuid():N}@example.com", role, places)));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return (client, invitation.UserId);
    }
}
