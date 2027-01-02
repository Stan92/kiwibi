using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Geocoding;
using Kiwibi.Application.Maps;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Kiwibi.Tests;

public class GeocodingTests
{
    private sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request));
        }
    }

    private static NominatimGeocoder Geocoder(FakeServer server) => new(
        new HttpClient(server) { BaseAddress = new Uri("http://nominatim.test/sous-dossier/") }, new NominatimGeocoder.Guard());

    [Fact]
    public async Task Une_adresse_trouvee_est_lue_et_les_resultats_incomplets_sont_ignores()
    {
        var server = new FakeServer(_ => new HttpResponseMessage
        {
            Content = new StringContent("""
                [{"display_name":"Tour Eiffel, Paris","lat":"48.8582602","lon":"2.2944990","place_id":1},
                 {"display_name":"Sans position"},
                 {"display_name":"Nulle part","lat":"123","lon":"0"}]
                """),
        });

        var found = await Geocoder(server).SearchAsync("Tour Eiffel & Cie?", default);

        Assert.Equal([new AddressView("Tour Eiffel, Paris", new Position(48.8582602, 2.2944990))], found);
        Assert.StartsWith("http://nominatim.test/sous-dossier/search?", server.Asked.Single());
        Assert.EndsWith("&q=Tour%20Eiffel%20%26%20Cie%3F", server.Asked.Single());
    }

    [Fact]
    public async Task Un_serveur_en_panne_n_est_plus_interroge_pendant_un_moment()
    {
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var geocoder = Geocoder(server);

        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<ServiceUnavailableException>(() => geocoder.SearchAsync("Paris", default));

        Assert.Equal(3, server.Asked.Count);
    }

    [Theory]
    [InlineData(MemberRole.User, "Paris", ErrorKind.Forbidden)]
    [InlineData(MemberRole.Administrator, " P ", ErrorKind.Invalid)]
    [InlineData(MemberRole.Administrator, " Paris ", null)]
    public async Task Seul_un_administrateur_cherche_une_adresse(MemberRole role, string text, ErrorKind? refused)
    {
        var geocoder = Substitute.For<IGeocoder>();
        geocoder.SearchAsync(default!, default).ReturnsForAnyArgs([]);

        var result = await new SearchAddressesHandler(new CurrentAccount { Role = role }, geocoder)
            .HandleAsync(new SearchAddresses(text), default);

        Assert.Equal(refused, result.Error?.Kind);
        await geocoder.Received(refused is null ? 1 : 0).SearchAsync("Paris", Arg.Any<CancellationToken>());
    }
}

[Collection(nameof(CloudCollection))]
public class MapTests(CloudFixture cloud)
{
    private sealed record Settings(string TileUrl, string Attribution, bool CanSearch);

