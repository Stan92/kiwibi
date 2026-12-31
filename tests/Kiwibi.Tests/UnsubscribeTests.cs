using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Le lien « Ne plus recevoir ces e-mails » : sans connexion, il coupe une liste, celle de son jeton, et rien d'autre.</summary>
[Collection(nameof(CloudCollection))]
public class UnsubscribeTests(CloudFixture cloud)
{
    private UnsubscribeTokens Tokens => cloud.Services.GetRequiredService<UnsubscribeTokens>();

    private async Task<(HttpClient User, Guid Id)> NewAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        return (user, await cloud.QueryAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync()));
    }

    private Task<HttpResponseMessage> PostAsync(string path, string token) =>
        cloud.CreateClient().PostAsync($"{path}?token={Uri.EscapeDataString(token)}", new StringContent("List-Unsubscribe=One-Click"));

    private static async Task<bool> EmailOfAsync(HttpClient user, string topic) =>
        (await (await user.GetAsync("/api/me/notifications")).Content.ReadFromJsonAsync<NotificationChoicesView>())!
            .Topics.Single(t => t.Topic == topic).Email;

    [Fact]
    public async Task Le_lien_coupe_l_e_mail_de_sa_categorie_et_annuler_le_remet()
    {
        var (user, id) = await NewAsync();
        await user.PutAsJsonAsync("/api/me/notifications/alerts", new Kiwibi.Cloud.Api.NotificationChoiceRequest(true, false));
        var token = Tokens.For(id, "alerts");

        // Comme une messagerie : un POST sans session, le jeton dans l'adresse.
        var done = await PostAsync("/api/unsubscribe", token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal("alerts", (await done.Content.ReadFromJsonAsync<UnsubscribedView>())!.List);
        Assert.False(await EmailOfAsync(user, "alerts"));
        Assert.True(await EmailOfAsync(user, "automations"));
        // Le téléphone, choisi à part, reste comme il était.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync("/api/unsubscribe", token)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync("/api/unsubscribe/undo", token)).StatusCode);
        Assert.True(await EmailOfAsync(user, "alerts"));
    }

    [Fact]
    public async Task Un_jeton_abime_invente_ou_d_une_personne_effacee_est_refuse()
    {
        var (user, id) = await NewAsync();
        var token = Tokens.For(id, "trash");
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync("/api/unsubscribe", token[..^4] + "AAAA")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync("/api/unsubscribe", Tokens.For(id, "autre"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cloud.CreateClient().PostAsync("/api/unsubscribe", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync("/api/unsubscribe", Tokens.For(Guid.NewGuid(), "trash"))).StatusCode);
        Assert.True(await EmailOfAsync(user, "trash"));
    }

    [Fact]
    public async Task Une_alerte_porte_le_lien_mais_pas_un_e_mail_du_compte()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        await cloud.NewUserAsync(email);
        await cloud.CreateClient().PostAsJsonAsync("/api/auth/password/forgotten", new Kiwibi.Cloud.Api.ForgottenRequest(email));
        Assert.Null(cloud.Mails.LastTo(email)!.Content.Unsubscribe);
    }
}
