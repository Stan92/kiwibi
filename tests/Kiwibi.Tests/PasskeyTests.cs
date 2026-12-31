using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les clés d'accès : ajoutées depuis « Mon compte », puis la connexion sans mot de passe ni second code.</summary>
[Collection(nameof(CloudCollection))]
public class PasskeyTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<JsonElement> ChallengeAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, JsonElement credential, JsonElement challenge, string name = "iPhone de test") =>
        client.PostAsJsonAsync("/api/me/passkeys", new PasskeyRequest(credential, challenge.GetProperty("state").GetString(), name));

    /// <summary>Une clé ajoutée par ce client, avec son authentificateur.</summary>
    private static async Task<FakeAuthenticator> AddedAsync(HttpClient client)
    {
        var authenticator = new FakeAuthenticator();
        var challenge = await ChallengeAsync(client.PostAsJsonAsync("/api/me/passkeys/options", new ConfirmRequest(CloudFixture.Password)));
        var added = await AddAsync(client, authenticator.Create(challenge.GetProperty("options")), challenge);
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        return authenticator;
    }

    private async Task<HttpResponseMessage> SignInAsync(FakeAuthenticator authenticator, bool verified = true)
    {
        var client = cloud.CreateClient();
        var challenge = await ChallengeAsync(client.PostAsync("/api/auth/passkey/options", null));
        return await client.PostAsJsonAsync("/api/auth/passkey", new PasskeyRequest(
            authenticator.Sign(challenge.GetProperty("options"), verified), challenge.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task Une_cle_ajoutee_avec_le_mot_de_passe_connecte_sans_second_code_et_le_journal_le_dit()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var client = await cloud.NewUserAsync(email);

        // Sans le bon mot de passe, pas de clé.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/me/passkeys/options", new ConfirmRequest("faux"))).StatusCode);

        using var phone = new FakeAuthenticator();
        var challenge = await ChallengeAsync(client.PostAsJsonAsync("/api/me/passkeys/options", new ConfirmRequest(CloudFixture.Password)));
        var options = challenge.GetProperty("options");
        Assert.Equal("required", options.GetProperty("authenticatorSelection").GetProperty("userVerification").GetString());
        var credential = phone.Create(options);
        var added = await AddAsync(client, credential, challenge);
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        // Le même échange ne sert qu'une fois.
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, credential, challenge)).StatusCode);

        var mine = (await client.GetFromJsonAsync<List<PasskeyView>>("/api/me/passkeys", Json))!;
        Assert.Equal(phone.Id, Assert.Single(mine).Id);
        Assert.Equal("iPhone de test", mine[0].Name);
        Assert.Null(mine[0].LastUsedAt);
        Assert.Contains(cloud.Mails.AllTo(email), m => m.Subject == "Une clé d'accès a été ajoutée à votre compte Kiwibi"
            && m.Content.Paragraphs.Any(p => p.Contains("« iPhone de test »")));

        // Même avec la double authentification, la clé suffit : elle a vérifié la personne.
        await cloud.QueryAsync(db => db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.TwoFactorEnabled, true)));
        var signedIn = await SignInAsync(phone);
        Assert.True(signedIn.IsSuccessStatusCode, await signedIn.Content.ReadAsStringAsync());
        var response = (await signedIn.Content.ReadFromJsonAsync<SignInResponse>())!;
        Assert.False(response.TwoFactorRequired);
        var other = cloud.CreateClient();
        other.DefaultRequestHeaders.Authorization = new("Bearer", response.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/me")).StatusCode);

        var journal = (await client.GetFromJsonAsync<Page<SignInView>>("/api/sign-ins", new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        }))!.Items;
        Assert.True(journal[0].Passkey);
        Assert.False(journal[^1].Passkey);
        Assert.NotNull(Assert.Single((await client.GetFromJsonAsync<List<PasskeyView>>("/api/me/passkeys", Json))!).LastUsedAt);

        // Une réponse sans vérification de la personne (simple toucher) ne suffit pas.
        Assert.Equal(HttpStatusCode.BadRequest, (await SignInAsync(phone, verified: false)).StatusCode);
    }

    [Fact]
    public async Task Une_cle_faite_pour_un_autre_site_est_refusee()
    {
        var client = await cloud.NewUserAsync();
        using var phishing = new FakeAuthenticator("https://kiwibi.example.net");
        var challenge = await ChallengeAsync(client.PostAsJsonAsync("/api/me/passkeys/options", new ConfirmRequest(CloudFixture.Password)));
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, phishing.Create(challenge.GetProperty("options")), challenge)).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<List<PasskeyView>>("/api/me/passkeys", Json))!);
    }

    [Fact]
    public async Task Une_cle_se_renomme_et_ne_se_supprime_qu_avec_le_mot_de_passe()
    {
        var client = await cloud.NewUserAsync();
        using var phone = await AddedAsync(client);

        Assert.True((await client.PutAsJsonAsync($"/api/me/passkeys/{phone.Id}", new PasskeyNameRequest("Ordinateur du bureau"))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/me/passkeys/{phone.Id}", new PasskeyNameRequest(" "))).StatusCode);
        Assert.Equal("Ordinateur du bureau", Assert.Single((await client.GetFromJsonAsync<List<PasskeyView>>("/api/me/passkeys", Json))!).Name);

        // La clé d'un autre est introuvable.
        var stranger = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound,
            (await stranger.PostAsJsonAsync($"/api/me/passkeys/{phone.Id}/remove", new ConfirmRequest(CloudFixture.Password))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/me/passkeys/{phone.Id}/remove", new ConfirmRequest("faux"))).StatusCode);
        Assert.True((await client.PostAsJsonAsync($"/api/me/passkeys/{phone.Id}/remove", new ConfirmRequest(CloudFixture.Password))).IsSuccessStatusCode);
        Assert.Empty((await client.GetFromJsonAsync<List<PasskeyView>>("/api/me/passkeys", Json))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignInAsync(phone)).StatusCode);
    }
}
