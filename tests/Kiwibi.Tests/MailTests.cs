using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Mailing;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Kiwibi.Tests;

/// <summary>Les liens envoyés par e-mail : ce qu'ils permettent, et une seule fois.</summary>
[Collection(nameof(CloudCollection))]
public class MailTests(CloudFixture cloud)
{
    private const string NewPassword = "Un-autre-mot-2-passe";

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private string TokenTo(string address, string page)
    {
        var url = cloud.Mails.LastTo(address)!.Content.Button!.Url;
        Assert.StartsWith($"https://kiwibi.example/{page}#", url);
        return url[(url.IndexOf('#') + 1)..];
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string url, object body) =>
        (await client.PostAsJsonAsync(url, body)).StatusCode;

    [Fact]
    public async Task Un_mot_de_passe_oublie_se_remplace_une_seule_fois()
    {
        var email = NewEmail();
        var signedIn = await cloud.NewUserAsync(email);
        var visitor = cloud.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(visitor, "/api/auth/password/forgotten", new ForgottenRequest(email)));
        var token = TokenTo(email, "reset-password");

        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(visitor, "/api/auth/password/reset", new ResetRequest(token, "court")));
        // Refusé : l'ancien mot de passe et la session valent toujours.
        Assert.Equal(HttpStatusCode.OK, await PostAsync(visitor, "/api/auth/login", new LogInRequest(email, CloudFixture.Password)));
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(visitor, "/api/auth/password/reset", new ResetRequest(token, NewPassword)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(visitor, "/api/auth/login", new LogInRequest(email, CloudFixture.Password)));
        Assert.Equal(HttpStatusCode.OK, await PostAsync(visitor, "/api/auth/login", new LogInRequest(email, NewPassword)));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(visitor, "/api/auth/password/reset", new ResetRequest(token, "encore-un-autre-essai")));
    }

    [Fact]
    public async Task La_reponse_ne_dit_pas_si_l_adresse_est_connue()
    {
        var unknown = NewEmail();
        Assert.Equal(HttpStatusCode.NoContent,
            await PostAsync(cloud.CreateClient(), "/api/auth/password/forgotten", new ForgottenRequest(unknown)));
        Assert.Null(cloud.Mails.LastTo(unknown));
    }

    [Fact]
    public async Task L_adresse_ne_change_qu_une_fois_confirmee()
    {
        var (old, fresh) = (NewEmail(), NewEmail());
        var user = await cloud.NewUserAsync(old);
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(user, "/api/me/email", new AddressRequest(fresh, "faux-mot-de-passe")));
        Assert.Null(cloud.Mails.LastTo(fresh));
        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(user, "/api/me/email", new AddressRequest(fresh, CloudFixture.Password)));
        var token = TokenTo(fresh, "confirm-email");

        var visitor = cloud.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await PostAsync(visitor, "/api/auth/login", new LogInRequest(old, CloudFixture.Password)));
        // Le lien d'un usage ne vaut rien pour un autre.
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(visitor, "/api/auth/password/reset", new ResetRequest(token, NewPassword)));

        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(visitor, "/api/auth/email/confirm", new ConfirmAddressRequest(token)));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(visitor, "/api/auth/login", new LogInRequest(old, CloudFixture.Password)));
        Assert.Equal(HttpStatusCode.OK, await PostAsync(visitor, "/api/auth/login", new LogInRequest(fresh, CloudFixture.Password)));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(visitor, "/api/auth/email/confirm", new ConfirmAddressRequest(token)));

        // L'ancienne adresse est prévenue, sans lien ni nouvelle adresse.
        var warning = cloud.Mails.LastTo(old)!;
        Assert.False(warning.Limited);
        Assert.Null(warning.Content.Button);
        Assert.DoesNotContain(fresh, string.Join(" ", warning.Content.Paragraphs));
    }

    [Fact]
    public async Task L_adresse_d_un_autre_est_refusee()
    {
        var taken = NewEmail();
        await cloud.NewUserAsync(taken);
        var user = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.Conflict, await PostAsync(user, "/api/me/email", new AddressRequest(taken, CloudFixture.Password)));
    }

    [Fact]
    public async Task Une_invitation_part_par_e_mail()
    {
        var boss = await cloud.NewUserAsync();
        var place = await (await boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<PlaceView>();
        var email = NewEmail();
        var answer = await boss.PostAsJsonAsync("/api/users", new { displayName = "Invité", email, role = "user", places = new[] { place!.Id } });
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("sent").GetBoolean());
        Assert.Equal(json.RootElement.GetProperty("token").GetString(), TokenTo(email, "invitation"));
        Assert.Equal(HttpStatusCode.OK, await PostAsync(cloud.CreateClient(), "/api/auth/invitation", new InvitationRequest(TokenTo(email, "invitation"))));
    }
}

