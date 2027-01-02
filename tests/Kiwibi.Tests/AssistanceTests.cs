using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Support;
using Kiwibi.Application.Users;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class AssistanceTests(CloudFixture cloud)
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

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode,
            $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task Le_super_administrateur_ouvre_change_et_ferme_l_acces()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var boss = await cloud.NewUserAsync(email);
        await StatusAsync(HttpStatusCode.NoContent, boss.GetAsync("/api/me/assistance"));

        // Une durée non proposée, puis un mauvais mot de passe : rien n'est ouvert.
        await StatusAsync(HttpStatusCode.BadRequest, boss.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(5, null, false, false, CloudFixture.Password)));
        Assert.False((await boss.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(24, null, false, false, "Autre-mot-de-passe-9"))).IsSuccessStatusCode);
        await StatusAsync(HttpStatusCode.NoContent, boss.GetAsync("/api/me/assistance"));

        var open = await ReadAsync<AssistanceView>(boss.PostAsJsonAsync("/api/me/assistance",
            new OpenAssistanceRequest(24, "La sonde du garage", false, false, CloudFixture.Password)));
        Assert.Equal("La sonde du garage", open.Reason);
        Assert.InRange(open.EndsAt - open.OpenedAt, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24.1));
        Assert.Equal("Accès d'assistance ouvert sur Kiwibi", cloud.Mails.LastTo(email)?.Subject);
        // Un seul à la fois.
        await StatusAsync(HttpStatusCode.Conflict, boss.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(1, null, false, false, CloudFixture.Password)));

        // Donner les modifications demande le mot de passe ; les retirer, non.
        Assert.False((await boss.PutAsJsonAsync("/api/me/assistance", new ChangeAssistanceRequest(null, false, true, null))).IsSuccessStatusCode);
        var wider = await ReadAsync<AssistanceView>(boss.PutAsJsonAsync("/api/me/assistance", new ChangeAssistanceRequest(168, true, true, CloudFixture.Password)));
        Assert.True(wider is { Photos: true, Changes: true });
        var narrower = await ReadAsync<AssistanceView>(boss.PutAsJsonAsync("/api/me/assistance", new ChangeAssistanceRequest(null, false, false, null)));
        Assert.True(narrower is { Photos: false, Changes: false });
        // Rien de plus n'est donné : la fin ne bouge pas (la base garde les microsecondes, .NET les dixièmes).
        Assert.InRange((narrower.EndsAt - wider.EndsAt).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));

        await StatusAsync(HttpStatusCode.NoContent, boss.PostAsync("/api/me/assistance/close", null));
        await StatusAsync(HttpStatusCode.NoContent, boss.GetAsync("/api/me/assistance"));
        Assert.Equal("Accès d'assistance fermé", cloud.Mails.LastTo(email)?.Subject);

        var events = await ReadAsync<Page<AssistanceEventView>>(boss.GetAsync("/api/me/assistance/events"));
        // Prolongé et élargi dans la même demande : les deux traces ont la même heure, leur ordre entre elles importe peu.
        Assert.Equal(
            [SupportGrantEventKind.Closed, SupportGrantEventKind.Changed, SupportGrantEventKind.Changed, SupportGrantEventKind.Extended, SupportGrantEventKind.Opened],
            events.Items.Select(e => e.Kind).OrderByDescending(k => k == SupportGrantEventKind.Closed).ThenByDescending(k => k == SupportGrantEventKind.Changed)
                .ThenByDescending(k => k == SupportGrantEventKind.Extended));
        Assert.Equal(SupportGrantEventKind.Closed, events.Items[0].Kind);
        Assert.Equal(SupportGrantEventKind.Opened, events.Items[^1].Kind);
        Assert.Equal("lecture seule", events.Items[1].Subject);
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.Changed, Subject: "modifications, photos" });
    }

    [Fact]
    public async Task Seul_le_super_administrateur_y_touche()
    {
        var boss = await cloud.NewUserAsync();
        var place = await ReadAsync<Kiwibi.Application.Places.PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync("/api/users",
            new AddUserRequest("Membre", $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, [place.Id]), Json));
        var admin = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(admin, await admin.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));

        await StatusAsync(HttpStatusCode.NoContent, admin.GetAsync("/api/me/assistance"));
        await StatusAsync(HttpStatusCode.Forbidden, admin.GetAsync("/api/me/assistance/events"));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(1, null, false, false, CloudFixture.Password)));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PostAsync("/api/me/assistance/close", null));
    }

    [Fact]
    public async Task Un_acces_echu_est_note_et_annonce_une_fois()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var boss = await cloud.NewUserAsync(email);
        var open = await ReadAsync<AssistanceView>(boss.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(1, null, false, false, CloudFixture.Password)));
        await cloud.QueryAsync(db => db.SupportGrants.IgnoreQueryFilters().Where(g => g.Id == open.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.EndsAt, DateTimeOffset.UtcNow.AddSeconds(-1))));

        await StatusAsync(HttpStatusCode.NoContent, boss.GetAsync("/api/me/assistance"));
        var ender = cloud.Services.GetRequiredService<AssistanceEnder>();
        await ender.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        await ender.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal("Accès d'assistance fermé", cloud.Mails.LastTo(email)?.Subject);
        var events = await ReadAsync<Page<AssistanceEventView>>(boss.GetAsync("/api/me/assistance/events"));
        Assert.Equal(SupportGrantEventKind.Ended, events.Items[0].Kind);
        Assert.Single(events.Items, e => e.Kind == SupportGrantEventKind.Ended);
    }

    /// <summary>Ce que fait l'administration : un ticket pour cet accès, puis l'arrivée dans Kiwibi avec son code.</summary>
    private async Task<HttpClient> EnterAsync(Guid grant, string firstName = "Camille")
    {
        var code = Guid.NewGuid().ToString("N");
        await cloud.QueryAsync(async db =>
        {
            db.SupportTickets.Add(new SupportTicket
            {
                Hash = Kiwibi.Application.Infrastructure.Security.SessionService.Hash(code), GrantId = grant,
                OperatorId = Guid.NewGuid(), Operator = firstName, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2),
            });
            return await db.SaveChangesAsync();
        });
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync("/api/auth/assistance", new CodeRequest(code)));
        // Le même code ne sert qu'une fois.
        await StatusAsync(HttpStatusCode.Unauthorized, cloud.CreateClient().PostAsJsonAsync("/api/auth/assistance", new CodeRequest(code)));
        return client;
    }

    [Fact]
    public async Task La_session_d_assistance_ne_fait_que_ce_que_le_client_permet()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var boss = await cloud.NewUserAsync(email);
        var place = await ReadAsync<Kiwibi.Application.Places.PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Garage", null)));
        var device = await ReadAsync<Kiwibi.Application.Devices.DeviceKeyView>(boss.PostAsJsonAsync("/api/devices",
            new DeviceRequest("Porte", place.Id, null)));
        var grant = await ReadAsync<AssistanceView>(boss.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(24, null, false, false, CloudFixture.Password)));

        var helper = await EnterAsync(grant.Id);
        Assert.Equal("L'équipe Kiwibi consulte votre compte", cloud.Mails.LastTo(email)?.Subject);
        var me = await ReadAsync<Kiwibi.Application.Auth.ProfileView>(helper.GetAsync("/api/me"));
        Assert.Equal("Assistance Kiwibi · Camille", me.DisplayName);
        Assert.True(me.Assistance is { Operator: "Camille", Changes: false, Photos: false });
        Assert.Equal(MemberRole.User, me.Role);

        // Lecture : les appareils, oui ; les personnes, les connexions, le compte, non.
        await StatusAsync(HttpStatusCode.OK, helper.GetAsync("/api/devices"));
        await StatusAsync(HttpStatusCode.OK, helper.GetAsync($"/api/devices/{device.DeviceId}"));
        foreach (var refused in new[] { "/api/users", "/api/sign-ins", "/api/me/assistance", "/api/me/sessions", "/api/ai/keys", $"/api/devices/{device.DeviceId}/photos" })
            await StatusAsync(HttpStatusCode.Forbidden, helper.GetAsync(refused));
        // L'accueil que le client s'est composé est à lui : le collaborateur voit celui d'origine, et n'y touche pas.
        await StatusAsync(HttpStatusCode.NoContent, boss.PutAsJsonAsync("/api/me/home", new { widgets = new[] { new { kind = "today", size = 2 } } }));
        Assert.Contains("\"layout\":null", await helper.GetStringAsync("/api/dashboard"));
        await StatusAsync(HttpStatusCode.Forbidden, helper.DeleteAsync("/api/me/home"));
        // Sans les modifications, rien ne change.
        await StatusAsync(HttpStatusCode.Forbidden, helper.PutAsJsonAsync($"/api/places/{place.Id}", new PlaceRequest("Atelier", null)));

        // Avec : un lieu se modifie et c'est noté ; un appareil va à la corbeille et en revient, mais rien ne s'efface
        // pour de bon, rien ne se délie et rien ne s'éteint.
        await boss.PutAsJsonAsync("/api/me/assistance", new ChangeAssistanceRequest(null, false, true, CloudFixture.Password));
        await StatusAsync(HttpStatusCode.OK, helper.PutAsJsonAsync($"/api/places/{place.Id}", new PlaceRequest("Atelier", null)));
        Assert.Equal("L'équipe Kiwibi a modifié votre compte", cloud.Mails.LastTo(email)?.Subject);
        await StatusAsync(HttpStatusCode.NoContent, helper.DeleteAsync($"/api/devices/{device.DeviceId}"));
        await StatusAsync(HttpStatusCode.OK, helper.GetAsync("/api/trash"));
        await StatusAsync(HttpStatusCode.Forbidden, helper.PostAsJsonAsync($"/api/trash/device/{device.DeviceId}/erase", new ConfirmRequest(CloudFixture.Password)));
        await StatusAsync(HttpStatusCode.Forbidden, helper.PostAsJsonAsync("/api/trash/empty", new ConfirmRequest(CloudFixture.Password)));
        await StatusAsync(HttpStatusCode.Forbidden, helper.DeleteAsync($"/api/places/{place.Id}"));
        await StatusAsync(HttpStatusCode.NoContent, helper.PostAsync($"/api/trash/device/{device.DeviceId}/restore", null));
        await StatusAsync(HttpStatusCode.Forbidden, helper.PostAsJsonAsync($"/api/devices/{device.DeviceId}/unlink", new ConfirmRequest(CloudFixture.Password)));
        await StatusAsync(HttpStatusCode.Forbidden, helper.PostAsJsonAsync($"/api/devices/{device.DeviceId}/commands", new CommandRequest("shutdown", null)));

        var events = await ReadAsync<Page<AssistanceEventView>>(boss.GetAsync("/api/me/assistance/events"));
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.Modified, By: "Camille", Subject: "Lieu modifié" });
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.Modified, Subject: "Appareil mis à la corbeille · Porte" });
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.Modified, Subject: "Restauré depuis la corbeille · Porte" });
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.Viewed, Subject: "Porte" });
        Assert.Contains(events.Items, e => e is { Kind: SupportGrantEventKind.SessionOpened, By: "Camille" });
        // Le collaborateur n'est membre de rien : il n'apparaît pas parmi les utilisateurs.
        var users = await boss.GetStringAsync("/api/users");
        Assert.DoesNotContain("Assistance Kiwibi", users);

        // Fermé : la session s'arrête aussitôt, et le renouvellement aussi.
        await boss.PostAsync("/api/me/assistance/close", null);
        await StatusAsync(HttpStatusCode.Unauthorized, helper.GetAsync("/api/devices"));
    }
}
