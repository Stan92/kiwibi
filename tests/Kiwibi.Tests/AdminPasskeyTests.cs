using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Mails;
using NSubstitute;

namespace Kiwibi.Tests;

/// <summary>Les clés d'accès d'un collaborateur : le même code que Kiwibi, ses propres tables et son journal.</summary>
[Collection(nameof(AdminCollection))]
public class AdminPasskeyTests(AdminFixture admin)
{
    private static async Task<JsonElement> ChallengeAsync(Task<HttpResponseMessage> sending) =>
        await AdminFixture.ReadAsync<JsonElement>(await sending);

    private async Task<HttpResponseMessage> SignInAsync(FakeAuthenticator authenticator, HttpClient? client = null)
    {
        client ??= admin.CreateClient();
        var challenge = await ChallengeAsync(client.PostAsync("/api/auth/passkey/options", null));
        return await client.PostAsJsonAsync("/api/auth/passkey", new PasskeyRequest(
            authenticator.Sign(challenge.GetProperty("options")), challenge.GetProperty("state").GetString()));
    }

    [Fact]
    public async Task Une_cle_ajoutee_ouvre_la_session_sans_mot_de_passe_ni_second_code()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/me/passkeys/options", new ConfirmRequest("faux"))).StatusCode);

        using var phone = new FakeAuthenticator();
        var challenge = await ChallengeAsync(client.PostAsJsonAsync("/api/me/passkeys/options", new ConfirmRequest(AdminFixture.Password)));
        var added = await client.PostAsJsonAsync("/api/me/passkeys",
            new PasskeyRequest(phone.Create(challenge.GetProperty("options")), challenge.GetProperty("state").GetString(), "Téléphone"));
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        Assert.Equal("Téléphone", Assert.Single(await AdminFixture.ReadAsync<List<PasskeyView>>(await client.GetAsync("/api/me/passkeys"))).Name);
        Assert.Contains(admin.Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Mail>(),
            m => m.To == email && m.Subject.ToString().StartsWith("Une clé d'accès a été ajoutée"));

        // Sa double authentification est active : la clé l'en dispense, sans détour par le second code.
        var other = admin.CreateClient();
        var step = await AdminFixture.ReadAsync<SignInStep>(await SignInAsync(phone, other));
        Assert.Equal(SignInStep.Done, step.Next);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/me")).StatusCode);

        var journal = (await AdminFixture.ReadAsync<Page<ActionView>>(await client.GetAsync("/api/journal"))).Items;
        Assert.Contains(journal, a => a.Kind == ActionKinds.SignIn && a.Detail == "clé d'accès");
        Assert.Contains(journal, a => a.Kind == ActionKinds.PasskeyAdded && a.Detail == "Téléphone");

        // Retirée, elle n'ouvre plus rien.
        Assert.True((await client.PostAsJsonAsync($"/api/me/passkeys/{phone.Id}/remove", new ConfirmRequest(AdminFixture.Password))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SignInAsync(phone)).StatusCode);
    }

    [Fact]
    public async Task Une_cle_de_Kiwibi_n_ouvre_pas_l_administration()
    {
        // Même personne, même appareil, mais une clé créée pour un autre site : l'administration ne la connaît pas.
        using var stranger = new FakeAuthenticator();
        var (client, _) = await admin.NewOperatorAsync();
        var challenge = await ChallengeAsync(client.PostAsync("/api/auth/passkey/options", null));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/passkey", new PasskeyRequest(
            stranger.Sign(challenge.GetProperty("options")), challenge.GetProperty("state").GetString()))).StatusCode);
    }
}
