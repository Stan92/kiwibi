using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Bulletins;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Mailing;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Bulletins;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class BulletinFactsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
    private static DeviceFacts Device(string name, bool online = true, DateTimeOffset? seen = null, params MeasureFacts[] measures) =>
        new(name, "Serre", true, online, seen ?? Now, 0, [], 0, 0, measures);

    [Theory]
    [InlineData(20.04, 18.5, "1,5\u00a0°C de plus")]
    [InlineData(18.5, 20.04, "1,5\u00a0°C de moins")]
    [InlineData(20.01, 20.04, null)]
    [InlineData(20.0, null, null)]
    public void L_ecart_est_celui_des_valeurs_ecrites(double average, double? before, string? expected) =>
        Assert.Equal(expected, new MeasureFacts("Température", "°C", 1, 10, 30, average, before).Change?.ToString());

    [Fact]
    public void Une_valeur_qui_n_a_pas_bouge_ne_s_ecrit_pas_deux_fois() =>
        Assert.Equal("5\u00a0%", new MeasureFacts("Batterie", "%", 0, 5.1, 4.9, 5, null).Range.ToString());

    [Fact]
    public void Sans_nouvelles_le_texte_le_dit_et_un_appareil_jamais_installe_n_est_pas_un_probleme()
    {
        var quiet = new Bulletin(false, Now, [Device("Sonde"), Device("Neuf", false) with { SeenAt = null }]);
        Assert.False(quiet.HasNews);
        Assert.Equal(["Rien à signaler ces dernières 24 heures. 2 appareils, dont 1 en ligne."], quiet.Paragraphs().Select(p => p.ToString()));
    }

    [Fact]
    public void Le_plus_presse_vient_d_abord()
    {
        var text = new Bulletin(true, Now,
        [
            Device("Cave", false, Now.AddHours(-30)),
            Device("Sonde") with { OpenAlerts = ["Trop chaud"], Outages = 2 },
        ]).Paragraphs().Select(p => p.ToString()).ToArray();
        Assert.Equal(
        [
            "2 appareils, dont 1 en ligne.", "Alertes en cours : Sonde (Serre) : « Trop chaud ».",
            "Hors ligne : Cave (Serre) depuis 30 h.", "Coupures : Sonde (Serre) : 2.",
        ], text);
    }

    [Theory]
    [InlineData("La serre est montée à 30,5 °C.", true)]
    [InlineData("La serre est montée à 30.5 °C.", true)]
    [InlineData("Il a gelé : -2 °C.", true)]
    [InlineData("Il a gelé : −2 °C.", true)]
    [InlineData("Il a fait 2 °C.", false)]
    [InlineData("La serre est montée à 31 °C.", false)]
    [InlineData("Pression de 1\u00a0013 hPa.", true)]
    [InlineData("Pression de 1 013 hPa.", true)]
    [InlineData("Tout va bien.", true)]
    public void Un_nombre_absent_des_faits_est_repere(string text, bool expected) =>
        Assert.Equal(expected, Claims.AreFrom("Température : de -2 à 30,5 °C. Pression : 1013 hPa.", text));

    [Fact]
    public void Le_tableau_d_un_e_mail_n_accepte_pas_de_balise()
    {
        var html = MailDesign.Render(new MailContent(Ready("T"), [Ready("P")], Ready("N"), Table: new MailTable([Ready("Appareil")], [["<b>[[x]]</b>"]])),
            new Uri("https://kiwibi.example/"), new Uri("https://kiwibi.example/logo.png"), null);
        Assert.Contains("&lt;b&gt;&#91;&#91;x", html);
        Assert.DoesNotContain("[[", html);
        Assert.DoesNotContain("<table width", MailDesign.Render(new MailContent(Ready("T"), [Ready("P")], Ready("N")), new Uri("https://kiwibi.example/"), new Uri("https://kiwibi.example/logo.png"), null));
    }
}

