using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Geocoding;
using Kiwibi.Application.Maps;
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
