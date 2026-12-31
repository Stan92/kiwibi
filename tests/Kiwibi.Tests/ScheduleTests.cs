using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Schedules;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Notifications;
using Kiwibi.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class TimetableTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static DateTimeOffset At(string instant) => DateTimeOffset.Parse(instant);
    private static Timetable Read(string? date, string? days, string time)
    {
        var (value, error) = Timetable.Read(date, days, time);
        Assert.Null(error);
        return value!;
    }

    [Theory]
    [InlineData("1234567", "22:00", "2026-12-17T21:59+01:00", "2026-12-17T22:00+01:00")]   // ce soir
    [InlineData("1234567", "22:00", "2026-12-17T22:00+01:00", "2026-12-18T22:00+01:00")]   // l'heure même est déjà passée
    [InlineData("12345", "07:30", "2026-12-18T08:00+01:00", "2026-12-21T07:30+01:00")]     // vendredi : puis lundi
    [InlineData("5", "07:30", "2026-12-18T08:00+01:00", "2026-12-25T07:30+01:00")]         // un seul jour : la semaine suivante
    [InlineData("7", "09:00", "2026-12-19T23:30Z", "2026-12-20T09:00+01:00")]              // dimanche à Paris, encore samedi à Londres
    [InlineData("7", "02:30", "2026-03-28T12:00+01:00", "2026-03-29T03:30+02:00")]         // cette heure n'existe pas : la suivante
    [InlineData("7", "02:30", "2026-10-24T12:00+02:00", "2026-10-25T02:30+02:00")]         // elle existe deux fois : la première
    [InlineData("7", "02:30", "2026-10-25T02:30+02:00", "2026-11-01T02:30+01:00")]         // et seulement elle
    public void La_prochaine_fois_suit_les_jours_et_l_heure_du_lieu(string days, string time, string after, string expected) =>
        Assert.Equal(At(expected), Read(null, days, time).Next(At(after), Paris));

    [Fact]
    public void Une_seule_fois_n_a_pas_de_suite()
    {
        var once = Read("2026-12-24", null, "18:00");
        Assert.Equal(At("2026-12-24T18:00+01:00"), once.Next(At("2026-12-20T10:00+01:00"), Paris));
        Assert.Null(once.Next(At("2026-12-24T18:00+01:00"), Paris));
        Assert.Single(once.Upcoming(At("2026-12-20T10:00+01:00"), Paris, 3));
    }

    [Fact]
    public void Les_trois_prochaines_fois_gardent_la_meme_heure_quand_l_heure_change() =>
        Assert.Equal([At("2026-03-28T22:00+01:00"), At("2026-03-29T22:00+02:00"), At("2026-03-30T22:00+02:00")],
            Read(null, "7654321", "22:00").Upcoming(At("2026-03-28T10:00+01:00"), Paris, 3));

    [Theory]
    [InlineData(null, null, "22:00")]
    [InlineData("2026-12-24", "12", "22:00")]
    [InlineData("2026-02-30", null, "22:00")]
    [InlineData(null, "118", "22:00")]
    [InlineData(null, "11", "22:00")]
    [InlineData(null, "1", "25:00")]
    [InlineData(null, "1", null)]
    public void Ce_qui_est_incomplet_ou_impossible_est_refuse(string? date, string? days, string? time) =>
        Assert.NotNull(Timetable.Read(date, days, time).Error);
}

