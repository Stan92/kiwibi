using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Le journal des connexions : ce qui s'y écrit, qui le lit, et combien de temps il est gardé.</summary>
[Collection(nameof(CloudCollection))]
public class SignInTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<List<SignInView>> SignInsAsync(HttpClient by, string query = "") =>
        (await ReadAsync<Page<SignInView>>(by.GetAsync($"/api/sign-ins{query}"))).Items;

    /// <summary>Une connexion telle qu'elle arrive derrière nginx : avec l'adresse du visiteur et son navigateur.</summary>
    private async Task<HttpStatusCode> LogInAsync(string email, string password, string address, string browser)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new LogInRequest(email, password)) };
        request.Headers.Add("X-Forwarded-For", address);
        request.Headers.UserAgent.ParseAdd(browser);
        return (await cloud.CreateClient().SendAsync(request)).StatusCode;
    }

    private async Task<HttpClient> MemberAsync(HttpClient by, string name, string email, MemberRole role, params Guid[] places)
    {
        var invitation = await ReadAsync<InvitationView>(by.PostAsJsonAsync("/api/users", new AddUserRequest(name, email, role, places), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return client;
    }

    private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
    private const string Firefox = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0";

    [Fact]
    public async Task Une_connexion_qui_ne_ressemble_pas_aux_precedentes_est_signalee_par_e_mail()
    {
        var email = NewEmail();
        await cloud.NewUserAsync(email);
        string? Warning() => cloud.Mails.LastTo(email)?.Subject;

        // La première vraie connexion, puis la même une seconde fois, même après une mise à jour du navigateur.
        Assert.Equal(HttpStatusCode.OK, await LogInAsync(email, CloudFixture.Password, "203.0.113.50", Chrome));
        var first = cloud.Mails.LastTo(email);
        Assert.Equal(HttpStatusCode.OK, await LogInAsync(email, CloudFixture.Password, "203.0.113.50", Chrome.Replace("140.", "141.")));
        Assert.Same(first, cloud.Mails.LastTo(email));

        // Un autre navigateur : prévenu, avec de quoi reconnaître la connexion.
        Assert.Equal(HttpStatusCode.OK, await LogInAsync(email, CloudFixture.Password, "203.0.113.50", Firefox));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Nouvelle connexion à votre compte Kiwibi", mail.Subject);
        Assert.False(mail.Limited);
        Assert.Contains("depuis Firefox sur Windows, adresse 203.0.113.50 (Testville, France).", mail.Content.Paragraphs[1]);
        Assert.Equal("https://kiwibi.example/account", mail.Content.Button!.Url);

        // Le même navigateur depuis un autre pays : prévenu aussi. Un mot de passe refusé ne prévient pas.
        Assert.Equal(HttpStatusCode.BadRequest, await LogInAsync(email, "Mauvais-mot-de-passe-1", "198.51.100.7", "Mozilla/5.0 (Macintosh) Safari/605"));
        Assert.Same(mail, cloud.Mails.LastTo(email));
        Assert.Equal(HttpStatusCode.OK, await LogInAsync(email, CloudFixture.Password, "198.51.100.7", Firefox));
        Assert.NotSame(mail, cloud.Mails.LastTo(email));
        Assert.Contains("(Ailleurs, Allemagne)", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);
        Assert.Equal("Nouvelle connexion à votre compte Kiwibi", Warning());
    }

    [Fact]
    public async Task Chaque_connexion_reussie_ou_refusee_est_notee_avec_son_adresse()
    {
        var email = NewEmail();
        var boss = await cloud.NewUserAsync(email);
        Assert.Equal(HttpStatusCode.BadRequest, await LogInAsync(email, "Mauvais-mot-de-passe-1", "203.0.113.50", "Mozilla/5.0 (Intrus)"));
        Assert.Equal(HttpStatusCode.OK, await LogInAsync(email, CloudFixture.Password, "2001:db8::17", "Mozilla/5.0 (Maison)"));
        // Une adresse inconnue n'appartient à aucun compte : personne ne pourrait la lire.
        Assert.Equal(HttpStatusCode.BadRequest, await LogInAsync(NewEmail(), CloudFixture.Password, "203.0.113.50", "Mozilla/5.0 (Intrus)"));

        var signIns = await SignInsAsync(boss);
        Assert.Equal(
            [(SignInKind.Success, "2001:db8::17", "Mozilla/5.0 (Maison)"), (SignInKind.WrongPassword, "203.0.113.50", "Mozilla/5.0 (Intrus)"), (SignInKind.Success, null, null)],
            signIns.Select(s => (s.Kind, s.Address, string.IsNullOrEmpty(s.Browser) ? null : s.Browser)));
        Assert.All(signIns, s => Assert.Equal(("Test", email), (s.DisplayName, s.Email)));
        // Le lieu approximatif de l'adresse, quand la base le connaît.
        Assert.Equal([null, "Testville, France", null], signIns.Select(s => s.Place));

        Assert.Equal(SignInKind.WrongPassword, Assert.Single(await SignInsAsync(boss, "?kind=refused")).Kind);
        Assert.Equal(2, (await SignInsAsync(boss, "?kind=success")).Count);

        // Gardées aussi sur l'utilisateur : le journal des connexions finit par s'effacer.
        var successes = signIns.Where(s => s.Kind == SignInKind.Success).Select(s => s.At).ToList();
        var user = await cloud.QueryAsync(db => db.Users.Where(u => u.Email == email).Select(u => new { u.FirstSignInAt, u.LastSignInAt }).SingleAsync());
        Assert.Equal((successes.Min(), successes.Max()), (user.FirstSignInAt!.Value, user.LastSignInAt!.Value));

        // Un autre compte n'en voit rien, et sans connexion on ne lit rien.
        Assert.Single(await SignInsAsync(await cloud.NewUserAsync()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/sign-ins")).StatusCode);

        // Chacun retrouve ses propres connexions dans son export.
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await (await boss.PostAsJsonAsync(
            "/api/me/export", new ConfirmRequest(CloudFixture.Password))).Content.ReadAsByteArrayAsync()));
        using var profile = new StreamReader(zip.GetEntry("profil.json")!.Open());
        Assert.Contains("203.0.113.50", await profile.ReadToEndAsync());
    }

    [Fact]
    public async Task Le_journal_se_filtre_et_suit_les_roles_et_les_lieux()
    {
        var boss = await cloud.NewUserAsync();
        async Task<Guid> PlaceAsync(string name) => (await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;
        var (house, office) = (await PlaceAsync("Maison"), await PlaceAsync("Bureau"));
        var (adminEmail, helperEmail, userEmail) = (NewEmail(), NewEmail(), NewEmail());
        var admin = await MemberAsync(boss, "Camille Régisseur", adminEmail, MemberRole.Administrator, house);
        await MemberAsync(boss, "Élodie Aide", helperEmail, MemberRole.User, house);
        var user = await MemberAsync(boss, "Noé Bureau", userEmail, MemberRole.User, office);

        // Le super administrateur voit tout le monde, du plus récent au plus ancien.
        Assert.Equal(["Noé Bureau", "Élodie Aide", "Camille Régisseur", "Test"], (await SignInsAsync(boss)).Select(s => s.DisplayName));
        // Un administrateur ne voit que ceux qui partagent un de ses lieux ; un utilisateur ne voit rien.
        Assert.Equal(["Élodie Aide", "Camille Régisseur"], (await SignInsAsync(admin)).Select(s => s.DisplayName));
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/sign-ins")).StatusCode);

        // Par nom, sans tenir compte des accents ni des majuscules, ou par adresse e-mail.
        Assert.Equal(["Élodie Aide"], (await SignInsAsync(boss, "?search=elodie")).Select(s => s.DisplayName));
        Assert.Equal(["Noé Bureau"], (await SignInsAsync(boss, $"?search={userEmail[..12]}")).Select(s => s.DisplayName));
        Assert.Empty(await SignInsAsync(admin, "?search=bureau"));

        // Par période : le début est compris, la fin exclue.
        var at = (await SignInsAsync(boss, "?search=elodie")).Single().At;
        string Day(DateTimeOffset t) => Uri.EscapeDataString(t.ToString("O"));
        Assert.Equal(["Noé Bureau", "Élodie Aide"], (await SignInsAsync(boss, $"?from={Day(at)}")).Select(s => s.DisplayName));
        Assert.DoesNotContain(await SignInsAsync(boss, $"?to={Day(at)}"), s => s.DisplayName == "Élodie Aide");
        Assert.Contains(await SignInsAsync(boss, $"?from={Day(at)}&to={Day(at.AddSeconds(1))}"), s => s.DisplayName == "Élodie Aide");
        Assert.Empty(await SignInsAsync(boss, $"?from={Day(at.AddDays(1))}"));
    }

    [Fact]
    public async Task Le_journal_est_decoupe_par_mois_et_les_vieux_mois_s_effacent_seuls()
    {
        var (kind, retention, keep) = await cloud.QueryAsync(async db =>
        {
            var table = await db.Database.SqlQuery<string>($"""SELECT relkind::text AS "Value" FROM pg_class WHERE relname = 'SignIns'""").SingleAsync();
            var kept = await db.Database.SqlQuery<string>(
                $"""SELECT retention || '|' || retention_keep_table::text AS "Value" FROM partman.part_config WHERE parent_table = 'public.SignIns'""").SingleAsync();
            return (table, kept.Split('|')[0], kept.Split('|')[1]);
        });
        Assert.Equal("p", kind);   // « partitioned »
        Assert.Equal("12 months", retention);
        Assert.Equal("false", keep);   // les mois périmés sont supprimés, pas seulement détachés
    }
}
