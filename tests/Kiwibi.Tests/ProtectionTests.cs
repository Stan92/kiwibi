using System.Net;
using System.Net.Http.Json;
using Kiwibi.Cloud;
using Kiwibi.Cloud.Api;

namespace Kiwibi.Tests;

public class ProtectionRuleTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    public void Une_connexion_se_reconnait_a_son_adresse_ou_a_son_bloc(string address, string source) =>
        Assert.Equal(source, Protection.Source(IPAddress.Parse(address)));

    [Fact]
    public void La_page_ne_charge_rien_d_ailleurs_sauf_le_fond_de_carte()
    {
        var policy = Protection.ContentPolicy("https://tile.openstreetmap.org/{z}/{x}/{y}.png");
        Assert.Contains("img-src 'self' data: blob: https://tile.openstreetmap.org;", policy);
        Assert.Contains("script-src 'self';", policy);
        Assert.Contains("connect-src 'self';", policy);
        Assert.EndsWith("frame-ancestors 'none'", policy);
        Assert.Contains("img-src 'self' data: blob:;", Protection.ContentPolicy("/tuiles/{z}/{x}/{y}.png"));
    }
}

[Collection(nameof(CloudCollection))]
public class ProtectionTests(CloudFixture cloud)
{
    [Fact]
    public async Task Chaque_reponse_donne_ses_consignes_au_navigateur()
    {
        foreach (var path in new[] { "/", "/api/health", "/api/inconnu" })
        {
            var headers = (await cloud.CreateClient().GetAsync(path)).Headers;
            Assert.Equal("nosniff", headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("strict-origin-when-cross-origin", headers.GetValues("Referrer-Policy").Single());
            Assert.Contains("default-src 'self'", headers.GetValues("Content-Security-Policy").Single());
            Assert.False(headers.Contains("Strict-Transport-Security"));   // en HTTP, la consigne serait ignorée
        }

        // En HTTPS, sous un vrai nom : le navigateur ne reviendra plus en HTTP pendant un an.
        var client = cloud.CreateClient(new() { BaseAddress = new Uri("https://kiwibi.example") });
        Assert.Equal("max-age=31536000", (await client.GetAsync("/api/health")).Headers.GetValues("Strict-Transport-Security").Single());
    }

    [Fact]
    public async Task Une_connexion_qui_essaie_trop_est_freinee_sans_gener_les_autres()
    {
        async Task<HttpStatusCode> TryAsync(string from, string path = "/api/auth/login")
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(new LogInRequest($"{Guid.NewGuid():N}@example.com", "Mauvais-mot-de-passe-1")),
            };
            request.Headers.Add("X-Forwarded-For", from);
            return (await cloud.CreateClient().SendAsync(request)).StatusCode;
        }

        // Une plage que nul autre essai n'utilise : leurs demandes compteraient avec celles-ci.
        var intruder = $"192.0.2.{Random.Shared.Next(1, 250)}";
        for (var i = 0; i < 20; i++) Assert.NotEqual(HttpStatusCode.TooManyRequests, await TryAsync(intruder));
        Assert.Equal(HttpStatusCode.TooManyRequests, await TryAsync(intruder));
        // Le mot de passe oublié compte avec le reste.
        Assert.Equal(HttpStatusCode.TooManyRequests, await TryAsync(intruder, "/api/auth/password/forgotten"));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await TryAsync("198.51.100.9"));

        // Ouvrir la page reste possible : ses réglages et le renouvellement de session ne sont pas comptés.
        var page = new HttpRequestMessage(HttpMethod.Get, "/api/auth/options");
        page.Headers.Add("X-Forwarded-For", intruder);
        Assert.Equal(HttpStatusCode.OK, (await cloud.CreateClient().SendAsync(page)).StatusCode);
    }
}