/// <summary>La mise en forme et l'envoi par SMTP, sans réseau.</summary>
public class SmtpTests
{
    private static readonly Uri Site = new("https://kiwibi.example/");
    private static readonly SmtpSettings Settings = new()
    {
        Serveur = "smtp.example", Utilisateur = "a", MotDePasse = "b", ExpediteurEmail = "kiwibi@example.com", ExpediteurNom = "Kiwibi",
    };

    /// <summary>Un faux serveur d'envoi : il garde les messages, ou répond par les erreurs données, dans l'ordre.</summary>
    private sealed class Server(params Exception?[] answers) : IMailTransport
    {
        public List<MimeKit.MimeMessage> Messages { get; } = [];

        public Task SendAsync(MimeKit.MimeMessage message, CancellationToken stop)
        {
            Messages.Add(message);
            return answers.Length > 0 && answers[Math.Min(Messages.Count, answers.Length) - 1] is { } error
                ? Task.FromException(error) : Task.CompletedTask;
        }

        public Task<bool> AnswersAsync(CancellationToken stop) => Task.FromResult(true);
    }

    private static SmtpMailer Mailer(Server server, SmtpSettings? settings = null) =>
        new(settings ?? Settings, Site, null, server, NullLogger<SmtpMailer>.Instance);

    private static Mail To(string address, bool limited = true) =>
        new(address, "Camille", Ready("Sujet"), new MailContent(Ready("Titre"), [Ready("Texte")], Ready("Note")), limited);

    [Fact]
    public async Task Un_e_mail_facultatif_porte_le_lien_et_le_desabonnement_en_un_clic()
    {
        var server = new Server();
        var optional = To("camille@example.com") with { Content = new MailContent(Ready("Titre"), [Ready("Texte")], Ready("Note"), Unsubscribe: "jeton-1") };
        Assert.True(await Mailer(server).SendAsync(optional, default));
        Assert.True(await Mailer(server).SendAsync(To("camille@example.com"), default));

        var (sent, plain) = (server.Messages[0], server.Messages[1]);
        Assert.Equal("<https://kiwibi.example/api/unsubscribe?token=jeton-1>", sent.Headers["List-Unsubscribe"]);
        Assert.Equal("List-Unsubscribe=One-Click", sent.Headers["List-Unsubscribe-Post"]);
        Assert.Contains("https://kiwibi.example/unsubscribe#jeton-1", sent.HtmlBody);
        Assert.Null(plain.Headers["List-Unsubscribe"]);
        Assert.DoesNotContain("unsubscribe", plain.HtmlBody);
    }

    [Fact]
    public async Task Repondre_ecrit_a_la_personne_si_l_e_mail_vient_d_elle()
    {
        var server = new Server();
        Assert.True(await Mailer(server).SendAsync(To("createur@example.com") with { ReplyTo = new MailPerson("camille@example.com", "Camille") }, default));
        Assert.True(await Mailer(server).SendAsync(To("camille@example.com"), default));
        Assert.Equal("camille@example.com", Assert.Single(server.Messages[0].ReplyTo.Mailboxes).Address);
        Assert.Equal("kiwibi@example.com", Assert.Single(server.Messages[0].From.Mailboxes).Address);
        Assert.Empty(server.Messages[1].ReplyTo);
    }

