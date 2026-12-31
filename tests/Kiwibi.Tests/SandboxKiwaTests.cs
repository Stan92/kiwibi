using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Ai;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Kiwa dans un espace d'essai : la clé de l'administration, confiée à Kiwibi, et les limites du bac à sable.</summary>
[Collection(nameof(CloudCollection))]
public class SandboxKiwaTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private HttpClient Internal(string secret = CloudFixture.InternalSecret)
    {
        var http = cloud.CreateClient();
        http.DefaultRequestHeaders.Add(PlatformEndpoints.Header, secret);
        return http;
    }

    private async Task<HttpClient> SpaceAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var account = await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.User!.Email == email).Select(m => m.AccountId).SingleAsync());
        await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().Where(a => a.Id == account)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Kind, AccountKind.Sandbox).SetProperty(a => a.ExpiresAt, DateTimeOffset.UtcNow.AddHours(24))));
        return user;
    }

    private Task<int> LimitAsync(int perSpace, int monthly) => cloud.QueryAsync(db => db.SandboxLimits
        .ExecuteUpdateAsync(s => s.SetProperty(l => l.QuestionsPerSpace, perSpace).SetProperty(l => l.MonthlyQuestions, monthly)));

    private static Task<HttpResponseMessage> AskAsync(HttpClient user) =>
        user.PostAsJsonAsync("/api/ai/questions", new QuestionRequest("Bonjour Kiwa", "Europe/Paris", null, null));

    [Fact]
    public async Task L_adresse_interne_ne_s_ouvre_qu_avec_le_secret()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await cloud.CreateClient().PutAsJsonAsync("/internal/platform/ai-keys/anthropic", new { key = "sk-x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Internal("mauvais-secret-mauvais-secret-mauvais").PutAsJsonAsync("/internal/platform/ai-keys/anthropic", new { key = "sk-x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Internal().PutAsJsonAsync("/internal/platform/ai-keys/inconnu", new { key = "sk-x" })).StatusCode);
    }

    [Fact]
    public async Task Kiwa_repond_dans_un_espace_avec_la_cle_confiee_jusqu_aux_limites_du_bac_a_sable()
    {
        var key = $"sk-plateforme-{Guid.NewGuid():N}";
        var space = await SpaceAsync();
        var before = await cloud.QueryAsync(db => db.SandboxLimits.AsNoTracking().SingleAsync());
        try
        {
            Assert.False((await space.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);
            Assert.Equal(HttpStatusCode.NoContent, (await Internal().PutAsJsonAsync("/internal/platform/ai-keys/anthropic", new { key })).StatusCode);
            // Gardée chiffrée, jamais en clair.
            var stored = await cloud.QueryAsync(db => db.PlatformAiKeys.AsNoTracking().SingleAsync());
            Assert.DoesNotContain(key, System.Text.Encoding.UTF8.GetString(stored.Content));
            Assert.True((await space.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);

            // Deux questions par espace.
            await LimitAsync(2, 100_000);
            cloud.Brain.Says(key, "Bonjour !");
            cloud.Brain.Says(key, "Re-bonjour !");
            for (var i = 0; i < 2; i++)
            {
                var answer = await AskAsync(space);
                Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
                await answer.Content.ReadAsStringAsync();
            }
            var refused = await AskAsync(space);
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Contains("toutes ses questions", await refused.Content.ReadAsStringAsync());

            // Le mois de tout le bac à sable : un autre espace, déjà au plafond.
            var other = await SpaceAsync();
            var month = await cloud.QueryAsync(db => db.SandboxUsage.AsNoTracking().Select(u => u.Questions).MaxAsync());
            await LimitAsync(200, month);
            refused = await AskAsync(other);
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Contains("mois prochain", await refused.Content.ReadAsStringAsync());

            // Zéro question par espace : Kiwa n'y est plus proposé.
            await LimitAsync(0, 100_000);
            Assert.False((await other.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);

            // Retirée par l'administration : plus rien.
            await LimitAsync(20, 100_000);
            Assert.Equal(HttpStatusCode.NoContent, (await Internal().DeleteAsync("/internal/platform/ai-keys/anthropic")).StatusCode);
            Assert.False((await other.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);
        }
        finally
        {
            await LimitAsync(before.QuestionsPerSpace, before.MonthlyQuestions);
            await Internal().DeleteAsync("/internal/platform/ai-keys/anthropic");
        }
    }
}
