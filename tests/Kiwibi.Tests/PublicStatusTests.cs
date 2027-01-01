using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.UseCases;
using Kiwibi.Core.Announcements;
using Kiwibi.Core.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiwibi.Tests;

public class StatusRuleTests
{
    private static StatusCheck Good => new(true, TimeSpan.FromMilliseconds(20));
    private static StatusCheck Slow => new(true, TimeSpan.FromSeconds(7));
    private static StatusCheck Bad => new(false, TimeSpan.FromSeconds(10));
    private static StatusLevel Judge(params StatusCheck[] checks) => StatusRules.Default.Judge(checks, false);

    [Fact]
    public void Une_coupure_d_un_instant_ne_se_voit_pas_trois_de_suite_sont_une_panne()
    {
        Assert.Equal(StatusLevel.Good, Judge(Good));
        Assert.Equal(StatusLevel.Good, Judge(Good, Good, Bad));
        Assert.Equal(StatusLevel.Good, Judge(Bad));
        Assert.Equal(StatusLevel.Disturbed, Judge(Good, Bad, Bad));
        Assert.Equal(StatusLevel.Disturbed, Judge(Slow, Good, Slow));
        Assert.Equal(StatusLevel.Down, Judge(Good, Bad, Bad, Bad));
        // Il revient : d'abord perturbé, puis de nouveau bon.
        Assert.Equal(StatusLevel.Disturbed, Judge(Bad, Bad, Bad, Good));
        Assert.Equal(StatusLevel.Good, Judge(Bad, Bad, Bad, Good, Good));
    }

    [Fact]
    public void Une_maintenance_annoncee_explique_la_coupure_et_les_seuils_se_reglent()
    {
        Assert.Equal(StatusLevel.Maintenance, StatusRules.Default.Judge([Bad, Bad, Bad], true));
        Assert.Equal(StatusLevel.Good, StatusRules.Default.Judge([Good, Good], true));
        Assert.Equal(StatusLevel.Down, new StatusRules(5, 2).Judge([Good, Bad, Bad], false));
        Assert.Equal(StatusLevel.Good, new StatusRules(8, 3).Judge([Slow, Slow, Slow], false));
        Assert.False(new StatusRules(0, 3).IsValid);
        Assert.False(new StatusRules(5, 1).IsValid);
    }

    [Fact]
    public void Cent_pour_cent_seulement_si_rien_n_a_manque()
    {
        Assert.Null(StatusRules.Uptime(0, 0));
        Assert.Equal(100, StatusRules.Uptime(129_600, 0));
        Assert.Equal(99.99, StatusRules.Uptime(129_600, 1));
        Assert.Equal(97.5, StatusRules.Uptime(200, 5));
    }
}