/// <summary>Le bulletin, de son réglage à l'e-mail reçu.</summary>
[Collection(nameof(CloudCollection))]
public class BulletinTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private async Task<(HttpClient User, string Email, string Key)> OpenAsync(bool ai = false)
    {
        var (email, key) = ($"{Guid.NewGuid():N}@example.com", $"sk-claude-{Guid.NewGuid():N}");
        var user = await cloud.NewUserAsync(email);
        if (ai) Assert.Equal(HttpStatusCode.NoContent, (await user.PutAsJsonAsync("/api/ai/keys/anthropic", new AiKeyRequest(key, CloudFixture.Password))).StatusCode);
        return (user, email, key);
    }

    private static async Task<(Guid Place, string Device)> DeviceAsync(HttpClient user, string place, string name, bool forAssistant = true)
    {
        var id = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(place, null)))).Id;
        return (id, (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, id, null, null, forAssistant)))).DeviceId);
    }

    private Task MeasureAsync(string device, DateTimeOffset at, double value) => cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "Measurements" ("AccountId", "DeviceId", "Metric", "At", "Value", "MessageId", "ReceivedAt")
        SELECT "AccountId", "Id", 'temperature', {at}, {value}, gen_random_uuid()::text, {at} FROM "Devices" WHERE "Id" = {device}
        """));

    private Task FailAsync(string device, DateTimeOffset at) => cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "At", "Type", "Data")
        SELECT {Guid.CreateVersion7()}, "AccountId", "Id", {at}, 'CommandFailed', {"{}"}::jsonb FROM "Devices" WHERE "Id" = {device}
        """));

    private static Task<HttpResponseMessage> SetAsync(HttpClient user, BulletinRhythm rhythm, int day = 1, string? time = "08:00", string? zone = "Europe/Paris") =>
        user.PutAsJsonAsync("/api/me/bulletin", new SetBulletin(rhythm, day, time, zone), Json);

    private static Task<BulletinView> GetAsync(HttpClient user) => ReadAsync<BulletinView>(user.GetAsync("/api/me/bulletin"));

    [Fact]
    public async Task Le_lien_du_bulletin_l_eteint_sans_connexion_et_ne_se_rallume_pas_par_annuler()
    {
        var (user, email, _) = await OpenAsync();
        Assert.True((await SetAsync(user, BulletinRhythm.Weekly, 3)).IsSuccessStatusCode);
        await SampleAsync(user);
        var token = cloud.Mails.LastTo(email)!.Content.Unsubscribe;
        Assert.NotNull(token);

        var visitor = cloud.CreateClient();
        var done = await visitor.PostAsync($"/api/unsubscribe?token={Uri.EscapeDataString(token)}", null);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Contains("\"bulletin\"", await done.Content.ReadAsStringAsync());
        Assert.Equal(BulletinRhythm.Never, (await GetAsync(user)).Rhythm);
        // Le rythme et le jour choisis ne sont pas gardés : « Annuler » ne saurait pas les remettre.
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync($"/api/unsubscribe/undo?token={Uri.EscapeDataString(token)}", null)).StatusCode);
    }

    private static async Task SampleAsync(HttpClient user, BulletinRhythm rhythm = BulletinRhythm.Daily)
    {
        var response = await user.PostAsJsonAsync("/api/me/bulletin/sample", new SendBulletinSample(rhythm), Json);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Rend son bulletin dû à cet instant, sans toucher à ceux des autres essais, puis fait passer l'envoi.</summary>
    private async Task RunAsync(string email, DateTimeOffset due, DateTimeOffset now)
    {
        await cloud.QueryAsync(db => db.BulletinPreferences.Where(p => p.User!.Email == email).ExecuteUpdateAsync(s => s.SetProperty(p => p.NextAt, due)));
        await cloud.Services.GetRequiredService<BulletinSender>().RunAsync(now, CancellationToken.None);
    }

    [Fact]
    public async Task Eteint_au_depart_chacun_regle_le_sien()
    {
        var (user, _, _) = await OpenAsync();
        Assert.Equal((BulletinRhythm.Never, null), ((await GetAsync(user)).Rhythm, (await GetAsync(user)).NextAt));
        foreach (var bad in new[] { SetAsync(user, BulletinRhythm.Weekly, 8), SetAsync(user, BulletinRhythm.Daily, 1, "25:00"), SetAsync(user, BulletinRhythm.Daily, 1, null), SetAsync(user, BulletinRhythm.Daily, zone: "Mars/Base") })
            Assert.Equal(HttpStatusCode.BadRequest, (await bad).StatusCode);

        Assert.True((await SetAsync(user, BulletinRhythm.Weekly, 7, "18:30")).IsSuccessStatusCode);
        var mine = await GetAsync(user);
        Assert.Equal((BulletinRhythm.Weekly, 7, "18:30"), (mine.Rhythm, mine.Day, mine.Time));
        var local = TimeZoneInfo.ConvertTime(mine.NextAt!.Value, TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));
        Assert.Equal((DayOfWeek.Sunday, new TimeSpan(18, 30, 0)), (local.DayOfWeek, local.TimeOfDay));

        Assert.True((await SetAsync(user, BulletinRhythm.Never, 0, null, null)).IsSuccessStatusCode);
        Assert.Null((await GetAsync(user)).NextAt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/me/bulletin")).StatusCode);
    }

    [Fact]
    public async Task Sans_cle_l_exemple_compare_les_deux_periodes_dans_un_tableau()
    {
        var (user, email, _) = await OpenAsync();
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde");
        var now = DateTimeOffset.UtcNow;
        foreach (var (hours, value) in new[] { (30, 10.0), (29, 10), (3, 18), (2, 22) }) await MeasureAsync(device, now.AddHours(-hours), value);
        await SampleAsync(user);
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Votre journée dans Kiwibi", mail.Subject);
        Assert.StartsWith("Rien à signaler", mail.Content.Paragraphs[0]);
        Assert.Equal("https://kiwibi.example/dashboard", mail.Content.Button!.Url);
        // 18 pendant une heure, 22 pendant deux : 20,7, et non 20.
        Assert.Equal(["Sonde (Serre)", "Température", "de 18 à 22\u00a0°C", "20,7\u00a0°C, 10,7\u00a0°C de plus"], Assert.Single(mail.Content.Table!.Rows));
    }

    [Fact]
    public async Task L_ia_raconte_sans_rien_savoir_des_appareils_qui_lui_sont_fermes()
    {
        var (user, email, key) = await OpenAsync(ai: true);
        var (_, open) = await DeviceAsync(user, "Serre", "Sonde");
        var (_, hidden) = await DeviceAsync(user, "Chambre", "Secret", forAssistant: false);
        var now = DateTimeOffset.UtcNow;
        foreach (var device in new[] { open, hidden }) { await MeasureAsync(device, now.AddHours(-26), 18); await MeasureAsync(device, now.AddHours(-1), 21); await FailAsync(device, now.AddHours(-1)); }
        cloud.Brain.Says(key, "Une commande a échoué à la serre.\n", "Il y a fait 21 °C.");
        await SampleAsync(user);

        var asked = Assert.Single(cloud.Brain.AskedWith(key));
        Assert.Contains("« Sonde »", asked.Text);
        Assert.DoesNotContain("Secret", asked.Text);
        Assert.DoesNotContain("Chambre", asked.Text);
        Assert.Contains("en vouvoyant", asked.Options.Instructions);
        var content = cloud.Mails.LastTo(email)!.Content;
        Assert.Equal(["Une commande a échoué à la serre.", "Il y a fait 21 °C.", "Commandes sans succès : Secret (Chambre) : 1."], content.Paragraphs);
        Assert.Equal(2, content.Table!.Rows.Length);
        Assert.Equal(1, await cloud.QueryAsync(db => db.AiCalls.IgnoreQueryFilters().CountAsync(c => c.Need == AiNeed.Bulletin
            && db.Users.Any(u => u.Id == c.UserId && u.Email == email))));
    }

    [Theory]
    [InlineData("Il a fait 35 °C dans la serre.")]
    [InlineData("Tout est sur https://exemple.test.")]
    [InlineData("")]
    public async Task Un_texte_qui_ne_se_verifie_pas_est_remplace(string told)
    {
        var (user, email, key) = await OpenAsync(ai: true);
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde");
        await FailAsync(device, DateTimeOffset.UtcNow.AddHours(-1));
        cloud.Brain.Says(key, told);
        await SampleAsync(user);
        Assert.Single(cloud.Brain.AskedWith(key));
        Assert.Equal(["1 appareil, hors ligne.", "Commandes sans succès : Sonde (Serre) : 1."], cloud.Mails.LastTo(email)!.Content.Paragraphs);
    }

    [Fact]
    public async Task Sans_rien_a_raconter_l_ia_n_est_pas_appelee()
    {
        var (user, email, key) = await OpenAsync(ai: true);
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde");
        await MeasureAsync(device, DateTimeOffset.UtcNow.AddHours(-1), 21);
        await SampleAsync(user);
        Assert.Empty(cloud.Brain.AskedWith(key));
        Assert.StartsWith("Rien à signaler", Assert.Single(cloud.Mails.LastTo(email)!.Content.Paragraphs));
    }

    [Fact]
    public async Task Une_panne_du_service_d_ia_n_empeche_pas_l_envoi()
    {
        var (user, email, key) = await OpenAsync(ai: true);
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde");
        await FailAsync(device, DateTimeOffset.UtcNow.AddHours(-1));
        cloud.Brain.Fails(key, new HttpRequestException("panne"));
        await SampleAsync(user);
        Assert.Single(cloud.Brain.AskedWith(key));
        Assert.Contains("Commandes sans succès : Sonde (Serre) : 1.", cloud.Mails.LastTo(email)!.Content.Paragraphs);
    }

    [Fact]
    public async Task Celui_du_jour_se_tait_sans_nouvelles_et_ne_part_qu_une_fois()
    {
        var (user, email, _) = await OpenAsync();
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde");
        await SetAsync(user, BulletinRhythm.Daily);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(email, now.AddMinutes(-1), now);
        Assert.Null(cloud.Mails.LastTo(email));
        Assert.True((await GetAsync(user)).NextAt > now);

        await FailAsync(device, now.AddHours(-1));
        await RunAsync(email, now.AddMinutes(-1), now);
        var first = cloud.Mails.LastTo(email);
        Assert.Contains("Commandes sans succès : Sonde (Serre) : 1.", first!.Content.Paragraphs);
        await cloud.Services.GetRequiredService<BulletinSender>().RunAsync(now, CancellationToken.None);
        Assert.Same(first, cloud.Mails.LastTo(email));
    }

    [Fact]
    public async Task Celui_de_la_semaine_part_toujours_sauf_avec_trop_de_retard()
    {
        var (user, email, _) = await OpenAsync();
        await DeviceAsync(user, "Serre", "Sonde");
        await SetAsync(user, BulletinRhythm.Weekly);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(email, now.AddHours(-13), now);
        Assert.Null(cloud.Mails.LastTo(email));
        Assert.True((await GetAsync(user)).NextAt > now);
        await RunAsync(email, now.AddHours(-1), now);
        Assert.Equal("Votre semaine dans Kiwibi", cloud.Mails.LastTo(email)!.Subject);
    }

    [Fact]
    public async Task Un_membre_ne_recoit_que_ses_lieux()
    {
        var (boss, _, _) = await OpenAsync();
        var (place, mine) = await DeviceAsync(boss, "Serre", "Sonde");
        var (_, other) = await DeviceAsync(boss, "Bureau", "Coffre");
        var now = DateTimeOffset.UtcNow;
        foreach (var device in new[] { mine, other }) { await MeasureAsync(device, now.AddHours(-1), 21); await FailAsync(device, now.AddHours(-1)); }
        var email = $"{Guid.NewGuid():N}@example.com";
        var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", email, MemberRole.User, [place]), Json));
        var member = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(member, await member.PostAsJsonAsync("/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));

        await SetAsync(member, BulletinRhythm.Weekly);
        await RunAsync(email, now.AddMinutes(-1), now);
        var content = cloud.Mails.LastTo(email)!.Content;
        Assert.Equal("Votre semaine", content.Title);
        Assert.DoesNotContain("Coffre", string.Concat(content.Paragraphs));
        Assert.Equal("Sonde (Serre)", Assert.Single(content.Table!.Rows)[0]);
    }
}
