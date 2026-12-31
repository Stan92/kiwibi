using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Application.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les clés et le plafond de l'assistant de l'administration (plan de l'assistant de l'administration, étape 1).</summary>
[Collection(nameof(AdminCollection))]
public class AiAdminTests(AdminFixture admin)
{
    private async Task<HttpClient> SuperAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        return client;
    }

    [Fact]
    public async Task Une_cle_se_verifie_se_chiffre_et_ne_revient_jamais()
    {
        var http = await SuperAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/ai/keys/openai",
            new { key = "sk-admin-0000000000000000-abcd", password = "mauvais" })).StatusCode);
        var refused = await http.PutAsJsonAsync("/api/ai/keys/openai", new { key = "sk-admin-refusee-000000000000", password = AdminFixture.Password });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("refuse", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsJsonAsync("/api/ai/keys/gemini",
            new { key = "sk-admin-0000000000000000-abcd", password = AdminFixture.Password })).StatusCode);

        var key = $"sk-admin-{Guid.NewGuid():N}-wxyz";
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync("/api/ai/keys/openai", new { key, password = AdminFixture.Password })).StatusCode);
        var listed = await http.GetStringAsync("/api/ai/keys");
        Assert.DoesNotContain(key, listed);
        var view = Assert.Single(await AdminFixture.ReadAsync<AiKeyView[]>(await http.GetAsync("/api/ai/keys")), k => k.Provider == "openai");
        Assert.Equal("wxyz", view.Hint);

        await using (var scope = admin.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().AiKeys.SingleAsync(k => k.Provider == Kiwibi.Core.Ai.AiProvider.OpenAi);
            Assert.DoesNotContain(key, System.Text.Encoding.UTF8.GetString(stored.Content));
            Assert.Equal(key, scope.ServiceProvider.GetRequiredService<Kiwibi.Application.Infrastructure.Ai.AiKeySafe>().Open(stored.Content));
        }
        var journal = await http.GetStringAsync("/api/journal");
        Assert.Contains(ActionKinds.AiKeySet, journal);
        Assert.DoesNotContain(key, journal);

        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync("/api/ai/keys/openai/remove", new { password = AdminFixture.Password })).StatusCode);
        Assert.DoesNotContain(await AdminFixture.ReadAsync<AiKeyView[]>(await http.GetAsync("/api/ai/keys")), k => k.Provider == "openai");
    }

    [Fact]
    public async Task Le_plafond_est_garde_en_base_et_regle_par_un_super_administrateur()
    {
        var http = await SuperAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = 0, password = AdminFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = 500, password = "mauvais" })).StatusCode);
        var limit = Random.Shared.Next(100, 900);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = limit, password = AdminFixture.Password })).StatusCode);
        var usage = await AdminFixture.ReadAsync<AiUsageView>(await http.GetAsync("/api/ai/usage"));
        Assert.Equal(limit, usage.Limit);
        Assert.Contains($"→ {limit}", await http.GetStringAsync("/api/journal"));

        // Les appels du mois sont comptés, ceux refusés exceptés.
        await using (var scope = admin.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var before = usage.Calls;
            db.AiCalls.AddRange(
                new OperatorAiCall { At = DateTimeOffset.UtcNow, Provider = Kiwibi.Core.Ai.AiProvider.Anthropic, Model = "essai", InputTokens = 10, OutputTokens = 5, Outcome = Kiwibi.Application.Domain.AiOutcome.Done },
                new OperatorAiCall { At = DateTimeOffset.UtcNow, Provider = Kiwibi.Core.Ai.AiProvider.Anthropic, Model = "essai", Outcome = Kiwibi.Application.Domain.AiOutcome.Refused });
            await db.SaveChangesAsync();
            Assert.Equal(before + 1, (await AdminFixture.ReadAsync<AiUsageView>(await http.GetAsync("/api/ai/usage"))).Calls);
        }
    }

    [Fact]
    public async Task Un_administrateur_ne_touche_ni_aux_cles_ni_au_plafond()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/ai/keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/ai/usage")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = 10, password = AdminFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/ai/keys")).StatusCode);
    }
}