    [Fact]
    public async Task La_carte_montre_tous_les_appareils_de_l_utilisateur_et_aucun_autre()
    {
        var user = await cloud.NewUserAsync();
        var place = await (await user.PostAsJsonAsync("/api/places", new Cloud.Api.PlaceRequest("Maison", new Position(48.85, 2.35))))
            .Content.ReadFromJsonAsync<Application.Places.PlaceView>();
        for (var i = 0; i < 11; i++)
            (await user.PostAsJsonAsync("/api/devices", new Cloud.Api.DeviceRequest(
                $"Appareil {i:00}", place!.Id, i == 0 ? new Position(48.86, 2.36) : null))).EnsureSuccessStatusCode();

        var devices = await user.GetFromJsonAsync<List<DeviceView>>("/api/map/devices");
        Assert.Equal(11, devices!.Count);
        Assert.Equal(new Position(48.86, 2.36), devices[0].Position);
        Assert.Null(devices[1].Position);

        var stranger = await cloud.NewUserAsync();
        Assert.Empty((await stranger.GetFromJsonAsync<List<DeviceView>>("/api/map/devices"))!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/map/devices")).StatusCode);
    }

    [Fact]
    public async Task La_liste_legere_dit_l_essentiel_et_se_relit_par_morceaux()
    {
        var user = await cloud.NewUserAsync();
        var place = await (await user.PostAsJsonAsync("/api/places", new Cloud.Api.PlaceRequest("Maison", new Position(48.85, 2.35))))
            .Content.ReadFromJsonAsync<Application.Places.PlaceView>();
        var ids = new List<string>();
        foreach (var name in new[] { "Ampoules", "Frigo", "Porte" })
            ids.Add((await (await user.PostAsJsonAsync("/api/devices", new Cloud.Api.DeviceRequest(name, place!.Id, null)))
                .Content.ReadFromJsonAsync<DeviceKeyView>())!.DeviceId);
        var seen = DateTimeOffset.UtcNow.AddHours(-2);
        await cloud.AsAccountOfAsync(ids[0], async db =>
        {
            (await db.Devices.SingleAsync(d => d.Id == ids[0])).Elements = [new Element("a1b2c3d4", "light", "Lampe du salon"), new Element("e5f6a7b8", "light", "")];
            var fridge = await db.Devices.SingleAsync(d => d.Id == ids[1]);
            fridge.LastSeenAt = seen;
            foreach (var (metric, value) in new[] { ("battery", 80.0), ("humidity", 40), ("temperature", 4.2) })
                fridge.Latest.Add(new LatestValue { DeviceId = fridge.Id, Metric = metric, Value = value, At = seen });
        });

        var all = (await user.GetFromJsonAsync<List<MapDevice>>("/api/map/things"))!;
        Assert.Equal(["Ampoules", "Frigo", "Porte"], all.Select(d => d.Name));
        Assert.Equal(["a1b2c3d4", "e5f6a7b8"], all[0].Objects.Select(o => o.Id));
        Assert.Equal("Lampe du salon", all[0].Objects[0].Name);
        Assert.Equal(("temperature", 4.2), (all[1].Value!.Metric, all[1].Value!.Value));
        Assert.NotNull(all[1].LastSeenAt);
        Assert.Null(all[2].Value);

        // Ceux qui ont changé seulement ; un appareil d'un autre compte n'y est jamais.
        Assert.Equal("Porte", Assert.Single((await user.GetFromJsonAsync<List<MapDevice>>($"/api/map/things?ids={ids[2]},inconnu"))!).Name);
        var stranger = await cloud.NewUserAsync();
        Assert.Empty((await stranger.GetFromJsonAsync<List<MapDevice>>($"/api/map/things?ids={string.Join(',', ids)}"))!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/map/things")).StatusCode);
    }

    [Theory]
    [InlineData("br", "br")]
    [InlineData("gzip", "gzip")]
    [InlineData("gzip, br", "br")]
    [InlineData("identity", null)]
    public async Task L_api_repond_compresse_dans_ce_que_connait_le_navigateur(string known, string? used)
    {
        var user = await cloud.NewUserAsync();
        using var ask = new HttpRequestMessage(HttpMethod.Get, "/api/catalog");
        ask.Headers.TryAddWithoutValidation("Accept-Encoding", known);
        using var answer = await user.SendAsync(ask);
        answer.EnsureSuccessStatusCode();
        Assert.Equal(used, answer.Content.Headers.ContentEncoding.SingleOrDefault());
    }

    [Fact]
    public async Task Sans_serveur_de_recherche_l_interface_ne_la_propose_pas()
    {
        var user = await cloud.NewUserAsync();
        var settings = await user.GetFromJsonAsync<Settings>("/api/map");
        Assert.Contains("{z}", settings!.TileUrl);
        Assert.False(settings.CanSearch);
        Assert.Equal(HttpStatusCode.NotFound,
            (await user.PostAsJsonAsync("/api/map/search", new SearchAddresses("Paris"))).StatusCode);
    }
}
