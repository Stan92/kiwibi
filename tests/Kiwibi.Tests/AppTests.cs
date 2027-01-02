using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;
using Kiwibi.Application.Apps;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Security;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Kiwibi.Tests;

public class AppLinkRuleTests
{
    [Theory]
    [InlineData("https://claude.ai/retour", "https://claude.ai/retour", true)]
    [InlineData("https://claude.ai/retour", "https://claude.ai/retour/", false)]
    [InlineData("https://claude.ai/retour", "https://claude.ai:8443/retour", false)]
    [InlineData("https://claude.ai/retour", "https://claude.ai.exemple.net/retour", false)]
    [InlineData("https://claude.ai/retour", null, false)]
    [InlineData("http://localhost/callback", "http://localhost:3118/callback", true)]
    [InlineData("http://127.0.0.1/callback", "http://127.0.0.1:50123/callback", true)]
    [InlineData("http://localhost/callback", "http://localhost:3118/autre", false)]
    [InlineData("http://localhost/callback", "http://localhost:3118/callback?x=1", false)]
    [InlineData("http://localhost/callback", "http://localhost@exemple.net/callback", false)]
    [InlineData("http://localhost/callback", "http://localhost:3118\\@exemple.net/callback", false)]
    [InlineData("http://localhost/callback", "https://localhost:3118/callback", false)]
    public void Une_adresse_de_retour_est_celle_de_l_application_au_port_local_pres(string registered, string? asked, bool accepted) =>
        Assert.Equal(accepted, AppLinks.IsReturnAddress(registered, asked));