[Collection(nameof(AdminCollection))]
public class PublicStatusTests(AdminFixture admin) : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        admin.Machine.Down.Clear();
        await using var scope = admin.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await db.StatusDays.ExecuteDeleteAsync();
        await db.StatusSettings.ExecuteDeleteAsync();
        await admin.OwnerAsync($"""DELETE FROM "Announcements" """);   // l'administration n'en a pas le droit
    }

    public Task DisposeAsync()
    {
        admin.Machine.Down.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Un serveur d'administration qui vient de démarrer : rien en mémoire, seulement la base.</summary>
    private PublicStatusBoard NewBoard() => new(admin.Services.GetRequiredService<IServiceScopeFactory>(), admin.Machine, TimeProvider.System, NullLogger<PublicStatusBoard>.Instance);

    private static PublicServiceView Of(PublicStatusView view, PublicService service) => view.Services.Single(s => s.Service == service);

    [Fact]
    public async Task Une_panne_se_voit_compte_dans_le_jour_et_survit_a_un_redemarrage()
    {
        var now = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(12), TimeSpan.Zero);
        // Une journée d'il y a longtemps, qui sort de la page.
        await admin.OwnerAsync($"""INSERT INTO admin."StatusDays" ("Service", "Day", "Checks", "Failed", "Worst") VALUES ('Site', {DateOnly.FromDateTime(now.UtcDateTime).AddDays(-89)}, 1440, 1440, 'Down')""");
        var board = NewBoard();
        var view = await board.LookAsync(now, default);
        Assert.Equal([PublicService.Site, PublicService.Cards, PublicService.Mails], view.Services.ConvertAll(s => s.Service));
        Assert.Equal(StatusLevel.Good, view.Level);
        Assert.Equal((90, StatusLevel.Down, (StatusLevel?)null), (Of(view, PublicService.Site).Days.Count, Of(view, PublicService.Site).Days[0].Level, Of(view, PublicService.Site).Days[1].Level));

        admin.Machine.Down.Add("cards");
        for (var i = 1; i <= 3; i++) view = await board.LookAsync(now.AddMinutes(i), default);
        Assert.Equal((StatusLevel.Down, StatusLevel.Down, StatusLevel.Good), (view.Level, Of(view, PublicService.Cards).Level, Of(view, PublicService.Site).Level));

        // L'administration redémarre pendant la panne : le jour est gardé, et le service en panne n'est pas oublié.
        view = await NewBoard().LookAsync(now.AddMinutes(4), default);
        var today = Of(view, PublicService.Cards).Days[^1];
        Assert.Equal((StatusLevel.Down, 20d), (today.Level, today.Uptime));

        // Le lendemain, le jour le plus ancien est effacé.
        await board.LookAsync(now.AddDays(1), default);
        await using var scope = admin.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AdminDbContext>().StatusDays.AnyAsync(d => d.Checks == 1440));
    }

    [Fact]
    public async Task Ce_qui_n_a_jamais_repondu_n_est_pas_montre()
    {
        admin.Machine.Down.Add("mails");
        var view = await NewBoard().LookAsync(DateTimeOffset.UtcNow, default);
        Assert.DoesNotContain(view.Services, s => s.Service == PublicService.Mails);
    }

    [Fact]
    public async Task Une_annonce_parait_aussitot_et_une_maintenance_n_est_pas_une_panne()
    {
        var (http, _) = await admin.NewOperatorAsync($"{Guid.NewGuid():N}@example.com");
        var board = admin.Services.GetRequiredService<PublicStatusBoard>();
        var now = DateTimeOffset.UtcNow;
        await board.LookAsync(now, default);

        async Task<Guid> SayAsync(AnnouncementKind kind, string text)
        {
            var answer = await http.PostAsJsonAsync("/api/announcements", new { kind = kind.ToString().ToLowerInvariant(), text, startsAt = (DateTimeOffset?)null, endsAt = now.AddHours(2) });
            return (await AdminFixture.ReadAsync<AnnouncementRow>(answer)).Announcement.Id;
        }
        // Une simple information n'a rien à faire sur la page d'état.
        var information = await SayAsync(AnnouncementKind.Information, "Une nouveauté");
        Assert.Empty(board.Latest.Notices);
        (await http.PostAsync($"/api/announcements/{information}/end", null)).EnsureSuccessStatusCode();
        var maintenance = await SayAsync(AnnouncementKind.Maintenance, "Mise à jour de la base");
        Assert.Equal((AnnouncementState.Current, "Mise à jour de la base"), (board.Latest.Notices.Single().State, board.Latest.Notices.Single().Text));

        admin.Machine.Down.Add("kiwibi");
        PublicStatusView view = board.Latest;
        for (var i = 1; i <= 3; i++) view = await board.LookAsync(now.AddMinutes(i), default);
        Assert.Equal((StatusLevel.Maintenance, 100d), (Of(view, PublicService.Site).Level, Of(view, PublicService.Site).Uptime));

        (await http.PostAsync($"/api/announcements/{maintenance}/end", null)).EnsureSuccessStatusCode();
        Assert.Equal(AnnouncementState.Ended, board.Latest.Notices.Single().State);
    }

    [Fact]
    public async Task La_page_s_ouvre_sans_connexion_et_seuls_les_super_administrateurs_reglent_les_seuils()
    {
        await admin.Services.GetRequiredService<PublicStatusBoard>().LookAsync(DateTimeOffset.UtcNow, default);
        var answer = await admin.CreateClient().GetAsync("/status/now");
        answer.EnsureSuccessStatusCode();
        Assert.Equal("public, max-age=30", answer.Headers.CacheControl!.ToString());
        var text = await answer.Content.ReadAsStringAsync();
        Assert.Contains("\"service\":\"site\"", text);
        // Rien de la machine ni de ses adresses.
        Assert.DoesNotContain("8883", text);
        Assert.DoesNotContain("example", text);

        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync("/api/status-rules", new StatusRules(2, 4))).StatusCode);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        Assert.Equal(StatusRules.Default, await AdminFixture.ReadAsync<StatusRules>(await http.GetAsync("/api/status-rules")));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/status-rules", new StatusRules(0, 4))).StatusCode);
        (await http.PutAsJsonAsync("/api/status-rules", new StatusRules(2, 4))).EnsureSuccessStatusCode();
        Assert.Equal(new StatusRules(2, 4), await AdminFixture.ReadAsync<StatusRules>(await http.GetAsync("/api/status-rules")));
    }

    [Fact]
    public async Task Chacun_peut_couper_les_e_mails_du_service()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        Assert.True((await AdminFixture.ReadAsync<MeView>(await http.GetAsync("/api/me"))).ServiceMails);
        (await http.PutAsJsonAsync("/api/service/my-mails", new ServiceMailsRequest(false))).EnsureSuccessStatusCode();
        Assert.False((await AdminFixture.ReadAsync<MeView>(await http.GetAsync("/api/me"))).ServiceMails);
    }
}
