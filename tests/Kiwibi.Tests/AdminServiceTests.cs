using System.Net;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application.Infrastructure.Mailing;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Kiwibi.Tests;

[Collection(nameof(AdminCollection))]
public class AdminServiceTests(AdminFixture admin) : IAsyncLifetime
{
    /// <summary>Chaque essai avance son heure à sa guise : le suivant ne doit rien en retrouver.</summary>
    public async Task InitializeAsync()
    {
        await using var scope = admin.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await db.ServiceIncidents.ExecuteDeleteAsync();
        await db.ServicesSeen.ExecuteDeleteAsync();
        await db.DiskDays.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private ServiceWatcher Watcher => admin.Services.GetRequiredService<ServiceWatcher>();

    private int Mails(string email, string subject) => admin.Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Mail>()
        .Count(m => m.To == email && m.Subject.ToString().StartsWith(subject, StringComparison.Ordinal));

    [Fact]
    public async Task Seul_un_super_administrateur_lit_l_etat_du_service_et_recoit_l_e_mail_d_essai()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/service")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsync("/api/service/mail", null)).StatusCode);

        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        var view = await AdminFixture.ReadAsync<ServiceView>(await http.GetAsync("/api/service"));
        Assert.True(view.Disk.DatabaseBytes > 0);
        Assert.Contains(view.Services.Items, s => s is { Name: "database", Answers: true });
        Assert.True((await http.PostAsync("/api/service/mail", null)).IsSuccessStatusCode);
        Assert.Equal(1, Mails(email, "E-mail d'essai"));
    }

    [Fact]
    public async Task Une_panne_se_dit_une_fois_se_rappelle_chaque_jour_et_se_termine_par_un_dernier_e_mail()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        const string start = "À regarder : les services", again = "Toujours à régler : les services", over = "C'est réglé : les services";
        var now = DateTimeOffset.UtcNow;
        try
        {
            Assert.Equal(HealthLevel.Good, (await Watcher.LookAsync(now, default)).Services.Level);
            // Une coupure plus courte que cinq minutes, le temps d'une mise à jour : personne n'est dérangé.
            admin.Machine.Down.Add("mosquitto");
            Assert.Equal(HealthLevel.Problem, (await Watcher.LookAsync(now.AddMinutes(1), default)).Services.Level);
            admin.Machine.Down.Clear();
            Assert.DoesNotContain((await Watcher.LookAsync(now.AddMinutes(3), default)).Incidents, i => i.Subject == HealthSubject.Services && i.Since > now);
            Assert.Equal(0, Mails(email, over));

            admin.Machine.Down.Add("mosquitto");
            await Watcher.LookAsync(now.AddMinutes(10), default);
            Assert.Equal(0, Mails(email, start));
            await Watcher.LookAsync(now.AddMinutes(16), default);
            await Watcher.LookAsync(now.AddMinutes(17), default);
            Assert.Equal((1, 0), (Mails(email, start), Mails(email, again)));
            await Watcher.LookAsync(now.AddMinutes(17).AddDays(1), default);
            Assert.Equal((1, 1), (Mails(email, start), Mails(email, again)));

            admin.Machine.Down.Clear();
            var after = await Watcher.LookAsync(now.AddMinutes(30).AddDays(1), default);
            Assert.Equal(1, Mails(email, over));
            Assert.Contains(after.Incidents, i => i is { Subject: HealthSubject.Services, Told: true, EndedAt: not null });
        }
        finally { admin.Machine.Down.Clear(); }
    }

    [Fact]
    public async Task Un_service_jamais_vu_ne_manque_a_personne_et_un_service_facultatif_ne_fait_qu_avertir()
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            admin.Machine.Down.Add("video");
            Assert.DoesNotContain((await Watcher.LookAsync(now, default)).Services.Items, s => s.Name == "video");
            admin.Machine.Down.Clear();
            await Watcher.LookAsync(now, default);
            admin.Machine.Down.Add("video");
            var view = await Watcher.LookAsync(now.AddMinutes(1), default);
            Assert.Equal(HealthLevel.Warning, view.Services.Level);
            // Retiré de l'installation : une semaine plus tard, il n'est plus attendu.
            Assert.DoesNotContain((await Watcher.LookAsync(now.AddDays(8), default)).Services.Items, s => s.Name == "video");
        }
        finally { admin.Machine.Down.Clear(); }
    }

    [Fact]
    public async Task Les_sauvegardes_notees_par_le_script_et_les_e_mails_comptes_se_lisent()
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        await admin.OwnerAsync($"""DELETE FROM "BackupDays" """);
        Assert.Equal(HealthLevel.Unknown, (await Watcher.LookAsync(now, default)).Backups.Level);
        await admin.OwnerAsync($"""INSERT INTO "BackupDays" VALUES ({today.AddDays(-3)}, {now.AddDays(-3)}, NULL, 10, 40), ({today}, {now.AddHours(-1)}, NULL, 20, 60)""");
        var backups = (await Watcher.LookAsync(now, default)).Backups;
        Assert.Equal((HealthLevel.Good, 20L, 60L), (backups.Level, backups.Bytes, backups.TotalBytes));
        Assert.Equal([true, false, false, true], backups.Days.Select(d => d.Done));
        Assert.Equal(HealthLevel.Problem, (await Watcher.LookAsync(now.AddDays(2), default)).Backups.Level);

        // Avec le rôle de l'administration, comme en vrai.
        await admin.OwnerAsync($"""DELETE FROM "MailDays" """);
        var book = new MailBook(admin.Services.GetRequiredService<DatabaseConnection>(), TimeProvider.System, NullLogger<MailBook>.Instance);
        foreach (var outcome in new[] { MailOutcome.Sent, MailOutcome.Refused, MailOutcome.Failed, MailOutcome.Failed }) await book.NoteAsync(outcome, default);
        var mails = (await Watcher.LookAsync(DateTimeOffset.UtcNow, default)).Mails;
        Assert.Equal(new MailCount(1, 1, 2), mails.Week);
        Assert.Equal(HealthLevel.Warning, mails.Level);
        await book.NoteAsync(MailOutcome.Sent, default);
        Assert.Equal(HealthLevel.Good, (await Watcher.LookAsync(DateTimeOffset.UtcNow, default)).Mails.Level);
        await admin.OwnerAsync($"""DELETE FROM "BackupDays" """);
        await admin.OwnerAsync($"""DELETE FROM "MailDays" """);
    }
}
