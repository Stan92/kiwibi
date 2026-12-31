using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;
using Kiwibi.Core.Welcome;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

[Collection(nameof(AdminCollection))]
public class AdminWelcomeTests(AdminFixture admin)
{
    [Fact]
    public async Task Tout_collaborateur_lit_le_delai_et_seul_un_super_administrateur_le_change()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        Assert.Equal(new WelcomeView(WelcomeRules.DefaultDays), await AdminFixture.ReadAsync<WelcomeView>(await http.GetAsync("/api/welcome")));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync("/api/welcome", new { helpAfterDays = 5 })).StatusCode);

        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        try
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/welcome", new { helpAfterDays = 31 })).StatusCode);
            Assert.True((await http.PutAsJsonAsync("/api/welcome", new { helpAfterDays = 5 })).IsSuccessStatusCode);
            Assert.Equal(new WelcomeView(5), await AdminFixture.ReadAsync<WelcomeView>(await http.GetAsync("/api/welcome")));
            var journal = await AdminFixture.ReadAsync<Kiwibi.Application.Page<ActionView>>(await http.GetAsync("/api/journal"));
            Assert.Contains(journal.Items, a => a.Kind == ActionKinds.WelcomeDelayChanged && a.Detail == "3 j → 5 j");
        }
        finally
        {
            await http.PutAsJsonAsync("/api/welcome", new { helpAfterDays = WelcomeRules.DefaultDays });
        }
    }

    [Fact]
    public async Task Un_compte_sans_carte_apres_le_delai_est_a_accompagner_avec_l_etape_qui_manque()
    {
        var name = $"Accueil {Guid.NewGuid():N}"[..20];
        var client = await admin.ClientAsync(name, "Maison", "Lampe");
        var (http, _) = await admin.NewOperatorAsync();
        async Task<AccountRow?> FindAsync(string order) =>
            (await AdminFixture.ReadAsync<Kiwibi.Application.Page<AccountRow>>(await http.GetAsync($"/api/accounts?order={order}&search={Uri.EscapeDataString(name)}")))
            .Items.SingleOrDefault();

        // Sa carte s'est connectée : branchement fait, pas à accompagner.
        var done = await FindAsync("recent");
        Assert.NotNull(done?.FirstCardAt);
        Assert.Null(done.Missing);
        Assert.Null(await FindAsync("welcome"));

        // Inscrit il y a 5 jours, carte jamais vue, e-mail d'aide parti hier.
        var mailed = DateTimeOffset.UtcNow.AddDays(-1);
        await admin.KiwibiAsync(client.Account, async db =>
        {
            await db.Devices.IgnoreQueryFilters().Where(d => d.AccountId == client.Account).ExecuteUpdateAsync(d => d.SetProperty(x => x.FirstSeenAt, (DateTimeOffset?)null));
            return await db.Accounts.Where(a => a.Id == client.Account).ExecuteUpdateAsync(a => a
                .SetProperty(x => x.CreatedAt, DateTimeOffset.UtcNow.AddDays(-5)).SetProperty(x => x.WelcomeHelpSentAt, mailed));
        });
        Assert.Equal(FirstStep.Link, (await FindAsync("welcome"))?.Missing);
        var detail = await AdminFixture.ReadAsync<AccountDetail>(await http.GetAsync($"/api/accounts/{client.Account}"));
        Assert.Equal(mailed, detail.HelpMailAt!.Value, TimeSpan.FromSeconds(1));
        Assert.True((await AdminFixture.ReadAsync<FiguresView>(await http.GetAsync("/api/figures"))).ToWelcome >= 1);

        // Appareil à la corbeille : il manque un appareil.
        await admin.KiwibiAsync(client.Account, db => db.Devices.IgnoreQueryFilters().Where(d => d.AccountId == client.Account)
            .ExecuteUpdateAsync(d => d.SetProperty(x => x.DeletedAt, DateTimeOffset.UtcNow)));
        Assert.Equal(FirstStep.Device, (await FindAsync("welcome"))?.Missing);

        // Suspendu : plus à accompagner.
        await admin.KiwibiAsync(client.Account, db => db.Accounts.Where(a => a.Id == client.Account)
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.SuspendedAt, DateTimeOffset.UtcNow)));
        Assert.Null(await FindAsync("welcome"));
        Assert.Equal(FirstStep.Device, (await FindAsync("recent"))?.Missing);
    }

    [Fact]
    public async Task Un_compte_dans_le_delai_n_est_pas_encore_a_accompagner()
    {
        var name = $"Récent {Guid.NewGuid():N}"[..20];
        var client = await admin.ClientAsync(name, "Maison", "Lampe");
        await admin.KiwibiAsync(client.Account, db => db.Devices.IgnoreQueryFilters().Where(d => d.AccountId == client.Account)
            .ExecuteUpdateAsync(d => d.SetProperty(x => x.FirstSeenAt, (DateTimeOffset?)null)));
        var (http, _) = await admin.NewOperatorAsync();
        var found = await AdminFixture.ReadAsync<Kiwibi.Application.Page<AccountRow>>(
            await http.GetAsync($"/api/accounts?order=welcome&search={Uri.EscapeDataString(name)}"));
        Assert.Empty(found.Items);
        var detail = await AdminFixture.ReadAsync<AccountDetail>(await http.GetAsync($"/api/accounts/{client.Account}"));
        Assert.Null(detail.HelpMailAt);
        Assert.Equal(FirstStep.Link, detail.Account.Missing);
    }
}
