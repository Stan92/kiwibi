using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;

namespace Kiwibi.Tests;

/// <summary>La recherche globale de Kiwibi : sans accent, à une faute près, et seulement dans les lieux qu'on voit.</summary>
[Collection(nameof(CloudCollection))]
public class SearchTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Ce que le navigateur reçoit : le groupe est déjà un texte.</summary>
    private sealed record Found(string Key, string Group, string Icon, string Name, string? Detail, string? Link, Dictionary<string, string>? Query);

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<List<Found>> SearchAsync(HttpClient user, string q) =>
        ReadAsync<List<Found>>(user.GetAsync($"/api/search?q={Uri.EscapeDataString(q)}"));

    [Fact]
    public async Task On_trouve_sans_accent_a_une_faute_pres_et_seulement_dans_ses_lieux()
    {
        var owner = await cloud.NewUserAsync();
        var salon = await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null)));
        var cave = await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Cave", null)));
        var lamp = await ReadAsync<DeviceKeyView>(owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Compteur électrique", salon.Id, null)));
        await ReadAsync<DeviceKeyView>(owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", cave.Id, null)));

        Assert.Empty(await SearchAsync(owner, "e"));
        var found = Assert.Single(await SearchAsync(owner, "electrique"));
        Assert.Equal(("Appareils", "Compteur électrique", "Salon", $"/devices/{lamp.DeviceId}"), (found.Group, found.Name, found.Detail, found.Link));

        // Une faute de frappe : pg_trgm trouve « Salon » pour « Salom ».
        var place = Assert.Single(await SearchAsync(owner, "Salom"), f => f.Group == "Lieux");
        Assert.Equal(("1 appareil", "/devices", salon.Id.ToString()), (place.Detail, place.Link, place.Query!["place"]));

        // Un utilisateur qui ne voit que la cave ne trouve ni le salon ni ses appareils ; d'un membre, il ne trouve que le nom et le rôle.
        var email = $"{Guid.NewGuid():N}@example.com";
        var member = await cloud.MemberAsync(owner, email, MemberRole.User, cave.Id);
        Assert.Empty(await SearchAsync(member, "electrique"));
        Assert.Empty(await SearchAsync(member, "salon"));
        Assert.Single(await SearchAsync(member, "sonde"));
        Assert.Empty(await SearchAsync(member, email[..10]));
        var me = Assert.Single(await SearchAsync(member, "Test"), f => f.Group == "Membres" && f.Detail == "Super administrateur");
        Assert.Null(me.Link);

        // Un administrateur trouve les membres, par nom ou par adresse.
        var person = Assert.Single(await SearchAsync(owner, email[..10]));
        Assert.Equal(("Membres", email, "/users"), (person.Group, person.Detail, person.Link));
    }

    [Fact]
    public async Task La_recherche_se_traduit_et_ne_fuit_pas_vers_un_autre_compte()
    {
        var owner = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest($"Grenier {Guid.NewGuid():N}"[..20], null)));
        var other = await cloud.NewUserAsync();
        Assert.Empty(await SearchAsync(other, place.Name));

        owner.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var found = Assert.Single(await SearchAsync(owner, place.Name));
        Assert.Equal(("Places", "0 devices"), (found.Group, found.Detail));
    }
}
