using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Help;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Kiwibi.Tests;

/// <summary>Les demandes d'aide des clients, vues et traitées depuis l'administration.</summary>
[Collection(nameof(AdminCollection))]
public class AdminHelpTests(AdminFixture admin)
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 0xFF, 0xD9];

    /// <summary>Comme Kiwibi l'écrit quand un client envoie le formulaire, puis le signal qu'il envoie.</summary>
    private async Task<Guid> AskAsync(AdminFixture.Client client, string text, bool signal = false) => await admin.KiwibiAsync(client.Account, async db =>
    {
        var now = DateTimeOffset.UtcNow;
        var thread = new HelpThread
        {
            AccountId = client.Account, AuthorId = client.User, AuthorName = "Cliente", Subject = HelpSubject.Connection,
            DeviceId = client.Device, State = HelpState.Waiting, CreatedAt = now, LastAt = now,
            Context = new HelpContext("1.0.0+abcdef1", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Version/18.0 Mobile Safari/604.1",
                "fr", "/devices", "SuperAdministrator", new HelpDeviceContext(client.Device, "montre-essai", "watch", "1.2.0", "0.7.0", false, now, "Wi-Fi faible", null, null, -82)),
        };
        thread.Messages.Add(new HelpMessage { AccountId = client.Account, ThreadId = thread.Id, At = now, AuthorName = "Cliente", Text = text, Image = Jpeg });
        db.HelpThreads.Add(thread);
        await db.SaveChangesAsync();
        if (signal) await DatabaseSignals.SendAsync(db.Database, HelpSignals.Channel, [thread.Id.ToString()], CancellationToken.None);
        return thread.Id;
    });

    [Fact]
    public async Task Un_collaborateur_lit_la_demande_et_son_contexte_puis_repond_par_une_demande_a_Kiwibi()
    {
        var client = await admin.ClientAsync("Maison Aide", "Salon", "Montre");
        var (http, _) = await admin.NewOperatorAsync();
        var id = await AskAsync(client, "Ma montre ne se connecte plus depuis hier.");

        var list = await AdminFixture.ReadAsync<Page<HelpRow>>(await http.GetAsync($"/api/help?account={client.Account}"));
        var row = Assert.Single(list.Items);
        // Le sujet s'écrit comme la page l'envoie, en minuscules ; un sujet inconnu est refusé.
        Assert.Single((await AdminFixture.ReadAsync<Page<HelpRow>>(await http.GetAsync($"/api/help?account={client.Account}&subject=connection"))).Items);
        Assert.Empty((await AdminFixture.ReadAsync<Page<HelpRow>>(await http.GetAsync($"/api/help?account={client.Account}&subject=alerts"))).Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/help?subject=inconnu")).StatusCode);
        Assert.Equal((id, "Maison Aide", HelpState.Waiting, (string?)null), (row.Id, row.Account, row.State, row.AssignedTo));
        Assert.True(await AdminFixture.ReadAsync<int>(await http.GetAsync("/api/help/waiting")) >= 1);

        var detail = await AdminFixture.ReadAsync<HelpDetail>(await http.GetAsync($"/api/help/{id}"));
        Assert.Equal(("Wi-Fi faible", -82), (detail.Context.Device!.Cause, detail.Context.Device.Wifi));
        Assert.Contains("Safari", detail.BrowserName);
        var message = Assert.Single(detail.Messages);
        Assert.True(message.Image);
        Assert.Equal(Jpeg, await http.GetByteArrayAsync($"/api/help/images/{message.Id}"));

        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync($"/api/help/{id}/reply", new HelpAnswerRequest("  "))).StatusCode);
        await AdminFixture.ReadAsync<RequestView>(await http.PostAsJsonAsync($"/api/help/{id}/reply",
            new HelpAnswerRequest("Rapprochez-la de la box : le Wi-Fi est très faible.")));
        // Déposée pour Kiwibi, avec le prénom du collaborateur ; celui qui répond prend la demande.
        var request = await admin.KiwibiAsync(client.Account, db => db.SupportRequests.SingleAsync(r => r.ThreadId == id));
        Assert.Equal((SupportKind.HelpReply, "Rapprochez-la de la box : le Wi-Fi est très faible."), (request.Kind, request.Text));
        Assert.DoesNotContain("@", request.OperatorName);
        detail = await AdminFixture.ReadAsync<HelpDetail>(await http.GetAsync($"/api/help/{id}"));
        Assert.True(detail.Mine);
        Assert.Single(detail.Pending);
        Assert.Single((await AdminFixture.ReadAsync<Page<HelpRow>>(await http.GetAsync("/api/help?mine=true&filter=all"))).Items, r => r.Id == id);

        await http.PostAsync($"/api/help/{id}/leave", null);
        Assert.False((await AdminFixture.ReadAsync<HelpDetail>(await http.GetAsync($"/api/help/{id}"))).Mine);
        await AdminFixture.ReadAsync<RequestView>(await http.PostAsync($"/api/help/{id}/close", null));
        Assert.Equal(SupportKind.HelpClose, await admin.KiwibiAsync(client.Account,
            db => db.SupportRequests.Where(r => r.ThreadId == id).OrderByDescending(r => r.At).Select(r => r.Kind).FirstAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/help?filter=inconnu")).StatusCode);
    }

    [Fact]
    public async Task Les_collaborateurs_sont_prevenus_par_e_mail_sauf_ceux_qui_l_ont_coupe()
    {
        var client = await admin.ClientAsync("Maison Courrier", "Cave", "Sonde");
        var wanted = $"{Guid.NewGuid():N}@example.com";
        var quiet = $"{Guid.NewGuid():N}@example.com";
        await admin.NewOperatorAsync(wanted);
        var (silenced, _) = await admin.NewOperatorAsync(quiet);
        (await silenced.PutAsJsonAsync("/api/me/help-mails", new HelpMailsRequest(false))).EnsureSuccessStatusCode();
        Assert.False((await AdminFixture.ReadAsync<MeView>(await silenced.GetAsync("/api/me"))).HelpMails);

        var id = await AskAsync(client, "La sonde de la cave ne remonte plus rien.", signal: true);
        Mail? Received(string to) => admin.Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Mail>()
            .LastOrDefault(m => m.To == to && m.Content.Button?.Url.EndsWith($"/help/{id}") == true);
        await CloudFixture.UntilAsync(() => Task.FromResult(Received(wanted) is not null), "l'e-mail au collaborateur");
        var mail = Received(wanted)!;
        Assert.Contains(mail.Content.Paragraphs, p => p.In("fr") == "La sonde de la cave ne remonte plus rien.");
        Assert.Null(Received(quiet));
    }
}
