using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;
using Kiwibi.Core.Accounts;

namespace Kiwibi.Tests;

[Collection(nameof(AdminCollection))]
public class AdminSandboxTests(AdminFixture admin)
{
    [Fact]
    public async Task Tout_collaborateur_lit_les_limites_du_bac_a_sable_et_seul_un_super_administrateur_les_change()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        var before = await AdminFixture.ReadAsync<SandboxLimitValues>(await http.GetAsync("/api/sandbox-limits"));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync("/api/sandbox-limits", before with { MaxSpaces = 3 })).StatusCode);

        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        try
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/sandbox-limits", before with { QuestionsPerSpace = -1 })).StatusCode);
            var wanted = new SandboxLimitValues(3, 5, 50);
            Assert.True((await http.PutAsJsonAsync("/api/sandbox-limits", wanted)).IsSuccessStatusCode);
            Assert.Equal(wanted, await AdminFixture.ReadAsync<SandboxLimitValues>(await http.GetAsync("/api/sandbox-limits")));
            var journal = await AdminFixture.ReadAsync<Kiwibi.Application.Page<ActionView>>(await http.GetAsync("/api/journal"));
            Assert.Contains(journal.Items, a => a.Kind == ActionKinds.SandboxLimitsChanged && a.Detail!.EndsWith("→ 3/5/50"));
        }
        finally
        {
            await http.PutAsJsonAsync("/api/sandbox-limits", before);
        }
    }
}
