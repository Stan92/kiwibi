using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les invitations de l'équipe Kiwibi à créer son propre compte : envoyées par Kiwibi, utilisées une fois.</summary>
[Collection(nameof(CloudCollection))]
public class SignUpInvitationTests(CloudFixture cloud)
{
    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    /// <summary>Comme le fait l'administration : enregistrer, puis prévenir. Kiwibi l'envoie sur ce seul signal.</summary>
    private async Task<SignUpInvitation> InviteAsync(string email, string language = "fr", string? account = null, string? message = null)
    {
        var invitation = new SignUpInvitation
        {
            At = DateTimeOffset.UtcNow, Email = email, Language = language, AccountName = account, Message = message,
            OperatorId = Guid.NewGuid(), Operator = "camille@example.com", OperatorName = "Camille",
        };
        var mails = cloud.Mails.AllTo(email).Count;
        await cloud.QueryAsync(async db =>
        {
            db.SignUpInvitations.Add(invitation);
            await db.SaveChangesAsync();
            return 0;
        });
        return await TriedAsync(invitation.Id, email, mails);
    }

    /// <summary>
    /// Signale l'invitation à Kiwibi, et attend qu'il ait fini : elle est enregistrée avant l'envoi, donc il faut un e-mail de
    /// plus que « mails », ou une erreur.
    /// </summary>
    private async Task<SignUpInvitation> TriedAsync(Guid id, string email, int mails, DateTimeOffset? after = null)
    {
        await cloud.QueryAsync(async db =>
        {
            await DatabaseSignals.SendAsync(db.Database, SignUpInvitationSignals.Asked, [id.ToString()], CancellationToken.None);
            return 0;
        });
        await CloudFixture.UntilAsync(async () =>
        {
            var sent = cloud.Mails.AllTo(email).Count > mails;
            return await cloud.QueryAsync(db => db.SignUpInvitations.AnyAsync(i =>
                i.Id == id && i.TriedAt != null && i.TriedAt > (after ?? DateTimeOffset.MinValue) && (sent || i.Error != null)));
        }, "l'invitation traitée");
        return await cloud.QueryAsync(db => db.SignUpInvitations.SingleAsync(i => i.Id == id));
    }

    private string LinkOf(string email) => cloud.Mails.LastTo(email)!.Content.Button!.Url.Split('#')[1];

    private async Task<HttpResponseMessage> RegisterAsync(HttpClient client, string token, string email = "autre@example.com") =>
        await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(
            "Lou Martin", "Famille Martin", email, CloudFixture.Password, await CloudFixture.FormAsync(client), Invitation: token));

    [Fact]
    public async Task L_invite_cree_son_compte_avec_le_lien_et_entre_aussitot()
    {
        var email = NewEmail();
        var invitation = await InviteAsync(email, "en", "Martin family", "See you soon!");
        Assert.Null(invitation.Error);
        Assert.NotNull(invitation.SentAt);
        Assert.Equal(invitation.SentAt!.Value + SignUpInvitation.Lifetime, invitation.ExpiresAt);

        // L'e-mail, dans la langue choisie, avec le mot du collaborateur.
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal(("en", "Your invitation to Kiwibi"), (mail.Language, mail.Subject));
        Assert.Contains("Camille, from the Kiwibi team, invites you to create your account.", mail.Content.Paragraphs);
        Assert.Contains("See you soon!", mail.Content.Paragraphs);
        Assert.StartsWith("https://kiwibi.example/register#", mail.Content.Button!.Url);
        var token = LinkOf(email);

        // La page lit l'invitation avant de montrer le formulaire.
        var client = cloud.CreateClient();
        var read = await client.PostAsJsonAsync("/api/auth/sign-up-invitation", new InvitationRequest(token));
        var view = (await read.Content.ReadFromJsonAsync<SignUpInvitationView>())!;
        Assert.Equal(new SignUpInvitationView(email, "Martin family", "en", false), view);

        // L'adresse donnée par le formulaire ne compte pas : celle de l'invitation, confirmée par le lien.
        var registered = await RegisterAsync(client, token);
        await CloudFixture.UseTokenAsync(client, registered);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        var user = await cloud.QueryAsync(db => db.Users.SingleAsync(u => u.Email == email));
        Assert.True(user.EmailConfirmed);
        Assert.Equal("en", user.Language);
        var membership = await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Include(m => m.Account).SingleAsync(m => m.UserId == user.Id));
        Assert.Equal((MemberRole.SuperAdministrator, "Famille Martin", Kiwibi.Core.Accounts.AccountKind.Customer),
            (membership.Role, membership.Account!.Name, membership.Account.Kind));
        Assert.False(await cloud.QueryAsync(db => db.Users.AnyAsync(u => u.Email == "autre@example.com")));
        var accepted = await cloud.QueryAsync(db => db.SignUpInvitations.SingleAsync(i => i.Id == invitation.Id));
        Assert.Equal(membership.AccountId, accepted.AccountId);
        Assert.NotNull(accepted.AcceptedAt);

        // Le lien a servi.
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(cloud.CreateClient(), token, NewEmail())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cloud.CreateClient().PostAsJsonAsync("/api/auth/sign-up-invitation", new InvitationRequest(token))).StatusCode);
    }

    [Fact]
    public async Task Un_renvoi_remplace_le_lien_et_une_annulation_le_rend_inutile()
    {
        var email = NewEmail();
        var invitation = await InviteAsync(email);
        var first = LinkOf(email);
        var mails = cloud.Mails.AllTo(email).Count;

        await cloud.QueryAsync(db => db.SignUpInvitations.Where(i => i.Id == invitation.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ResendAt, DateTimeOffset.UtcNow)));
        await TriedAsync(invitation.Id, email, mails, invitation.TriedAt);
        var second = LinkOf(email);
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(cloud.CreateClient(), first)).StatusCode);

        await cloud.QueryAsync(db => db.SignUpInvitations.Where(i => i.Id == invitation.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.CancelledAt, DateTimeOffset.UtcNow)));
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(cloud.CreateClient(), second)).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.Users.AnyAsync(u => u.Email == email)));
    }

    [Fact]
    public async Task Une_adresse_qui_a_deja_un_compte_n_en_recoit_pas_un_second()
    {
        // Déjà là au moment de l'envoi : rien ne part.
        var known = NewEmail();
        await cloud.NewUserAsync(known);
        var refused = await InviteAsync(known);
        Assert.Equal(("Cette adresse a déjà un compte Kiwibi.", (DateTimeOffset?)null), (refused.Error, refused.SentAt));
        Assert.DoesNotContain(cloud.Mails.AllTo(known), m => m.Subject == "Votre invitation à Kiwibi");

        // Inscrite entre l'envoi et le clic : la page propose de se connecter, et rien n'est créé.
        var email = NewEmail();
        await InviteAsync(email);
        var token = LinkOf(email);
        await cloud.NewUserAsync(email);
        var view = await (await cloud.CreateClient().PostAsJsonAsync("/api/auth/sign-up-invitation", new InvitationRequest(token)))
            .Content.ReadFromJsonAsync<SignUpInvitationView>();
        Assert.True(view!.Taken);
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(cloud.CreateClient(), token)).StatusCode);
        Assert.Equal(1, await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().CountAsync(m => m.User!.Email == email)));
    }
}
