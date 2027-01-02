using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

public class OwnAiAddressTests
{
    [Theory]
    [InlineData("https://ia.example.com/v1", "https://ia.example.com/v1")]
    [InlineData("  https://ia.example.com/v1/ ", "https://ia.example.com/v1")]
    [InlineData("https://ia.example.com/v1/chat/completions", "https://ia.example.com/v1")]
    [InlineData("http://ia.example.com/v1", null)]
    [InlineData("https://192.168.1.10/v1", null)]
    [InlineData("https://localhost/v1", null)]
    [InlineData("https://ia.example.com/v1?cle=1", null)]
    [InlineData("https://nom:secret@ia.example.com/v1", null)]
    [InlineData("ia.example.com", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Une_adresse_publique_et_chiffree(string? typed, string? expected) => Assert.Equal(expected, OwnAi.Clean(typed, privateToo: false));

    [Theory]
    [InlineData("http://192.168.1.10:11434/v1", true)]
    [InlineData("http://localhost:11434", true)]
    [InlineData("ftp://192.168.1.10", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("http://nom:secret@192.168.1.10", false)]
    public void Chez_le_client_son_reseau_est_permis(string typed, bool accepted) => Assert.Equal(accepted, OwnAi.Clean(typed, privateToo: true) is not null);

    [Fact]
    public void V1_est_essaye_s_il_manque()
    {
        Assert.Equal(["https://ia.example.com", "https://ia.example.com/v1"], OwnAi.Candidates("https://ia.example.com"));
        Assert.Equal(["https://ia.example.com/v1"], OwnAi.Candidates("https://ia.example.com/v1"));
    }
}

/// <summary>Le vrai essai, devant un faux serveur.</summary>
public class OwnAiProbeTests
{
    private sealed class Server(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(stop);
            Seen.Add((request, body));
            return answer(request, body);
        }
    }

    private static OwnAiProbe Probe(Server server) => new(new AiClientsTests.OneClient(server));

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Stream(object delta, string reason)
    {
        var chunk = JsonSerializer.Serialize(new { id = "1", @object = "chat.completion.chunk", created = 1, model = "m", choices = new[] { new { index = 0, delta, finish_reason = reason } } });
        return new(HttpStatusCode.OK) { Content = new StringContent($"data: {chunk}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream") };
    }

    private static HttpResponseMessage Calls(string word) => Stream(new
    {
        role = "assistant",
        tool_calls = new[] { new { index = 0, id = "c1", type = "function", function = new { name = "give_word", arguments = JsonSerializer.Serialize(new { word }) } } },
    }, "tool_calls");

    private static string WordIn(string body) =>
        System.Text.RegularExpressions.Regex.Match(JsonNode.Parse(body)!["messages"]![0]!["content"]!.ToString(), "word is ([a-z]+)").Groups[1].Value;

    [Fact]
    public async Task Les_modeles_sont_lus_meme_si_v1_manque()
    {
        var server = new Server((r, _) => r.RequestUri!.AbsolutePath == "/v1/models"
            ? Json("""{"object":"list","data":[{"id":"granite4:3b"},{"id":"granite4:3b"},{"autre":1}]}""") : Json("<html>", HttpStatusCode.NotFound));
        var found = await Probe(server).ListAsync("https://ia.example.com", "cle", default);
        Assert.Equal(("https://ia.example.com/v1", (OwnAiProblem?)null), (found.Url, found.Problem));
        Assert.Equal(["granite4:3b"], found.Models);
        Assert.All(server.Seen, s => Assert.Equal("Bearer cle", s.Request.Headers.Authorization!.ToString()));
    }

    [Theory]
    [InlineData(401, "{}", OwnAiProblem.Key)]
    [InlineData(200, "<html>une page</html>", OwnAiProblem.Unknown)]
    [InlineData(200, "[]", OwnAiProblem.Unknown)]
    [InlineData(500, "{}", OwnAiProblem.Unknown)]
    public async Task Ce_qui_n_est_pas_une_IA_se_dit(int status, string body, OwnAiProblem expected) =>
        Assert.Equal(expected, (await Probe(new Server((_, _) => Json(body, (HttpStatusCode)status))).ListAsync("https://ia.example.com/v1", null, default)).Problem);

    [Fact]
    public async Task Un_modele_qui_appelle_l_outil_avec_le_bon_mot_convient()
    {
        var server = new Server((_, body) => Calls(WordIn(body)));
        Assert.Null(await Probe(server).TryAsync("https://ia.example.com/v1", null, "granite", default));

        var (request, sent) = Assert.Single(server.Seen);
        Assert.Equal("https://ia.example.com/v1/chat/completions", request.RequestUri!.ToString());
        // Seulement ce que tous ces serveurs connaissent, et aussi long que ce qu'enverra l'assistant.
        Assert.True(sent.Length > 80_000);
        var asked = JsonNode.Parse(sent)!.AsObject();
        Assert.Equal(2000, (int)asked["max_tokens"]!);
        Assert.False(asked.ContainsKey("max_completion_tokens"));
        Assert.False(asked.ContainsKey("reasoning_effort"));
        Assert.False(asked.ContainsKey("store"));
    }

    [Fact]
    public async Task Les_defauts_d_un_modele_sont_reconnus()
    {
        Task<OwnAiProblem?> With(Func<HttpRequestMessage, string, HttpResponseMessage> answer) =>
            Probe(new Server(answer)).TryAsync("https://ia.example.com/v1", null, "modele", default);
        Assert.Equal(OwnAiProblem.Memory, await With((_, _) => Calls("température")));
        Assert.Equal(OwnAiProblem.Memory, await With((_, _) => Stream(new { role = "assistant", content = "Il n'y a pas de mot." }, "stop")));
        Assert.Equal(OwnAiProblem.Tools, await With((_, body) => Stream(new { role = "assistant", content = $"C'est {WordIn(body)}." }, "stop")));
        Assert.Equal(OwnAiProblem.Rejected, await With((_, _) => Json("""{"error":{"message":"too long"}}""", HttpStatusCode.BadRequest)));
        Assert.Equal(OwnAiProblem.Model, await With((_, _) => Json("""{"error":{"message":"not found"}}""", HttpStatusCode.NotFound)));
        Assert.Equal(OwnAiProblem.Key, await With((_, _) => Json("""{"error":{"message":"no"}}""", HttpStatusCode.Unauthorized)));
        Assert.Equal(OwnAiProblem.Unreachable, await With((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "non")));
    }
}

public partial class AssistantTests
{
    private static string NewServer() => $"https://ia-{Guid.NewGuid():N}.example.com/v1";

    private static Task<HttpResponseMessage> SetOwnAsync(HttpClient user, string url, string? key = "", string model = "granite", string password = CloudFixture.Password) =>
        user.PutAsJsonAsync("/api/ai/own", new OwnAiRequest(url, key, model, password));

    private static async Task<OwnAiView?> OwnAsync(HttpClient user) => (await user.GetFromJsonAsync<OwnAiSettingsView>("/api/ai/own", Json))!.Own;

    [Fact]
    public async Task L_IA_du_compte_repond_seule_et_chacun_sait_ou_vont_ses_questions()
    {
        var (user, claude, openAi) = await OpenAsync(openAi: true);
        var url = NewServer();
        Assert.Equal(HttpStatusCode.NoContent, (await SetOwnAsync(user, url, "sa-cle")).StatusCode);

        cloud.Brain.Says(url, "Bonjour.");
        var lines = await AskAsync(user, "Bonjour ?");
        Assert.Equal("own", lines[^1].Provider);
        Assert.Equal("sa-cle", cloud.Brain.OwnKeys[url]);
        Assert.Equal(AiProvider.Own, Assert.Single(cloud.Brain.AskedWith(url)).Provider);
        var status = (await user.GetFromJsonAsync<AiStatus>("/api/ai", Json))!;
        Assert.Equal((true, new Uri(url).Host), (status.Available, status.OwnHost));

        // En panne : rien ne part ailleurs, même avec deux autres clés valables.
        cloud.Brain.Fails(url, new HttpRequestException(HttpRequestError.ConnectionError, "injoignable"));
        Assert.Equal("error", (await AskAsync(user, "Et maintenant ?"))[^1].Type);
        Assert.Empty(cloud.Brain.AskedWith(claude));
        Assert.Empty(cloud.Brain.AskedWith(openAi));
    }

    [Fact]
    public async Task Une_cle_refusee_par_l_IA_du_compte_ferme_l_assistant_sans_ouvrir_les_autres()
    {
        var (user, claude, _) = await OpenAsync();
        var url = NewServer();
        Assert.Equal(HttpStatusCode.NoContent, (await SetOwnAsync(user, url, "sa-cle")).StatusCode);
        cloud.Brain.Fails(url, new HttpRequestException("non", null, HttpStatusCode.Unauthorized));
        await AskAsync(user, "Bonjour ?");

        Assert.NotNull((await OwnAsync(user))!.RefusedAt);
        Assert.False((await user.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(user, "Encore ?")).StatusCode);
        Assert.Empty(cloud.Brain.AskedWith(claude));

        // Retirée, les clés du compte servent de nouveau.
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync("/api/ai/own/remove", new { CloudFixture.Password })).StatusCode);
        cloud.Brain.Says(claude, "Bonjour.");
        Assert.Equal("anthropic", (await AskAsync(user, "Bonjour ?"))[^1].Provider);
    }

