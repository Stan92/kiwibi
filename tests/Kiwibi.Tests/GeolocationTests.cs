using System.IO.Compression;
using System.Net;
using Kiwibi.Application.Infrastructure.Geolocation;
using Kiwibi.Core.Geolocation;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Kiwibi.Tests;

public class GeolocationTests
{
    private static Dictionary<string, object> Names(params (string Language, string Name)[] names) =>
        new() { ["names"] = names.ToDictionary(n => n.Language, n => (object)n.Name) };

    [Fact]
    public void Un_lieu_se_dit_ville_puis_pays_en_francais_si_possible()
    {
        var record = new Dictionary<string, object>
        {
            ["city"] = Names(("en", "Karlsruhe")), ["country"] = Names(("en", "Germany"), ("fr", "Allemagne")),
        };
        Assert.Equal("Karlsruhe, Allemagne", IpPlaces.Describe(record));
        Assert.Equal("Germany", IpPlaces.Describe(new Dictionary<string, object> { ["country"] = Names(("en", "Germany")) }));
        Assert.Null(IpPlaces.Describe(null));   // adresse privée ou inconnue
        Assert.Null(IpPlaces.Describe(new Dictionary<string, object> { ["location"] = 3 }));
        record["city"] = Names(("en", new string('x', 200)));
        Assert.Equal(IpPlaces.MaxLength, IpPlaces.Describe(record)!.Length);
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request));
        }
    }

    private static (GeolocationUpdater Updater, IpLocator Locator, Server Server, string Directory) New(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var directory = Directory.CreateTempSubdirectory("kiwibi-geo").FullName;
        var (server, clients, clock) = (new Server(answer), Substitute.For<IHttpClientFactory>(), Substitute.For<TimeProvider>());
        clients.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(server, disposeHandler: false));
        clock.GetUtcNow().Returns(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        var locator = new IpLocator();
        var settings = new GeolocationSettings("https://bases.example/ip-{0:yyyy-MM}.mmdb.gz", directory);
        return (new GeolocationUpdater(settings, locator, clients, clock, NullLogger<GeolocationUpdater>.Instance), locator, server, directory);
    }

    private static HttpResponseMessage Packed(byte[] content)
    {
        var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress, leaveOpen: true)) gzip.Write(content);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(packed.ToArray()) };
    }

    [Fact]
    public async Task Une_base_absente_ou_abimee_ne_remplace_rien_et_ne_laisse_rien()
    {
        // Les premiers jours du mois, la base n'est pas encore publiée.
        var (updater, locator, server, directory) = New(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        await Assert.ThrowsAsync<HttpRequestException>(() => updater.RunAsync(default));
        Assert.Equal(["https://bases.example/ip-2026-12.mmdb.gz"], server.Asked);
        Assert.Empty(Directory.GetFiles(directory));

        // Un fichier qui n'est pas une base est refusé avant d'être mis en service.
        (updater, locator, _, directory) = New(_ => Packed("pas une base"u8.ToArray()));
        await Assert.ThrowsAnyAsync<Exception>(() => updater.RunAsync(default));
        Assert.Empty(Directory.GetFiles(directory));
        Assert.Null(locator.File);
        Assert.Null(locator.Locate("203.0.113.50"));
    }
}