    [Fact]
    public void Un_nom_ne_peut_ajouter_ni_balise_ni_repere()
    {
        var html = MailDesign.Render(new MailContent(Ready("<b>Nom</b>"), [Ready("[[note]]")], Ready("Note")), Site, new Uri(Site, "mail-brand.png"), null);
        Assert.Contains("&lt;b&gt;Nom&lt;/b&gt;", html);
        Assert.Contains("&#91;&#91;note&#93;&#93;", html);
        Assert.DoesNotContain("[[", html);
    }

    [Fact]
    public async Task Le_message_part_en_html_sans_suivi_des_liens()
    {
        var server = new Server();
        Assert.True(await Mailer(server).SendAsync(To("camille@example.com"), default));
        var message = Assert.Single(server.Messages);
        Assert.Equal("camille@example.com", Assert.Single(message.To.Mailboxes).Address);
        Assert.Equal(("Kiwibi", "kiwibi@example.com"), (Assert.Single(message.From.Mailboxes).Name, message.From.Mailboxes.Single().Address));
        Assert.Equal("Sujet", message.Subject);
        Assert.Contains("Titre", message.HtmlBody);
        Assert.Equal("0", message.Headers["X-Mailjet-TrackClick"]);
        Assert.Equal("0", message.Headers["X-Mailjet-TrackOpen"]);
    }

    [Theory]
    [InlineData("", "https://kiwibi.example/mail-brand.png")]
    [InlineData("https://images.example/logo.png", "https://images.example/logo.png")]
    public async Task Le_logo_vient_du_site_ou_de_l_adresse_reglee(string setting, string expected)
    {
        var server = new Server();
        await Mailer(server, Settings with { LogoUrl = setting }).SendAsync(To("camille@example.com"), default);
        Assert.Contains($"<img src=\"{expected}\"", Assert.Single(server.Messages).HtmlBody);
    }

    [Fact]
    public async Task En_developpement_tout_part_a_la_meme_adresse()
    {
        var server = new Server();
        await Mailer(server, Settings with { MailDebug = "dev@example.com" }).SendAsync(To("camille@example.com"), default);
        var message = Assert.Single(server.Messages);
        Assert.Equal("dev@example.com", Assert.Single(message.To.Mailboxes).Address);
        Assert.Contains("camille@example.com", message.Subject);
    }

    [Fact]
    public async Task Une_adresse_ne_peut_pas_etre_inondee_mais_est_toujours_avertie()
    {
        var server = new Server();
        var mailer = Mailer(server);
        for (var i = 0; i < 3; i++) Assert.True(await mailer.SendAsync(To("camille@example.com"), default));
        Assert.False(await mailer.SendAsync(To("CAMILLE@example.com"), default));
        Assert.True(await mailer.SendAsync(To("camille@example.com", limited: false), default));
        Assert.True(await mailer.SendAsync(To("autre@example.com"), default));
    }

    [Fact]
    public async Task Des_adresses_refusees_ne_bloquent_pas_les_autres()
    {
        var server = new Server([.. Enumerable.Repeat<Exception?>(new MailRefusedException("refusé"), 6), null]);
        var mailer = Mailer(server);
        for (var i = 0; i < 6; i++) Assert.False(await mailer.SendAsync(To($"faux{i}@example.com"), default));
        Assert.True(await mailer.SendAsync(To("camille@example.com"), default));
    }

    [Fact]
    public async Task Un_serveur_en_panne_n_est_plus_sollicite_un_moment()
    {
        var server = new Server(new ServiceUnavailableException(Ready("injoignable")));
        var mailer = Mailer(server);
        for (var i = 0; i < 5; i++) Assert.False(await mailer.SendAsync(To($"x{i}@example.com"), default));
        // Le disjoncteur s'ouvre après trois échecs : les suivants ne vont pas jusqu'au serveur.
        Assert.Equal(3, server.Messages.Count);
    }

    [Fact]
    public async Task Le_transport_refuse_un_serveur_injoignable_sans_planter()
    {
        var transport = new SmtpTransport(Settings with { Serveur = "127.0.0.1", Port = 9 });
        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            transport.SendAsync(new MimeKit.MimeMessage(), CancellationToken.None));
    }
}
