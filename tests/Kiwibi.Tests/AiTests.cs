using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class AiTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static int drawn;

    /// <summary>Les quatre derniers caractères se suivent : tirés au hasard, deux clés finissaient parfois pareil.</summary>
    private static string NewKey(string kind = "valide") => $"sk-{kind}-{Guid.NewGuid():N}{Interlocked.Increment(ref drawn):x4}";

    private static Task<HttpResponseMessage> SetAsync(HttpClient user, string provider, string key, string? password = CloudFixture.Password) =>
        user.PutAsJsonAsync($"/api/ai/keys/{provider}", new AiKeyRequest(key, password));

    private static async Task<bool> AvailableAsync(HttpClient user) =>
        (await user.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available;

    private async Task<HttpClient> MemberAsync(HttpClient boss, MemberRole role)
    {
        var place = (await (await boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!;
        var invitation = (await (await boss.PostAsJsonAsync("/api/users",
            new AddUserRequest("Membre", $"{Guid.NewGuid():N}@example.com", role, [place.Id]), Json)).Content.ReadFromJsonAsync<InvitationView>(Json))!;
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return client;
    }

    [Fact]
    public async Task Une_cle_ouvre_l_IA_a_tout_le_compte_et_a_lui_seul()
    {
        var boss = await cloud.NewUserAsync();
        var member = await MemberAsync(boss, MemberRole.User);
        var stranger = await cloud.NewUserAsync();
        Assert.False(await AvailableAsync(member));

        var key = NewKey();
        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(boss, "anthropic", key)).StatusCode);

        Assert.True(await AvailableAsync(boss));
        Assert.True(await AvailableAsync(member));
        Assert.False(await AvailableAsync(stranger));

        // Elle se reconnaît à ses derniers caractères, et ne ressort jamais.
        var listed = await boss.GetAsync("/api/ai/keys");
        var text = await listed.Content.ReadAsStringAsync();
        var view = Assert.Single(JsonSerializer.Deserialize<AiKeyView[]>(text, Json)!);
        Assert.Equal(("anthropic", key[^4..]), (view.Provider, view.Hint));
        Assert.DoesNotContain(key, text);
        Assert.Empty((await stranger.GetFromJsonAsync<AiKeyView[]>("/api/ai/keys", Json))!);

        // En base, elle est chiffrée ; et aucun journal ne la porte.
        var hint = key[^4..];
        // Les clés des autres essais sont dans la même base, et peuvent finir pareil : aucune ne doit la montrer.
        var stored = await cloud.QueryAsync(db => db.AiKeys.IgnoreQueryFilters().Where(k => k.Hint == hint).ToListAsync());
        Assert.NotEmpty(stored);
        Assert.All(stored, k => Assert.DoesNotContain(key, Encoding.Latin1.GetString(k.Content)));
        Assert.DoesNotContain(cloud.Logs, line => line.Contains(key));
    }

    [Fact]
    public async Task Seul_le_super_administrateur_gere_les_cles_et_son_mot_de_passe_est_redemande()
    {
        var boss = await cloud.NewUserAsync();
        var admin = await MemberAsync(boss, MemberRole.Administrator);

        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(admin, "openai", NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/ai/keys")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(boss, "openai", NewKey(), "Autre-mot-de-passe-9")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(boss, "autre", NewKey())).StatusCode);
        Assert.False(await AvailableAsync(boss));

        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(boss, "openai", NewKey())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.PostAsJsonAsync("/api/ai/keys/openai/remove", new ConfirmRequest(CloudFixture.Password))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await boss.PostAsJsonAsync("/api/ai/keys/openai/remove", new ConfirmRequest("Autre-mot-de-passe-9"))).StatusCode);
        Assert.True(await AvailableAsync(admin));

        Assert.Equal(HttpStatusCode.NoContent,
            (await boss.PostAsJsonAsync("/api/ai/keys/openai/remove", new ConfirmRequest(CloudFixture.Password))).StatusCode);
        Assert.False(await AvailableAsync(admin));
    }

    [Fact]
    public async Task Une_cle_refusee_ou_non_verifiee_n_est_pas_gardee_et_une_nouvelle_remplace_l_ancienne()
    {
        var boss = await cloud.NewUserAsync();

        foreach (var bad in new[] { NewKey("refusee"), NewKey("muette"), "trop-courte", NewKey() + " avec espace" })
            Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(boss, "openai", bad)).StatusCode);
        Assert.False(await AvailableAsync(boss));
        // Une clé mal formée n'est même pas présentée au service.
        Assert.DoesNotContain("trop-courte", cloud.AiKeys.Asked);

        var (first, second) = (NewKey(), NewKey());
        await SetAsync(boss, "openai", first);
        await SetAsync(boss, "anthropic", NewKey());
        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(boss, "openai", second)).StatusCode);

        var keys = (await boss.GetFromJsonAsync<AiKeyView[]>("/api/ai/keys", Json))!;
        Assert.Equal(["anthropic", "openai"], keys.Select(k => k.Provider));
        Assert.Equal(second[^4..], keys[1].Hint);
    }

    [Fact]
    public async Task Supprimer_le_compte_emporte_ses_cles()
    {
        var boss = await cloud.NewUserAsync();
        var key = NewKey();
        await SetAsync(boss, "anthropic", key);
        var hint = key[^4..];
        // Une clé d'un autre essai peut finir pareil : c'est le compte de celle-ci qui compte.
        var before = await cloud.QueryAsync(db => db.AiKeys.IgnoreQueryFilters().Where(k => k.Hint == hint).Select(k => k.AccountId).ToListAsync());

        Assert.Equal(HttpStatusCode.NoContent,
            (await boss.PostAsJsonAsync("/api/me/delete", new ConfirmRequest(CloudFixture.Password))).StatusCode);

        var after = await cloud.QueryAsync(db => db.AiKeys.IgnoreQueryFilters().Where(k => before.Contains(k.AccountId)).Select(k => k.AccountId).ToListAsync());
        Assert.Single(before.Except(after));
    }
}
