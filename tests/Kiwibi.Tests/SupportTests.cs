using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Support;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les demandes de l'administration, exécutées par Kiwibi.</summary>
[Collection(nameof(CloudCollection))]
public class SupportTests(CloudFixture cloud)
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

    private Task<(Guid Account, Guid User)> OwnerAsync(string email) => cloud.QueryAsync(db => db.Memberships
        .Where(m => m.User!.Email == email).Select(m => new ValueTuple<Guid, Guid>(m.AccountId, m.UserId)).SingleAsync());

    /// <summary>Comme le fait l'administration : enregistrer, puis prévenir. Kiwibi l'exécute sur ce seul signal.</summary>
    private async Task<SupportRequest> AskAsync(Guid account, SupportKind kind, Guid? user = null, string? reason = null)
    {
        var request = new SupportRequest
        {
            At = DateTimeOffset.UtcNow, AccountId = account, UserId = user, Kind = kind, Reason = reason,
            OperatorId = Guid.NewGuid(), Operator = "support@example.com",
        };
        await cloud.QueryAsync(async db =>
        {
            db.SupportRequests.Add(request);
            await db.SaveChangesAsync();
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.SupportRequests, [request.Id.ToString()], CancellationToken.None);
            return 0;
        });
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.SupportRequests.AnyAsync(r => r.Id == request.Id && r.DoneAt != null)),
            "la demande exécutée");
        return await cloud.QueryAsync(db => db.SupportRequests.SingleAsync(r => r.Id == request.Id));
    }

    private async Task<DeviceKeyView> NewDeviceAsync(HttpClient user)
    {
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        return await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place.Id, null)));
    }

    [Fact]
    public async Task Un_compte_suspendu_perd_ses_acces_et_ses_cartes_puis_les_retrouve_sans_nouvelle_cle()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var access = await NewDeviceAsync(user);
        var (account, _) = await OwnerAsync(email);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json))!.Online, "la carte en ligne");

        var suspended = await AskAsync(account, SupportKind.Suspend, reason: "Impayé depuis trois mois");
        Assert.Equal((SupportOutcome.Done, (string?)null), (suspended.Outcome, suspended.Error));
        Assert.NotNull(suspended.DoneAt);
        // Coupée tout de suite, et refusée ensuite : sa clé n'a pourtant pas changé.
        await CloudFixture.UntilAsync(() => Task.FromResult(!device.IsConnected), "la coupure de la carte");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(access));
        Assert.False(await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId).Select(d => d.Online).SingleAsync()));
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/devices")).StatusCode);
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Votre compte Kiwibi est suspendu", mail.Subject);
        Assert.Contains("Impayé depuis trois mois", string.Join(" ", mail.Content.Paragraphs));
        // Déjà fait : refusé, sans rien changer.
        Assert.Equal(SupportOutcome.Refused, (await AskAsync(account, SupportKind.Suspend, reason: "Encore")).Outcome);

        Assert.Equal(SupportOutcome.Done, (await AskAsync(account, SupportKind.Resume)).Outcome);
        using var again = await cloud.RawAsync(access);
        Assert.True(again.IsConnected);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/devices")).StatusCode);
        Assert.Equal("Votre compte Kiwibi est rétabli", cloud.Mails.LastTo(email)!.Subject);
        Assert.Equal(SupportOutcome.Refused, (await AskAsync(account, SupportKind.Resume)).Outcome);
    }

    [Fact]
    public async Task La_double_authentification_d_un_client_est_desactivee_et_il_en_est_prevenu()
    {
        var email = NewEmail();
        await cloud.NewUserAsync(email);
        var (account, owner) = await OwnerAsync(email);
        await using (var scope = cloud.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            await users.SetTwoFactorEnabledAsync((await users.FindByIdAsync(owner.ToString()))!, true);
        }

        var done = await AskAsync(account, SupportKind.DisableTwoFactor, owner, "Téléphone perdu, appel du 22/12");
        Assert.Equal(SupportOutcome.Done, done.Outcome);
        Assert.False(await cloud.QueryAsync(db => db.Users.Where(u => u.Id == owner).Select(u => u.TwoFactorEnabled).SingleAsync()));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Double authentification désactivée", mail.Subject);
        Assert.Contains("Téléphone perdu", string.Join(" ", mail.Content.Paragraphs));

        Assert.Equal(SupportOutcome.Refused, (await AskAsync(account, SupportKind.DisableTwoFactor, owner, "Encore")).Outcome);
        // Une personne d'un autre compte n'est jamais touchée.
        var other = NewEmail();
        await cloud.NewUserAsync(other);
        var (_, stranger) = await OwnerAsync(other);
        var refused = await AskAsync(account, SupportKind.DisableTwoFactor, stranger, "Erreur");
        Assert.Equal((SupportOutcome.Refused, "Cette personne n'est plus dans ce compte."), (refused.Outcome, refused.Error));
    }

    [Fact]
    public async Task Une_invitation_ou_un_lien_de_mot_de_passe_part_par_e_mail()
    {
        var email = NewEmail();
        var boss = await cloud.NewUserAsync(email);
        var (account, owner) = await OwnerAsync(email);
        var place = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var guestEmail = NewEmail();
        var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync("/api/users",
            new AddUserRequest("Invité", guestEmail, MemberRole.User, [place.Id]), Json));
        var first = cloud.Mails.LastTo(guestEmail)!;

        Assert.Equal(SupportOutcome.Done, (await AskAsync(account, SupportKind.Invitation, invitation.UserId)).Outcome);
        var renewed = cloud.Mails.LastTo(guestEmail)!;
        Assert.NotSame(first, renewed);
        Assert.NotNull(renewed.Content.Button);
        // L'ancien lien ne marche plus.
        Assert.False((await cloud.CreateClient().PostAsJsonAsync("/api/auth/invitation/accept",
            new AcceptInvitationRequest(invitation.Token, CloudFixture.Password))).IsSuccessStatusCode);
        var refused = await AskAsync(account, SupportKind.PasswordLink, invitation.UserId);
        Assert.Equal(SupportOutcome.Refused, refused.Outcome);

        Assert.Equal(SupportOutcome.Done, (await AskAsync(account, SupportKind.PasswordLink, owner)).Outcome);
        Assert.Equal("Votre mot de passe Kiwibi", cloud.Mails.LastTo(email)!.Subject);
        Assert.Equal(SupportOutcome.Refused, (await AskAsync(account, SupportKind.Invitation, owner)).Outcome);
    }

    [Fact]
    public async Task Un_compte_supprime_part_avec_ses_cartes_et_son_proprietaire_est_prevenu()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var access = await NewDeviceAsync(user);
        var (account, _) = await OwnerAsync(email);

        Assert.Equal(SupportOutcome.Done, (await AskAsync(account, SupportKind.Delete)).Outcome);
        Assert.False(await cloud.QueryAsync(db => db.Accounts.AnyAsync(a => a.Id == account)));
        Assert.False(await cloud.QueryAsync(db => db.Users.AnyAsync(u => u.Email == email)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(access));
        Assert.Equal("Votre compte Kiwibi est supprimé", cloud.Mails.LastTo(email)!.Subject);
        // Rien à refaire ensuite.
        Assert.Equal(SupportOutcome.Refused, (await AskAsync(account, SupportKind.Delete)).Outcome);
    }

    [Fact]
    public async Task Le_catalogue_change_dans_kiwibi_sur_le_signal_de_l_administration()
    {
        var user = await cloud.NewUserAsync(NewEmail());
        var code = $"essai_{Guid.NewGuid():N}"[..30];
        async Task ChangeAsync(Func<Kiwibi.Application.Infrastructure.Persistence.KiwibiDbContext, Task> change) => await cloud.QueryAsync(async db =>
        {
            await change(db);
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Catalog, [code], CancellationToken.None);
            return 0;
        });
        async Task<bool> KnownAsync() => (await user.GetStringAsync("/api/catalog")).Contains(code);

        Assert.False(await KnownAsync());
        await ChangeAsync(async db =>
        {
            db.Signals.Add(new Kiwibi.Core.Catalog.Signal(code, Kiwibi.Core.Catalog.SignalKind.Measure, "Bruit", "dB", 0, null, null, false));
            await db.SaveChangesAsync();
        });
        await CloudFixture.UntilAsync(KnownAsync, "la mesure ajoutée");
        await ChangeAsync(db => db.Signals.Where(x => x.Code == code).ExecuteDeleteAsync());
        await CloudFixture.UntilAsync(async () => !await KnownAsync(), "la mesure retirée");
    }

    [Fact]
    public async Task Une_demande_d_acces_previent_le_client_avec_le_prenom_du_collaborateur()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var (account, _) = await OwnerAsync(email);
        var request = new SupportRequest
        {
            At = DateTimeOffset.UtcNow, AccountId = account, Kind = SupportKind.AskAssistance, Reason = "Votre caméra ne remonte plus",
            OperatorId = Guid.NewGuid(), Operator = "support@example.com", OperatorName = "Camille",
        };
        await cloud.QueryAsync(async db =>
        {
            db.SupportRequests.Add(request);
            await db.SaveChangesAsync();
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.SupportRequests, [request.Id.ToString()], CancellationToken.None);
            return 0;
        });
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.SupportRequests.AnyAsync(r => r.Id == request.Id && r.DoneAt != null)), "la demande exécutée");

        Assert.Equal(SupportOutcome.Done, (await cloud.QueryAsync(db => db.SupportRequests.SingleAsync(r => r.Id == request.Id))).Outcome);
        var mail = cloud.Mails.LastTo(email);
        Assert.Equal("L'équipe Kiwibi demande un accès à votre compte", mail?.Subject);
        Assert.DoesNotContain("support@example.com", mail!.Content.ToString());
        var events = await ReadAsync<Kiwibi.Application.Page<AssistanceEventView>>(user.GetAsync("/api/me/assistance/events"));
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.Asked, By: "Camille", Subject: "Votre caméra ne remonte plus" });
    }
}
