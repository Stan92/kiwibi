using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Privacy;
using Kiwibi.Cloud.Api;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Une inscription se confirme par un lien envoyé à l'adresse donnée, dans l'heure, sinon elle est effacée.</summary>
[Collection(nameof(CloudCollection))]
public class SignUpTests(CloudFixture cloud)
{
    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private async Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string? form = "", string? trap = null) =>
        await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(
            "Test", "Compte", email, CloudFixture.Password, form == "" ? await CloudFixture.FormAsync(client) : form, trap));

    private Task<HttpResponseMessage> LogInAsync(string email) =>
        cloud.CreateClient().PostAsJsonAsync("/api/auth/login", new LogInRequest(email, CloudFixture.Password));

    private Task<bool> ExistsAsync(string email) => cloud.QueryAsync(db => db.Users.AnyAsync(u => u.Email == email));

    [Fact]
    public async Task L_inscription_attend_le_lien_qui_connecte_une_seule_fois()
    {
        var (client, email) = (cloud.CreateClient(), NewEmail());
        var registered = await RegisterAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, registered.StatusCode);
        Assert.DoesNotContain("accessToken", await registered.Content.ReadAsStringAsync());

        var mail = cloud.Mails.LastTo(email)!;
        Assert.Contains("n'est valable qu'une heure", mail.Content.Note);
        Assert.StartsWith("https://kiwibi.example/confirm-account#", mail.Content.Button!.Url);

        // Avant le lien, pas de connexion : le lien est renvoyé.
        var early = await LogInAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, early.StatusCode);
        Assert.Contains("pas encore confirmée", await early.Content.ReadAsStringAsync());
        Assert.NotSame(mail, cloud.Mails.LastTo(email));

        var token = cloud.SignUpToken(email);
        var confirmed = await client.PostAsJsonAsync("/api/auth/register/confirm", new ConfirmSignUpRequest(token));
        await CloudFixture.UseTokenAsync(client, confirmed);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LogInAsync(email)).StatusCode);
        // Le lien a servi.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cloud.CreateClient().PostAsJsonAsync("/api/auth/register/confirm", new ConfirmSignUpRequest(token))).StatusCode);
    }

    [Fact]
    public async Task Une_adresse_deja_prise_ne_se_trahit_pas_et_son_proprietaire_est_prevenu()
    {
        var email = NewEmail();
        await cloud.NewUserAsync(email);
        var accounts = await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().CountAsync());

        Assert.Equal(HttpStatusCode.Accepted, (await RegisterAsync(cloud.CreateClient(), email)).StatusCode);
        Assert.Equal("Une inscription à Kiwibi avec votre adresse", cloud.Mails.LastTo(email)!.Subject);
        Assert.Equal(accounts, await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task Un_robot_est_ecarte_sans_le_savoir()
    {
        // Le piège rempli : la réponse est celle d'une inscription, mais rien n'est fait.
        var trapped = NewEmail();
        Assert.Equal(HttpStatusCode.Accepted, (await RegisterAsync(cloud.CreateClient(), trapped, trap: "https://spam.example")).StatusCode);
        Assert.False(await ExistsAsync(trapped));
        Assert.Null(cloud.Mails.LastTo(trapped));

        // Sans le ticket de la page, ou avec un faux.
        var direct = NewEmail();
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(cloud.CreateClient(), direct, form: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(cloud.CreateClient(), direct, form: "faux")).StatusCode);
        Assert.False(await ExistsAsync(direct));
    }

    [Fact]
    public void Le_formulaire_rempli_trop_vite_est_refuse()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Kiwibi:Security:SignUpMinimumSeconds"] = "3" }).Build();
        var forms = new SignUpForms(new EphemeralDataProtectionProvider(), clock, settings);
        var form = forms.Create();
        Assert.False(forms.Check(form));
        clock.Now += TimeSpan.FromSeconds(3);
        Assert.True(forms.Check(form));
        Assert.False(forms.Check(null));
    }

    [Fact]
    public async Task Une_inscription_non_confirmee_dans_l_heure_est_effacee()
    {
        var (late, recent, confirmed, invited) = (NewEmail(), NewEmail(), NewEmail(), NewEmail());
        await RegisterAsync(cloud.CreateClient(), late);
        await RegisterAsync(cloud.CreateClient(), recent);
        var boss = await cloud.NewUserAsync(confirmed);
        var place = (await (await boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content
            .ReadFromJsonAsync<Kiwibi.Application.Places.PlaceView>(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!.Id;
        var invitation = await boss.PostAsJsonAsync("/api/users", new AddUserRequest("Invité", invited, MemberRole.User, [place]));
        Assert.True(invitation.IsSuccessStatusCode, await invitation.Content.ReadAsStringAsync());
        // Toutes vieilles de deux heures, sauf la plus récente.
        await cloud.QueryAsync(db => db.Users.Where(u => u.Email != recent && (u.Email == late || u.Email == confirmed || u.Email == invited))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAt, u => u.CreatedAt.AddHours(-2))));
        var account = await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.User!.Email == late).Select(m => m.AccountId).SingleAsync());

        // Trop tard : le lien ne sert plus, la connexion non plus.
        var refused = await cloud.CreateClient().PostAsJsonAsync("/api/auth/register/confirm", new ConfirmSignUpRequest(cloud.SignUpToken(late)));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        await cloud.Services.GetRequiredService<UnconfirmedSignUps>().EraseAsync(CancellationToken.None);
        Assert.False(await ExistsAsync(late));
        Assert.False(await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.Id == account)));
        Assert.True(await ExistsAsync(recent));
        Assert.True(await ExistsAsync(confirmed));
        Assert.True(await ExistsAsync(invited));
    }

    [Fact]
    public async Task Une_connexion_ne_peut_inscrire_que_quelques_comptes_par_heure()
    {
        async Task<HttpStatusCode> TryAsync(string from)
        {
            var client = cloud.CreateClient();
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
            {
                Content = JsonContent.Create(new RegisterRequest("Test", "Compte", NewEmail(), CloudFixture.Password, await CloudFixture.FormAsync(client))),
            };
            request.Headers.Add("X-Forwarded-For", from);
            return (await client.SendAsync(request)).StatusCode;
        }

        // Une plage que nul autre essai n'utilise.
        var robot = $"203.0.113.{Random.Shared.Next(1, 250)}";
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Accepted, await TryAsync(robot));
        Assert.Equal(HttpStatusCode.TooManyRequests, await TryAsync(robot));
        Assert.Equal(HttpStatusCode.Accepted, await TryAsync("198.51.100.77"));
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