    [Fact]
    public void Seul_le_secret_de_depart_repond_a_son_empreinte()
    {
        // L'exemple de la norme (RFC 7636, annexe B).
        const string challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
        Assert.True(AppLinks.IsChallenge(challenge));
        Assert.True(AppLinks.Answers(challenge, "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        Assert.False(AppLinks.Answers(challenge, "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXX"));
        Assert.False(AppLinks.Answers(challenge, null));
        Assert.False(AppLinks.IsChallenge("trop-court"));
    }
}

/// <summary>Une application d'IA extérieure lit Kiwibi : ce qu'elle obtient, et tout ce qu'elle n'obtient pas.</summary>
[Collection(nameof(CloudCollection))]
public class AppTests(CloudFixture cloud)
{
    private const string ClaudeId = "https://claude.ai/oauth/mcp-oauth-client-metadata";
    private const string ClaudeReturn = "https://claude.ai/api/mcp/auth_callback";
    private const string CodeId = "https://claude.ai/oauth/claude-code-client-metadata";
    private const string Address = "https://kiwibi.example/mcp";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    private static readonly AppRequest Demand = new(ClaudeId, ClaudeReturn, "code", AppLinks.Challenge(Verifier), "S256", Address, "un état & des signes");

    private sealed record Tokens(string Access_token, string Refresh_token, string Token_type, int Expires_in);

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task AllowAsync(HttpClient boss, bool allowed = true) =>
        Assert.Equal(HttpStatusCode.NoContent, (await boss.PutAsJsonAsync("/api/apps", new AllowAppsRequest(allowed))).StatusCode);

    private static async Task<string> CodeAsync(HttpClient user, AppRequest? demand = null)
    {
        var back = await ReadAsync<AppReturn>(user.PostAsJsonAsync("/api/apps/answer", new AppAnswerRequest(demand ?? Demand, true)));
        return HttpUtility.ParseQueryString(new Uri(back.Url).Query)["code"]!;
    }

    private Task<HttpResponseMessage> TokenAsync(params (string Name, string Value)[] fields) =>
        cloud.CreateClient().PostAsync("/oauth/token", new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value))));

    private Task<HttpResponseMessage> ExchangeAsync(string code, string client = ClaudeId, string back = ClaudeReturn, string verifier = Verifier) => TokenAsync(
        ("grant_type", "authorization_code"), ("client_id", client), ("code", code), ("redirect_uri", back), ("code_verifier", verifier), ("resource", Address));

    private Task<HttpResponseMessage> RenewAsync(string token, string client = ClaudeId) =>
        TokenAsync(("grant_type", "refresh_token"), ("client_id", client), ("refresh_token", token));

    private async Task<Tokens> LinkAsync(HttpClient user) => await ReadAsync<Tokens>(ExchangeAsync(await CodeAsync(user)));

    private HttpClient With(string token)
    {
        var client = cloud.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task<McpClient> OpenAsync(string token) => await McpClient.CreateAsync(new HttpClientTransport(
        new HttpClientTransportOptions { Endpoint = new Uri(cloud.Server.BaseAddress, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, With(token)));

    private static async Task<HttpStatusCode> CallAsync(HttpClient app)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }), Headers = { { "Accept", "application/json, text/event-stream" } },
        };
        return (await app.SendAsync(request)).StatusCode;
    }

    private static string TextOf(CallToolResult result) => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(t => t.Text));

    private async Task<string> DeviceAsync(HttpClient user, string place, string name)
    {
        var home = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(place, null)));
        return (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, home.Id, null, null), Json))).DeviceId;
    }

    private async Task<HttpClient> MemberAsync(HttpClient boss, Guid place, string? email = null)
    {
        var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync("/api/users",
            new AddUserRequest("Membre", email ?? $"{Guid.NewGuid():N}@example.com", MemberRole.User, [place]), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return client;
    }

    [Fact]
    public async Task Une_application_reliee_lit_ce_que_voit_la_personne_et_rien_d_autre()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var stranger = await cloud.NewUserAsync();
        var mine = await DeviceAsync(user, "Salon", "Thermomètre");
        var closed = await DeviceAsync(user, "Chambre", "Fermé");
        var other = await DeviceAsync(stranger, "Ailleurs", "Étranger");
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == closed).ExecuteUpdateAsync(s => s.SetProperty(d => d.ForAssistant, false)));
        await AllowAsync(user);
        var tokens = await LinkAsync(user);

        await using var app = await OpenAsync(tokens.Access_token);
        var tools = await app.ListToolsAsync();
        // note_unanswered écrit : il n'est pas ouvert aux applications reliées.
        Assert.Equal(["count_alerts", "count_commands", "count_devices", "count_events", "count_faults", "count_sign_ins", "get_account", "get_ai_usage", "get_device", "get_notification_choices", "get_weather", "latest_by_place", "list_alerts", "list_data_accesses", "list_devices", "list_events", "list_faults", "list_house_modes", "list_photos",
            "list_places", "list_problems", "list_scenario_runs", "list_scenarios", "list_scenes", "list_schedules", "list_sessions", "list_setting_changes", "list_sign_ins", "list_users",
            "summarize_measure", "time_beyond"], tools.Select(t => t.Name).Order());
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations is { ReadOnlyHint: true, DestructiveHint: false } && t.ProtocolTool.Title is { Length: > 0 }));

        var list = TextOf(await app.CallToolAsync("list_devices"));
        Assert.Contains("Thermomètre", list);
        Assert.DoesNotContain("Fermé", list);
        Assert.DoesNotContain("Étranger", list);

        var seen = await app.CallToolAsync("get_device", new Dictionary<string, object?> { ["device"] = mine });
        Assert.NotEqual(true, seen.IsError);
        Assert.Contains($"https://kiwibi.example/devices/{mine}", TextOf(seen));
        foreach (var hidden in new[] { closed, other })
            Assert.True((await app.CallToolAsync("get_device", new Dictionary<string, object?> { ["device"] = hidden })).IsError);
        Assert.True((await app.CallToolAsync("propose_command")).IsError);

        var view = await ReadAsync<AppsView>(user.GetAsync("/api/apps"));
        Assert.Equal((Address, true, "Claude"), (view.Address, view.Allowed, Assert.Single(view.Apps).Name));
        Assert.Contains("Claude", cloud.Mails.LastTo(email)!.Subject);
        Assert.Empty((await ReadAsync<AppsView>(stranger.GetAsync("/api/apps"))).Apps);
        Assert.Single(await ReadAsync<JsonElement[]>(user.GetAsync("/api/me/sessions")));   // ce n'est pas un navigateur
    }

    [Fact]
    public async Task Le_jeton_d_une_application_n_ouvre_pas_l_ecran_et_l_inverse_non_plus()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);
        var tokens = await LinkAsync(user);

        Assert.Equal(HttpStatusCode.Unauthorized, (await With(tokens.Access_token).GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await With(tokens.Access_token).GetAsync("/api/devices")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(user));

        // Son jeton de renouvellement, glissé à la place du cookie d'un navigateur.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh") { Headers = { { "Cookie", $"kiwibi_refresh={tokens.Refresh_token}" } } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RenewAsync(tokens.Refresh_token, CodeId)).StatusCode);   // ni pour une autre application
        Assert.Equal(HttpStatusCode.OK, (await RenewAsync(tokens.Refresh_token)).StatusCode);
    }

    [Fact]
    public async Task Un_code_ne_sert_qu_une_fois_et_qu_a_celui_qui_l_a_demande()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);

        var used = await CodeAsync(user);
        Assert.Equal(HttpStatusCode.OK, (await ExchangeAsync(used)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(used)).StatusCode);

        var stolen = await CodeAsync(user);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(stolen, verifier: new string('x', 43))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(stolen)).StatusCode);   // un mauvais essai l'a brûlé
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(await CodeAsync(user), client: CodeId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(await CodeAsync(user), back: "https://exemple.net/")).StatusCode);

        var old = await CodeAsync(user);
        await cloud.QueryAsync(db => db.AppCodes.ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1))));
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(old)).StatusCode);

        var both = await CodeAsync(user);
        var answers = await Task.WhenAll(ExchangeAsync(both), ExchangeAsync(both));
        Assert.Single(answers, a => a.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Une_demande_douteuse_ne_renvoie_la_personne_nulle_part()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);

        Assert.Equal(new AppRequestView("Claude", "claude.ai", true), await ReadAsync<AppRequestView>(user.PostAsJsonAsync("/api/apps/request", Demand)));
        foreach (var demand in new[]
                 {
                     Demand with { ClientId = "https://exemple.net/fiche" }, Demand with { RedirectUri = "https://exemple.net/" },
                     Demand with { CodeChallenge = null }, Demand with { CodeChallengeMethod = "plain" }, Demand with { ResponseType = "token" },
                     Demand with { Resource = "https://exemple.net/mcp" }, Demand with { ClientId = CodeId }, new AppRequest(null, null, null, null, null, null, null),
                 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/apps/request", demand)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/apps/answer", new AppAnswerRequest(demand, true))).StatusCode);
        }

        var refused = new Uri((await ReadAsync<AppReturn>(user.PostAsJsonAsync("/api/apps/answer", new AppAnswerRequest(Demand, false)))).Url);
        var query = HttpUtility.ParseQueryString(refused.Query);
        Assert.Equal(("claude.ai", "access_denied", Demand.State, "https://kiwibi.example", null), (refused.Host, query["error"], query["state"], query["iss"], query["code"]));
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().PostAsJsonAsync("/api/apps/answer", new AppAnswerRequest(Demand, true))).StatusCode);
    }

    [Fact]
    public async Task Ferme_par_defaut_le_super_administrateur_ouvre_et_referme_pour_tout_le_compte()
    {
        var boss = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var hidden = await DeviceAsync(boss, "Atelier", "Hors de vue");
        var member = await MemberAsync(boss, place.Id);

        Assert.False((await ReadAsync<AppsView>(member.GetAsync("/api/apps"))).Allowed);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/apps/answer", new AppAnswerRequest(Demand, true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync("/api/apps", new AllowAppsRequest(true))).StatusCode);

        await AllowAsync(boss);
        var tokens = await LinkAsync(member);
        await using (var app = await OpenAsync(tokens.Access_token))
            Assert.True((await app.CallToolAsync("get_device", new Dictionary<string, object?> { ["device"] = hidden })).IsError);   // ses lieux, pas ceux du compte

        var pending = await CodeAsync(member);
        await AllowAsync(boss, false);
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(With(tokens.Access_token)));
        await AllowAsync(boss);
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(With(tokens.Access_token)));   // rouvrir ne la fait pas revenir
        Assert.Equal(HttpStatusCode.BadRequest, (await RenewAsync(tokens.Refresh_token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ExchangeAsync(pending)).StatusCode);
    }

    [Fact]
    public async Task Retirer_une_application_la_coupe_aussitot()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);
        var (kept, removed, gone) = (await LinkAsync(user), await LinkAsync(user), await LinkAsync(user));
        Assert.Equal(HttpStatusCode.OK, await CallAsync(With(removed.Access_token)));

        // La plus récente d'abord.
        var apps = (await ReadAsync<AppsView>(user.GetAsync("/api/apps"))).Apps;
        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync($"/api/me/sessions/{apps[1].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(With(removed.Access_token)));

        // L'application peut aussi rendre elle-même son accès.
        await cloud.CreateClient().PostAsync("/oauth/revoke", new FormUrlEncodedContent([KeyValuePair.Create("token", gone.Refresh_token)]));
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(With(gone.Access_token)));

        Assert.Equal(HttpStatusCode.OK, await CallAsync(With(kept.Access_token)));
        await user.PostAsJsonAsync("/api/me/password", new PasswordRequest(CloudFixture.Password, "Un-autre-mot-2-passe"));
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(With(kept.Access_token)));
    }

    [Fact]
    public async Task Un_jeton_de_renouvellement_qui_ressert_coupe_la_liaison()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);
        var first = await LinkAsync(user);
        var second = await ReadAsync<Tokens>(RenewAsync(first.Refresh_token));
        Assert.NotEqual(first.Refresh_token, second.Refresh_token);
        Assert.Equal(HttpStatusCode.OK, await CallAsync(With(second.Access_token)));

        // Les trente secondes laissées à deux demandes simultanées sont passées.
        await cloud.QueryAsync(db => db.RefreshTokens.Where(t => t.UsedAt != null && t.Session!.App != null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTimeOffset.UtcNow.AddMinutes(-5))));
        Assert.Equal(HttpStatusCode.BadRequest, (await RenewAsync(first.Refresh_token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(With(second.Access_token)));
    }

    [Fact]
    public async Task L_application_trouve_seule_ou_demander_un_acces()
    {
        var client = cloud.CreateClient();
        var refused = await client.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains("resource_metadata=\"https://kiwibi.example/.well-known/oauth-protected-resource/mcp\"", refused.Headers.WwwAuthenticate.ToString());

        var resource = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource/mcp");
        Assert.Equal(Address, resource.GetProperty("resource").GetString());
        var server = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-authorization-server");
        Assert.Equal(resource.GetProperty("authorization_servers")[0].GetString(), server.GetProperty("issuer").GetString());
        Assert.True(server.GetProperty("client_id_metadata_document_supported").GetBoolean());
        Assert.Equal("none", server.GetProperty("token_endpoint_auth_methods_supported")[0].GetString());
        Assert.Equal("S256", server.GetProperty("code_challenge_methods_supported")[0].GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/.well-known/openid-configuration")).StatusCode);
    }

    [Fact]
    public async Task Le_client_officiel_se_relie_a_partir_de_la_seule_adresse()
    {
        var user = await cloud.NewUserAsync();
        await DeviceAsync(user, "Salon", "Thermomètre");
        await AllowAsync(user);

        await using var app = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(Address), TransportMode = HttpTransportMode.StreamableHttp,
            OAuth = new ClientOAuthOptions
            {
                RedirectUri = new Uri(ClaudeReturn), ClientMetadataDocumentUri = new Uri(ClaudeId),
                // À la place du navigateur : la page reprend la demande telle que l'adresse la porte.
                AuthorizationCallbackHandler = async (context, _) =>
                {
                    Assert.Equal("https://kiwibi.example/authorize", context.AuthorizationUri.GetLeftPart(UriPartial.Path));
                    var asked = HttpUtility.ParseQueryString(context.AuthorizationUri.Query);
                    var back = await ReadAsync<AppReturn>(user.PostAsJsonAsync("/api/apps/answer", new AppAnswerRequest(new AppRequest(
                        asked["client_id"], asked["redirect_uri"], asked["response_type"], asked["code_challenge"], asked["code_challenge_method"],
                        asked["resource"], asked["state"]), true)));
                    var answer = HttpUtility.ParseQueryString(new Uri(back.Url).Query);
                    return new AuthorizationResult { Code = answer["code"], State = answer["state"], Iss = answer["iss"] };
                },
            },
        }, cloud.CreateClient()));

        Assert.Contains("Thermomètre", TextOf(await app.CallToolAsync("list_devices")));
        Assert.Single((await ReadAsync<AppsView>(user.GetAsync("/api/apps"))).Apps);
    }

    [Fact]
    public async Task Les_lectures_d_une_application_sont_limitees()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);
        var app = With((await LinkAsync(user)).Access_token);

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 61; i++) answers.Add(await CallAsync(app));
        Assert.All(answers[..60], a => Assert.Equal(HttpStatusCode.OK, a));
        Assert.Equal(HttpStatusCode.TooManyRequests, answers[60]);

        // Chacun sa limite : ni une autre personne ni une demande sans jeton n'en souffre.
        var other = await cloud.NewUserAsync();
        await AllowAsync(other);
        Assert.Equal(HttpStatusCode.OK, await CallAsync(With((await LinkAsync(other)).Access_token)));
        for (var i = 0; i < 61; i++) Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(cloud.CreateClient()));
    }

    [Fact]
    public async Task Aucun_jeton_ni_code_ne_finit_dans_les_journaux()
    {
        var user = await cloud.NewUserAsync();
        await AllowAsync(user);
        var code = await CodeAsync(user);
        var tokens = await ReadAsync<Tokens>(ExchangeAsync(code));
        await CallAsync(With(tokens.Access_token));

        Assert.DoesNotContain(cloud.Logs, l => l.Contains(code) || l.Contains(tokens.Access_token) || l.Contains(tokens.Refresh_token));
    }
}
