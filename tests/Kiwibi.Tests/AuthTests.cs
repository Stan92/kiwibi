using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Cloud.Api;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class AuthTests(CloudFixture cloud)
{
    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    /// <summary>Un client qui ne range pas les cookies : le test les manipule lui-même.</summary>
    private HttpClient Bare() => cloud.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static string RefreshOf(HttpResponseMessage response) => response.Headers.GetValues("Set-Cookie")
        .Single(c => c.StartsWith("kiwibi_refresh=")).Split(';')[0];

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", cookie);
        return client.SendAsync(request);
    }

    private static async Task<HttpStatusCode> MeAsync(HttpClient client) => (await client.GetAsync("/api/me")).StatusCode;

    private static Task<HttpResponseMessage> LogInAsync(HttpClient client, string email, string password = CloudFixture.Password) =>
        client.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, password));

    [Fact]
    public async Task Le_cookie_de_renouvellement_est_illisible_par_un_script_et_limite_a_la_connexion()
    {
        var response = await cloud.SignUpAsync(Bare(), NewEmail());
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("kiwibi_refresh="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Un_jeton_de_renouvellement_reutilise_coupe_la_session()
    {
        var client = Bare();
        var registered = await cloud.SignUpAsync(client, NewEmail());
        var first = RefreshOf(registered);

        var renewed = await RefreshAsync(client, first);
        await CloudFixture.UseTokenAsync(client, renewed);
        Assert.NotEqual(first, RefreshOf(renewed));
        // Deux onglets au même instant : permis.
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, first)).StatusCode);

        // Plus tard, l'ancien jeton ne peut venir que d'une copie.
        await cloud.QueryAsync(db => db.RefreshTokens.Where(t => t.UsedAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, t => t.UsedAt!.Value.AddMinutes(-5))));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, first)).StatusCode);

        // Le voleur et le propriétaire perdent tous deux l'accès, même avec un jeton d'accès encore valable.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, RefreshOf(renewed))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task Se_deconnecter_ou_revoquer_une_session_agit_aussitot()
    {
        var email = NewEmail();
        var first = await cloud.NewUserAsync(email);
        var second = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(second, await LogInAsync(second, email));

        var sessions = (await first.GetFromJsonAsync<List<SessionView>>("/api/me/sessions"))!;
        Assert.Equal(2, sessions.Count);
        (await first.DeleteAsync($"/api/me/sessions/{sessions.Single(s => !s.Current).Id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(second));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(first));

        (await first.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(first));
    }

    [Fact]
    public async Task On_ne_revoque_pas_la_session_d_un_autre()
    {
        var (mine, other) = (await cloud.NewUserAsync(), await cloud.NewUserAsync());
        var session = Assert.Single((await other.GetFromJsonAsync<List<SessionView>>("/api/me/sessions"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await mine.DeleteAsync($"/api/me/sessions/{session.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(other));
    }

    [Fact]
    public async Task Un_jeton_modifie_est_refuse()
    {
        var user = await cloud.NewUserAsync();
        var token = user.DefaultRequestHeaders.Authorization!.Parameter!;
        var parts = token.Split('.');
        foreach (var forged in new[] { $"{parts[0]}.{parts[1]}.", $"{parts[0]}.{parts[1]}.{new string('A', parts[2].Length)}" })
        {
            user.DefaultRequestHeaders.Authorization = new("Bearer", forged);
            Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(user));
        }
    }

    [Fact]
    public async Task Trop_de_mauvais_mots_de_passe_bloquent_la_connexion()
    {
        var email = NewEmail();
        await cloud.NewUserAsync(email);
        var client = cloud.CreateClient();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await LogInAsync(client, email, "mauvais-mot-de-passe")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LogInAsync(client, email)).StatusCode);
    }

    [Fact]
    public async Task Un_compte_suspendu_n_a_plus_acces_et_le_retrouve_ensuite()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        Task<int> SuspendAsync(DateTimeOffset? at) => cloud.QueryAsync(db => db.Accounts
            .Where(a => db.Memberships.Any(m => m.AccountId == a.Id && m.User!.Email == email))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SuspendedAt, at)));

        Assert.Equal(1, await SuspendAsync(DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Forbidden, await MeAsync(user));
        await SuspendAsync(null);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(user));
    }

    [Fact]
    public async Task La_double_authentification_demande_un_second_code()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var setup = (await (await user.PostAsync("/api/me/two-factor/prepare", null)).Content.ReadFromJsonAsync<TwoFactorSetupView>())!;
        Assert.Equal(HttpStatusCode.BadRequest,
            (await user.PostAsJsonAsync("/api/me/two-factor/enable", new EnableTwoFactorRequest("000000x", CloudFixture.Password))).StatusCode);
        // Une page laissée ouverte ne suffit pas pour enfermer son propriétaire dehors.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await user.PostAsJsonAsync("/api/me/two-factor/enable", new EnableTwoFactorRequest(Totp(setup.Key), "autre"))).StatusCode);
        var enabled = await user.PostAsJsonAsync("/api/me/two-factor/enable", new EnableTwoFactorRequest(Totp(setup.Key), CloudFixture.Password));
        var recovery = (await enabled.Content.ReadFromJsonAsync<RecoveryCodesView>())!.Codes;
        Assert.Equal(8, recovery.Length);

        var client = cloud.CreateClient();
        // Le mot de passe seul ne donne aucun jeton.
        var step = (await (await LogInAsync(client, email)).Content.ReadFromJsonAsync<SignInResponse>())!;
        Assert.True(step is { TwoFactorRequired: true, AccessToken: null });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/auth/refresh", null)).StatusCode);

        Task<HttpResponseMessage> ConfirmAsync(HttpClient c, string code) => c.PostAsJsonAsync("/api/auth/two-factor", new CodeRequest(code));
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(client, "mauvais")).StatusCode);
        await CloudFixture.UseTokenAsync(client, await ConfirmAsync(client, Totp(setup.Key)));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        // Le journal : l'inscription, le mauvais code, puis la connexion. Le mot de passe seul n'est pas une connexion.
        Assert.Equal([SignInKind.Success, SignInKind.WrongCode, SignInKind.Success], await cloud.QueryAsync(db =>
            db.SignIns.Where(s => s.User!.Email == email).OrderBy(s => s.Id).Select(s => s.Kind).ToListAsync()));

        // Sans le premier mot de passe, un code ne sert à rien.
        Assert.Equal(HttpStatusCode.Unauthorized, (await ConfirmAsync(cloud.CreateClient(), Totp(setup.Key))).StatusCode);

        // Un code de secours marche, une seule fois.
        var third = cloud.CreateClient();
        await LogInAsync(third, email);
        Assert.Equal(HttpStatusCode.OK, (await ConfirmAsync(third, recovery[0])).StatusCode);
        await LogInAsync(third, email);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(third, recovery[0])).StatusCode);

        // De nouveaux codes remplacent les anciens.
        Assert.Equal(new TwoFactorView(true, 7), await user.GetFromJsonAsync<TwoFactorView>("/api/me/two-factor"));
        const string codes = "/api/me/two-factor/recovery-codes";
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync(codes, new CodeRequest("mauvais"))).StatusCode);
        var fresh = (await (await user.PostAsJsonAsync(codes, new CodeRequest(Totp(setup.Key)))).Content.ReadFromJsonAsync<RecoveryCodesView>())!.Codes;
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(third, recovery[1])).StatusCode);

        // Désactivée avec un code : le mot de passe suffit de nouveau.
        (await user.PostAsJsonAsync("/api/me/two-factor/disable", new CodeRequest(fresh[0]))).EnsureSuccessStatusCode();
        await CloudFixture.UseTokenAsync(third, await LogInAsync(third, email));
    }

    [Fact]
    public async Task Changer_de_mot_de_passe_deconnecte_les_autres_navigateurs()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var other = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(other, await LogInAsync(other, email));
        Task<HttpResponseMessage> ChangeAsync(string? now, string? next) =>
            user.PostAsJsonAsync("/api/me/password", new PasswordRequest(now, next));

        Assert.Equal(HttpStatusCode.BadRequest, (await ChangeAsync("mauvais", "Un-nouveau-mot-2-passe")).StatusCode);
        var tooShort = await ChangeAsync(CloudFixture.Password, "court");
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.Contains("au moins 10", await tooShort.Content.ReadAsStringAsync());
        foreach (var (weak, missing) in new[]
                 {
                     ("MOT-DE-PASSE-1", "une minuscule"), ("mot-de-passe-1", "une majuscule"),
                     ("Mot-de-passe", "un chiffre"), ("Motdepasse1", "un caractère spécial"),
                 })
            Assert.Contains(missing, (await (await ChangeAsync(CloudFixture.Password, weak)).Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(other));

        (await ChangeAsync(CloudFixture.Password, "Un-nouveau-mot-2-passe")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, await MeAsync(user));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(other));
        Assert.Equal(HttpStatusCode.BadRequest, (await LogInAsync(other, email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LogInAsync(other, email, "Un-nouveau-mot-2-passe")).StatusCode);
    }

    [Fact]
    public async Task Chacun_garde_sa_langue_parmi_celles_proposees()
    {
        var user = await cloud.NewUserAsync(NewEmail());
        string? Language(JsonElement me) => me.GetProperty("language").GetString();
        Assert.Null(Language(await user.GetFromJsonAsync<JsonElement>("/api/me")));

        Assert.Equal(HttpStatusCode.NoContent, (await user.PutAsJsonAsync("/api/me/language", new LanguageRequest("EN"))).StatusCode);
        Assert.Equal("en", Language(await user.GetFromJsonAsync<JsonElement>("/api/me")));
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsJsonAsync("/api/me/language", new LanguageRequest("de"))).StatusCode);
        Assert.Equal("en", Language(await user.GetFromJsonAsync<JsonElement>("/api/me")));
    }

    [Fact]
    public async Task Chacun_change_son_nom_et_le_super_administrateur_celui_du_compte()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        (await user.PutAsJsonAsync("/api/me", new ProfileRequest(" Camille ", "Famille Martin"))).EnsureSuccessStatusCode();
        var profile = await user.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(("Camille", "Famille Martin"),
            (profile.GetProperty("displayName").GetString(), profile.GetProperty("accountName").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsJsonAsync("/api/me", new ProfileRequest(" ", null))).StatusCode);

        await cloud.QueryAsync(db => db.Memberships.Where(m => m.User!.Email == email)
            .IgnoreQueryFilters().ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, MemberRole.Administrator)));
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync("/api/me", new ProfileRequest("Cam", "Autre"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PutAsJsonAsync("/api/me", new ProfileRequest("Cam", null))).StatusCode);
    }

    [Fact]
    public async Task La_page_est_prevenue_en_direct_de_son_compte_seulement()
    {
        var (owner, stranger) = (await cloud.NewUserAsync(), await cloud.NewUserAsync());
        await using var ownerLive = Live(owner);
        await using var strangerLive = Live(stranger);
        var heard = new TaskCompletionSource<string?>();
        var leaked = false;
        ownerLive.On<string, string?>("changed", (_, device) => heard.TrySetResult(device));
        strangerLive.On<string, string?>("changed", (_, _) => leaked = true);
        await ownerLive.StartAsync();
        await strangerLive.StartAsync();

        var place = await (await owner.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))
            .Content.ReadFromJsonAsync<Application.Places.PlaceView>();
        var access = await (await owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place!.Id, null)))
            .Content.ReadFromJsonAsync<Application.Devices.DeviceKeyView>();
        await using var device = cloud.Connectable(access!);
        await device.ConnectAsync();

        Assert.Equal(access!.DeviceId, await heard.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await Task.Delay(300);
        Assert.False(leaked);
    }

    private HubConnection Live(HttpClient user) => new HubConnectionBuilder()
        .WithUrl(new Uri(cloud.Server.BaseAddress, LiveHub.Path), options =>
        {
            options.Transports = HttpTransportType.LongPolling;   // le serveur de test n'ouvre pas de vrai WebSocket
            options.HttpMessageHandlerFactory = _ => cloud.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult(user.DefaultRequestHeaders.Authorization!.Parameter);
        }).Build();

    /// <summary>Le code que l'application du téléphone afficherait (RFC 6238).</summary>
    internal static string Totp(string key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(key.TrimEnd('=').Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
        var secret = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(secret, counter);
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xf)) & 0x7fffffff;
        return (value % 1_000_000).ToString("D6");
    }
}