    [Fact]
    public async Task Une_IA_qui_ne_convient_pas_n_est_pas_gardee()
    {
        var user = await cloud.NewUserAsync();
        foreach (var refused in new[]
        {
            await SetOwnAsync(user, "https://192.168.1.10/v1"), await SetOwnAsync(user, "http://ia.example.com/v1"),
            await SetOwnAsync(user, NewServer(), model: "petit"), await SetOwnAsync(user, NewServer(), model: " "),
            await SetOwnAsync(user, NewServer(), "refusee"), await SetOwnAsync(user, NewServer(), "avec espace"),
            await SetOwnAsync(user, NewServer(), password: "Pas-le-bon-1"),
        }) Assert.False(refused.IsSuccessStatusCode);
        Assert.Null(await OwnAsync(user));
    }

    [Fact]
    public async Task La_cle_gardee_ne_part_jamais_vers_une_autre_adresse()
    {
        var user = await cloud.NewUserAsync();
        var (url, other, secret) = (NewServer(), NewServer(), $"cle-{Guid.NewGuid():N}");
        await SetOwnAsync(user, url, secret);
        var own = (await OwnAsync(user))!;
        Assert.Equal((url, "granite", true), (own.Url, own.Model, own.HasKey));
        Assert.DoesNotContain(secret, await user.GetStringAsync("/api/ai/own"));

        // Sans la redonner : gardée pour la même adresse, oubliée pour une autre.
        Assert.Equal(HttpStatusCode.NoContent, (await SetOwnAsync(user, url, null, "autre")).StatusCode);
        Assert.True((await OwnAsync(user))!.HasKey);
        var found = await user.PostAsJsonAsync("/api/ai/own/models", new OwnAiRequest(other, null));
        Assert.Equal(["granite", "petit"], (await found.Content.ReadFromJsonAsync<FoundModels>(Json))!.Models);
        Assert.Equal(HttpStatusCode.NoContent, (await SetOwnAsync(user, other, null)).StatusCode);
        Assert.False((await OwnAsync(user))!.HasKey);
        Assert.DoesNotContain(cloud.OwnAis.Asked, a => a.Url == other && a.Key is not null);

        var stored = await cloud.QueryAsync(db => db.AccountAis.IgnoreQueryFilters().Where(a => a.Url == other).SingleAsync());
        Assert.Null(stored.Key);
    }

    [Fact]
    public async Task Seul_le_super_administrateur_choisit_l_IA_du_compte()
    {
        var boss = await cloud.NewUserAsync();
        var stranger = await cloud.NewUserAsync();
        await SetOwnAsync(boss, NewServer());
        Assert.Null(await OwnAsync(stranger));
        var place = (await (await boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<Kiwibi.Application.Places.PlaceView>(Json))!;
        var invitation = (await (await boss.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", $"{Guid.NewGuid():N}@example.com",
            Kiwibi.Application.Domain.MemberRole.Administrator, [place.Id]), Json)).Content.ReadFromJsonAsync<Kiwibi.Application.Users.InvitationView>(Json))!;
        var member = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(member, await member.PostAsJsonAsync("/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/ai/own")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetOwnAsync(member, NewServer())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/ai/own/models", new OwnAiRequest(NewServer(), null))).StatusCode);
    }
}
