using System.Net;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Radio;
using Kiwibi.Application.Radio;
using NSubstitute;

namespace Kiwibi.Tests;

public class RadioTests
{
    private sealed class FakeServer(string json) : HttpMessageHandler
    {
        public string? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    [Fact]
    public async Task Seules_les_stations_lisibles_par_une_carte_sont_proposees()
    {
        var server = new FakeServer("""
            [{"name":" FIP \t Jazz ","url_resolved":"http://radio.test/jazz","codec":"AAC","bitrate":192,"hls":0},
             {"name":"Doublon","url_resolved":"http://radio.test/jazz","codec":"AAC","bitrate":192,"hls":0},
             {"name":"HLS","url_resolved":"http://radio.test/a.m3u8","codec":"AAC","bitrate":107,"hls":1},
             {"name":"Ogg","url_resolved":"http://radio.test/ogg","codec":"OGG","bitrate":128,"hls":0},
             {"name":"Piège","url_resolved":"javascript:alert(1)","codec":"MP3","bitrate":128,"hls":0},
             {"name":null,"url_resolved":null,"codec":"MP3","bitrate":0,"hls":0},
             {"name":"Une radio dont le nom est bien trop long pour la carte","url_resolved":"https://radio.test/b","codec":"MP3","bitrate":128,"hls":0}]
            """);
        var directory = new RadioBrowser(new HttpClient(server) { BaseAddress = new Uri("http://annuaire.test/") }, new RadioBrowser.Guard());

        var found = await directory.SearchAsync(new StationSearch("jazz & co", "rock", true), default);

        Assert.Equal([new("FIP Jazz", "http://radio.test/jazz", "AAC", 192),
            new("Une radio dont le nom est bien trop long", "https://radio.test/b", "MP3", 128)], found);
        Assert.EndsWith("&name=jazz%20%26%20co&countrycode=FR", server.Asked);
    }

    [Theory]
    [InlineData(MemberRole.User, "jazz", ErrorKind.Forbidden)]
    [InlineData(MemberRole.Administrator, "jazz", null)]
    [InlineData(MemberRole.Administrator, null, null)]
    public async Task Seul_un_administrateur_cherche_une_station(MemberRole role, string? name, ErrorKind? refused)
    {
        var directory = Substitute.For<IRadioDirectory>();
        directory.SearchAsync(default!, default).ReturnsForAnyArgs([]);
        var result = await new SearchStationsHandler(new CurrentAccount { Role = role }, directory)
            .HandleAsync(new StationSearch(name, null, false), default);
        Assert.Equal(refused, result.Error?.Kind);
    }
}