/// <summary>Les commandes programmées, de leur création à ce que la carte en fait.</summary>
[Collection(nameof(CloudCollection))]
public partial class ScheduleTests(CloudFixture cloud)
{
    private const string Everyday = "1234567";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    private static readonly Dictionary<string, string> On = new() { ["state"] = "on" };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private async Task<(Guid Place, DeviceKeyView Access)> DeviceAsync(HttpClient user)
    {
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place, null)));
        // Ce que la carte a annoncé la dernière fois : on peut programmer pendant qu'elle est hors ligne.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Capabilities, new[] { "switch", "reboot", "shutdown", "drawing", Core.Catalog.Order.Unlink })));
        return (place, access);
    }

    private static ScheduleRequest Evening(string type = "switch", Dictionary<string, string>? data = null) =>
        new(type, data ?? On, null, Everyday, "22:00", "Europe/Paris");

    private static Task<HttpResponseMessage> SaveAsync(HttpClient user, string device, ScheduleRequest schedule) =>
        user.PostAsJsonAsync($"/api/devices/{device}/schedules", schedule, Json);

    private static Task<List<ScheduleView>> ListAsync(HttpClient user, string device) =>
        ReadAsync<List<ScheduleView>>(user.GetAsync($"/api/devices/{device}/schedules"));

    private static async Task<ScheduleView> OnlyAsync(HttpClient user, string device) => Assert.Single(await ListAsync(user, device));

    private Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(now, CancellationToken.None);

    private Task TellAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<NoticeSender>().RunAsync(now, CancellationToken.None);

    private Task<List<DeviceCommand>> CommandsAsync(string device) =>
        cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().AsNoTracking().Where(c => c.DeviceId == device).ToListAsync());

    private static Task ConnectedAsync(HttpClient user, string device, bool online = true) => CloudFixture.UntilAsync(
        async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{device}"))).Online == online, online ? "le passage en ligne" : "le passage hors ligne");

    /// <summary>Un membre invité, connecté.</summary>
    private async Task<(HttpClient Client, Guid Id)> MemberAsync(HttpClient by, MemberRole role, Guid place)
    {
        var invitation = await ReadAsync<InvitationView>(by.PostAsJsonAsync(
            "/api/users", new AddUserRequest("Camille", $"{Guid.NewGuid():N}@example.com", role, [place]), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return (client, invitation.UserId);
    }

    [Fact]
    public async Task Une_commande_programmee_part_une_seule_fois_a_l_heure_dite_et_dit_ce_que_la_carte_en_a_fait()
    {
        var user = await cloud.NewUserAsync();
        var (_, access) = await DeviceAsync(user);
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await ConnectedAsync(user, access.DeviceId);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, access.DeviceId, Evening()));

        var planned = await OnlyAsync(user, access.DeviceId);
        Assert.Equal(("switch", "on", Everyday, "22:00", true, false, "Test"),
            (planned.Type, planned.Data["state"], planned.Days, planned.Time, planned.Enabled, planned.Waiting, planned.Author!.DisplayName));
        var at = planned.NextAt!.Value;
        Assert.InRange(at, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));

        await RunAsync(at.AddSeconds(-1));
        Assert.Empty(await CommandsAsync(access.DeviceId));

        // Deux passages en même temps, puis un autre : une seule commande.
        await Task.WhenAll(RunAsync(at.AddSeconds(5)), RunAsync(at.AddSeconds(5)));
        await RunAsync(at.AddSeconds(15));
        var sent = Assert.Single(await CommandsAsync(access.DeviceId));
        Assert.True(sent.Scheduled);
        Assert.Contains((await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{access.DeviceId}/commands"))).Items, c => c.Scheduled);

        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync(at.AddSeconds(30));
            return (await OnlyAsync(user, access.DeviceId)).LastResult == ScheduleResult.Done;
        }, "la réponse de la carte");
        var after = await OnlyAsync(user, access.DeviceId);
        Assert.Equal(at, after.LastAt);
        Assert.InRange(after.NextAt!.Value, at.AddHours(22), at.AddHours(26));
        Assert.Single(await CommandsAsync(access.DeviceId));
    }

    [Fact]
    public async Task Hors_ligne_Kiwibi_attend_dix_minutes_puis_abandonne_et_previent_une_fois()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var (_, access) = await DeviceAsync(user);
        await SaveAsync(user, access.DeviceId, Evening());
        var at = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;

        await RunAsync(at.AddSeconds(5));
        await RunAsync(at.AddMinutes(9));
        Assert.True((await OnlyAsync(user, access.DeviceId)).Waiting);
        Assert.Null((await OnlyAsync(user, access.DeviceId)).LastResult);

        await RunAsync(at.AddMinutes(11));
        var given = await OnlyAsync(user, access.DeviceId);
        Assert.Equal((false, ScheduleResult.Offline, at), (given.Waiting, given.LastResult, given.LastAt));
        Assert.Empty(await CommandsAsync(access.DeviceId));
        await TellAsync(at.AddMinutes(12));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.StartsWith("Commande programmée : ", mail.Subject);
        Assert.Equal("Lampe, Salon", mail.Content.Paragraphs[0]);
        Assert.Contains("hors ligne", mail.Content.Paragraphs[1]);
        Assert.EndsWith($"/devices/{access.DeviceId}?tab=automations", mail.Content.Button!.Url);

        // Le lendemain aussi : déjà dit.
        await RunAsync(given.NextAt!.Value.AddMinutes(11));
        Assert.Equal(given.NextAt, (await OnlyAsync(user, access.DeviceId)).LastAt);
        Assert.Equal(0, await NoticesAsync(email));

        // Revenue à temps, elle reçoit sa commande.
        at = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;
        await RunAsync(at.AddSeconds(5));
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await ConnectedAsync(user, access.DeviceId);
        await RunAsync(at.AddMinutes(4));
        Assert.Single(await CommandsAsync(access.DeviceId));
    }

    private Task<int> NoticesAsync(string email) => cloud.QueryAsync(db => db.Notices.CountAsync(n => n.User!.Email == email));

    [Fact]
    public async Task Sans_e_mail_ni_appareil_pour_les_automatismes_personne_n_est_prevenu()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        await cloud.ChooseAsync(email, Topic.Automations, mail: false, push: true);   // aucun appareil abonné
        var (_, access) = await DeviceAsync(user);
        await SaveAsync(user, access.DeviceId, Evening());
        var at = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;

        await RunAsync(at.AddSeconds(5));
        await RunAsync(at.AddMinutes(11));
        Assert.Equal(ScheduleResult.Offline, (await OnlyAsync(user, access.DeviceId)).LastResult);
        await TellAsync(at.AddMinutes(12));
        Assert.Equal(0, await NoticesAsync(email));
        Assert.Null(cloud.Mails.LastTo(email));
    }

    [Fact]
    public async Task Apres_un_arret_du_serveur_une_commande_trop_en_retard_est_manquee_et_les_jours_passes_ne_sont_pas_rejoues()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var (_, access) = await DeviceAsync(user);
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await ConnectedAsync(user, access.DeviceId);
        await SaveAsync(user, access.DeviceId, Evening());
        // Les heures calmes retardent le message, pas la commande.
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/alerts", new { email = true, quietFrom = "00:00", quietTo = "23:59", timeZone = "Europe/Paris" }));
        var at = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;

        await RunAsync(at.AddDays(3).AddHours(1));
        var after = await OnlyAsync(user, access.DeviceId);
        Assert.Equal(ScheduleResult.Missed, after.LastResult);
        Assert.InRange(after.NextAt!.Value, at.AddDays(3).AddHours(1), at.AddDays(4).AddHours(2));
        Assert.Empty(await CommandsAsync(access.DeviceId));

        await TellAsync(at.AddDays(3).AddHours(1));
        Assert.Equal(1, await NoticesAsync(email));
        await TellAsync(at.AddDays(5));
        Assert.Equal(0, await NoticesAsync(email));
        Assert.Contains("n'a pas pu l'envoyer à temps", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);
    }

    [Fact]
    public async Task Sans_les_droits_de_son_auteur_une_programmation_s_arrete_et_les_administrateurs_sont_prevenus()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var boss = await cloud.NewUserAsync(email);
        var (place, access) = await DeviceAsync(boss);
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await ConnectedAsync(boss, access.DeviceId);

        // Devenu simple utilisateur.
        var (admin, id) = await MemberAsync(boss, MemberRole.Administrator, place);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(admin, access.DeviceId, Evening()));
        await StatusAsync(HttpStatusCode.NoContent, boss.PutAsJsonAsync($"/api/users/{id}", new UpdateUserRequest(MemberRole.User, [place]), Json));
        // Un simple utilisateur lit, et ne change rien.
        var planned = await OnlyAsync(admin, access.DeviceId);
        await StatusAsync(HttpStatusCode.Forbidden, SaveAsync(admin, access.DeviceId, Evening()));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PutAsJsonAsync($"/api/schedules/{planned.Id}/enabled", new EnableRequest(false)));
        await StatusAsync(HttpStatusCode.Forbidden, admin.DeleteAsync($"/api/schedules/{planned.Id}"));

        await RunAsync(planned.NextAt!.Value.AddSeconds(5));
        var stopped = await OnlyAsync(boss, access.DeviceId);
        Assert.Equal((false, null, ScheduleResult.Refused), (stopped.Enabled, stopped.NextAt, stopped.LastResult));
        Assert.Contains("Camille n'a plus le droit", stopped.LastError);
        Assert.Empty(await CommandsAsync(access.DeviceId));
        await TellAsync(planned.NextAt.Value.AddMinutes(1));
        Assert.Contains("suspendue", cloud.Mails.LastTo(email)!.Content.Paragraphs[2]);

        // Reprise, elle part au nom de la personne qui la reprend. Retirée du compte, celle-ci n'y est plus.
        var (other, gone) = await MemberAsync(boss, MemberRole.Administrator, place);
        await StatusAsync(HttpStatusCode.NoContent, other.PutAsJsonAsync($"/api/schedules/{planned.Id}/enabled", new EnableRequest(true)));
        Assert.Equal(gone, (await OnlyAsync(boss, access.DeviceId)).Author!.Id);
        await StatusAsync(HttpStatusCode.NoContent, boss.DeleteAsync($"/api/users/{gone}"));
        await RunAsync((await OnlyAsync(boss, access.DeviceId)).NextAt!.Value.AddSeconds(5));
        Assert.Contains("n'est plus dans ce compte", (await OnlyAsync(boss, access.DeviceId)).LastError);
        Assert.Empty(await CommandsAsync(access.DeviceId));
    }

    [Fact]
    public async Task Une_commande_que_la_carte_n_accepte_plus_suspend_sa_programmation()
    {
        var user = await cloud.NewUserAsync();
        var (_, access) = await DeviceAsync(user);
        await SaveAsync(user, access.DeviceId, Evening());
        var planned = await OnlyAsync(user, access.DeviceId);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Capabilities, new[] { "reboot" }).SetProperty(d => d.Online, true)));

        await RunAsync(planned.NextAt!.Value.AddSeconds(5));
        var stopped = await OnlyAsync(user, access.DeviceId);
        Assert.Equal((false, ScheduleResult.Refused), (stopped.Enabled, stopped.LastResult));
        // Et elle ne reprend pas tant que la carte n'a pas retrouvé cette commande.
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync($"/api/schedules/{planned.Id}/enabled", new EnableRequest(true)));
    }

    [Fact]
    public async Task Une_programmation_se_modifie_se_suspend_et_se_supprime_dans_son_compte_seulement()
    {
        var user = await cloud.NewUserAsync();
        var (_, access) = await DeviceAsync(user);
        var tomorrow = DateTimeOffset.UtcNow.AddDays(1).ToString("yyyy-MM-dd");
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, access.DeviceId, new("switch", On, tomorrow, null, "12:00", "Europe/Paris")));
        var once = await OnlyAsync(user, access.DeviceId);
        Assert.Equal((tomorrow, ""), (once.Date, once.Days));

        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/schedules/{once.Id}", new ScheduleRequest("reboot", null, null, "71", "04:00", "Europe/Paris"), Json));
        var weekly = await OnlyAsync(user, access.DeviceId);
        Assert.Equal(("reboot", "17", "04:00", null), (weekly.Type, weekly.Days, weekly.Time, weekly.Date));

        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/schedules/{once.Id}/enabled", new EnableRequest(false)));
        Assert.Null((await OnlyAsync(user, access.DeviceId)).NextAt);
        await RunAsync(weekly.NextAt!.Value.AddSeconds(5));
        Assert.Empty(await CommandsAsync(access.DeviceId));

        var stranger = await cloud.NewUserAsync();
        Assert.Empty(await ListAsync(stranger, access.DeviceId));
        await StatusAsync(HttpStatusCode.NotFound, SaveAsync(stranger, access.DeviceId, Evening()));
        await StatusAsync(HttpStatusCode.NotFound, stranger.DeleteAsync($"/api/schedules/{once.Id}"));

        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/schedules/{once.Id}"));
        Assert.Empty(await ListAsync(user, access.DeviceId));

        // L'appareil mis à la corbeille emporte ce qui était programmé pour lui ; effacé pour de bon, tout part.
        await SaveAsync(user, access.DeviceId, Evening());
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/devices/{access.DeviceId}"));
        Assert.Equal(0, await cloud.QueryAsync(db => db.Schedules.IgnoreQueryFilters()
            .CountAsync(s => s.DeviceId == access.DeviceId && s.Device!.DeletedAt == null)));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync($"/api/trash/device/{access.DeviceId}/erase", new ConfirmRequest(CloudFixture.Password)));
        Assert.Equal(0, await cloud.QueryAsync(db => db.Schedules.IgnoreQueryFilters().CountAsync(s => s.DeviceId == access.DeviceId)));
    }

    [Fact]
    public async Task Ce_qui_ne_se_programme_pas_est_refuse_et_le_nombre_est_limite()
    {
        var user = await cloud.NewUserAsync();
        var (_, access) = await DeviceAsync(user);
        foreach (var refused in new[]
                 {
                     Evening("shutdown"), Evening(Core.Catalog.Order.Unlink), Evening("drawing", new() { ["strokes"] = "1" }), Evening("volume"),
                     Evening(data: new() { ["state"] = "peut-être" }), Evening() with { TimeZone = "Mars/Olympus" }, Evening() with { Days = "" },
                     Evening() with { Days = null, Date = "2020-01-01" }, Evening() with { Days = null, Date = "2090-01-01" },
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, access.DeviceId, refused));
        Assert.Empty(await ListAsync(user, access.DeviceId));

        for (var i = 0; i < 50; i++) await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, access.DeviceId, Evening()));
        await StatusAsync(HttpStatusCode.Conflict, SaveAsync(user, access.DeviceId, Evening()));
    }
}
