using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Kiwibi.Tests;

/// <summary>Les notes internes d'un compte, vues des collaborateurs seulement.</summary>
[Collection(nameof(AdminCollection))]
public class AdminNotesTests(AdminFixture admin)
{
    private static Task<Page<NoteRow>> NotesAsync(HttpClient http, Guid account) =>
        AdminFixture.ReadAsync<Page<NoteRow>>(http.GetAsync($"/api/accounts/{account}/notes").Result);

    /// <summary>Un collaborateur sans droit de super administrateur.</summary>
    private async Task<(HttpClient, string)> PlainAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var made = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, Kiwibi.Admin.Domain.OperatorRole.Administrator);
        return made;
    }

    [Fact]
    public async Task Chacun_ecrit_et_modifie_ses_notes_une_seule_est_epinglee_et_le_journal_garde_l_avant()
    {
        var client = await admin.ClientAsync("Maison Notes", "Salon", "Lampe");
        var (camille, _) = await PlainAsync();
        var (sacha, _) = await PlainAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await camille.PostAsJsonAsync($"/api/accounts/{client.Account}/notes", new NoteRequest(NoteKind.Remark, " "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await camille.PostAsJsonAsync($"/api/accounts/{client.Account}/notes",
            new NoteRequest(NoteKind.Call, "Appelé", new DateOnly(2026, 12, 30)))).StatusCode);
        (await camille.PostAsJsonAsync($"/api/accounts/{client.Account}/notes", new NoteRequest(NoteKind.Call, "Appelé : souci de box.", null, Pinned: true))).EnsureSuccessStatusCode();
        (await sacha.PostAsJsonAsync($"/api/accounts/{client.Account}/notes", new NoteRequest(NoteKind.Remark, "Client prioritaire.", null, Pinned: true))).EnsureSuccessStatusCode();

        var notes = await NotesAsync(camille, client.Account);
        Assert.Equal(2, notes.Total);
        Assert.Single(notes.Items, n => n.Pinned);
        Assert.Equal("Client prioritaire.", notes.Items[0].Text);
        var pinned = await AdminFixture.ReadAsync<NoteRow>(await camille.GetAsync($"/api/accounts/{client.Account}/notes/pinned"));
        Assert.Equal("Client prioritaire.", pinned.Text);

        var mine = notes.Items.Single(n => n.Mine);
        var theirs = notes.Items.Single(n => !n.Mine);
        Assert.False(theirs.CanDelete);
        Assert.Equal(HttpStatusCode.Forbidden, (await camille.PutAsJsonAsync($"/api/notes/{theirs.Id}", new NoteRequest(NoteKind.Remark, "Changé"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await camille.PostAsync($"/api/notes/{theirs.Id}/delete", null)).StatusCode);
        (await camille.PutAsJsonAsync($"/api/notes/{mine.Id}", new NoteRequest(NoteKind.Call, "Appelé : souci de box, rappeler lundi."))).EnsureSuccessStatusCode();
        Assert.NotNull((await NotesAsync(camille, client.Account)).Items.Single(n => n.Id == mine.Id).EditedAt);
        var journal = await camille.GetStringAsync("/api/journal?page=1");
        Assert.Contains("Appelé : souci de box. → Call : Appelé : souci de box, rappeler lundi.", journal);

        // Épingler l'autre désépingle la première ; un super administrateur supprime n'importe laquelle.
        (await camille.PostAsJsonAsync($"/api/notes/{mine.Id}/mark", new NoteMarkRequest(true, null))).EnsureSuccessStatusCode();
        Assert.Equal(mine.Id, (await AdminFixture.ReadAsync<NoteRow>(await camille.GetAsync($"/api/accounts/{client.Account}/notes/pinned"))).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await camille.PostAsJsonAsync($"/api/notes/{mine.Id}/mark", new NoteMarkRequest(null, true))).StatusCode);
        var superEmail = $"{Guid.NewGuid():N}@example.com";
        var (boss, _) = await admin.NewOperatorAsync(superEmail);
        await admin.SetRoleAsync(superEmail, Kiwibi.Admin.Domain.OperatorRole.SuperAdministrator);
        (await boss.PostAsync($"/api/notes/{theirs.Id}/delete", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, (await NotesAsync(camille, client.Account)).Total);
    }

    [Fact]
    public async Task Les_rappels_echus_vont_sur_le_tableau_de_bord_et_partent_par_e_mail_une_fois()
    {
        var client = await admin.ClientAsync("Maison Rappel", "Cave", "Sonde");
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        var today = new DateOnly(2026, 12, 28);
        var text = $"Rappeler pour la sonde ({Guid.NewGuid():N}).";
        (await http.PostAsJsonAsync($"/api/accounts/{client.Account}/notes", new NoteRequest(NoteKind.Todo, text, today))).EnsureSuccessStatusCode();
        (await http.PostAsJsonAsync($"/api/accounts/{client.Account}/notes", new NoteRequest(NoteKind.Todo, "Plus tard.", today.AddDays(3)))).EnsureSuccessStatusCode();

        Assert.Empty(await AdminFixture.ReadAsync<List<ReminderRow>>(await http.GetAsync($"/api/notes/reminders?today={today.AddDays(-1):yyyy-MM-dd}")));
        var due = await AdminFixture.ReadAsync<List<ReminderRow>>(await http.GetAsync($"/api/notes/reminders?today={today:yyyy-MM-dd}"));
        Assert.Equal(("Maison Rappel", text), (Assert.Single(due).Account, due[0].Text));

        var reminders = admin.Services.GetRequiredService<NoteReminders>();
        Assert.True(await reminders.SendAsync(today, CancellationToken.None) >= 1);
        var mail = admin.Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Mail>().Last(m => m.To == email);
        Assert.Contains(mail.Content.Paragraphs, p => p.In("fr") == $"Maison Rappel : {text}");
        Assert.DoesNotContain(mail.Content.Paragraphs, p => p.In("fr").Contains("Plus tard."));
        var before = admin.Mailer.ReceivedCalls().Count();
        await reminders.SendAsync(today, CancellationToken.None);
        Assert.DoesNotContain(admin.Mailer.ReceivedCalls().Skip(before).Select(c => c.GetArguments()[0]).OfType<Mail>(), m => m.To == email);

        // Coché « Fait » : il quitte le tableau de bord.
        (await http.PostAsJsonAsync($"/api/notes/{due[0].Id}/mark", new NoteMarkRequest(null, true))).EnsureSuccessStatusCode();
        Assert.Empty(await AdminFixture.ReadAsync<List<ReminderRow>>(await http.GetAsync($"/api/notes/reminders?today={today:yyyy-MM-dd}")));
    }

    [Fact]
    public async Task Les_notes_d_un_compte_efface_par_Kiwibi_partent_avec_lui()
    {
        var client = await admin.ClientAsync("Maison Effacée", "Cave", "Sonde");
        var (http, _) = await admin.NewOperatorAsync();
        (await http.PostAsJsonAsync($"/api/accounts/{client.Account}/notes", new NoteRequest(NoteKind.Remark, "À garder ?"))).EnsureSuccessStatusCode();

        await admin.KiwibiAsync(client.Account, async db =>
        {
            db.ShowTrash = true;
            await db.Devices.ExecuteDeleteAsync();
            await db.Accounts.Where(a => a.Id == client.Account).ExecuteDeleteAsync();
            await SupportSignal.NotifyAsync(db.Database, [client.Account.ToString()], CancellationToken.None);
            return 0;
        });
        await CloudFixture.UntilAsync(async () =>
        {
            await using var scope = admin.Services.CreateAsyncScope();
            return !await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Notes.AnyAsync(n => n.AccountId == client.Account);
        }, "les notes du compte effacé");
    }
}
