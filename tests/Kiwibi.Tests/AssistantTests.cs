using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.Extensions.AI;

namespace Kiwibi.Tests;

/// <summary>À la place des services d'IA : chaque clé a son scénario, joué un appel après l'autre. Aucun n'est interrogé.</summary>
public sealed class Brain : IAiClients
{
    public sealed record Asked(AiProvider Provider, string Model, List<ChatMessage> Messages, ChatOptions Options)
    {
        /// <summary>Tout ce qui partirait chez le service, consignes à part.</summary>
        public string Text => string.Join('\n', Messages.SelectMany(m => m.Contents).Select(c => c switch
        {
            TextContent text => text.Text,
            FunctionResultContent result => result.Result?.ToString(),
            _ => "",
        }));
    }

    private readonly ConcurrentDictionary<string, ConcurrentQueue<Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>>> _plans = [];
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Asked>> _asked = [];

    public void Says(string key, params string[] pieces) => Plan(key, _ => Send([.. pieces.Select(p => new ChatResponseUpdate(ChatRole.Assistant, p))]));

    public void Reads(string key, params (string Tool, string Arguments)[] calls) => Plan(key, _ => Send(
    [
        new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent("secret du service")]),
        new ChatResponseUpdate(ChatRole.Assistant,
        [
            .. calls.Select(c => (AIContent)new FunctionCallContent(
                $"call-{Guid.NewGuid():N}", c.Tool, JsonSerializer.Deserialize<Dictionary<string, object?>>(c.Arguments))),
        ]),
    ]));

    public void Fails(string key, Exception error, params string[] before) => Plan(key, _ => Break(error, before));

    public List<Asked> AskedWith(string key) => [.. _asked.GetValueOrDefault(key) ?? []];

    private void Plan(string key, Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> step) =>
        _plans.GetOrAdd(key, _ => []).Enqueue(step);

    private static async IAsyncEnumerable<ChatResponseUpdate> Send(ChatResponseUpdate[] updates)
    {
        await Task.Yield();
        foreach (var update in updates) yield return update;
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 })]);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Break(Exception error, string[] before)
    {
        await Task.Yield();
        foreach (var piece in before) yield return new ChatResponseUpdate(ChatRole.Assistant, piece);
        throw error;
    }

    public IChatClient Open(AiProvider provider, string key, string model) => new Client(this, provider, key, model);

    /// <summary>L'IA d'un compte : son adresse choisit le scénario, et sa clé se lit dans <see cref="OwnKeys"/>.</summary>
    public IChatClient OpenOwn(string url, string? key, string model)
    {
        OwnKeys[url] = key;
        return new Client(this, AiProvider.Own, url, model);
    }

    public ConcurrentDictionary<string, string?> OwnKeys { get; } = [];

    private sealed class Client(Brain brain, AiProvider provider, string key, string model) : IChatClient
    {
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            brain._asked.GetOrAdd(key, _ => []).Enqueue(new Asked(
                provider, model, [.. messages.Select(m => new ChatMessage(m.Role, [.. m.Contents]))], options!));
            if (!brain._plans.TryGetValue(key, out var steps) || !steps.TryDequeue(out var step)) throw new InvalidOperationException("Appel non prévu.");
            await foreach (var update in step(cancellationToken)) yield return update;
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}

[Collection(nameof(CloudCollection))]
public partial class AssistantTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record Line(
        string Type, string? Tool = null, string? Text = null, string? Message = null,
        Guid? Conversation = null, string? Title = null, string? Provider = null, AiSource[]? Sources = null, ProposalView[]? Proposals = null,
        AiOutputView[]? Outputs = null);

    /// <summary>Un compte dont les services d'IA suivent les scénarios de <see cref="CloudFixture.Brain"/>.</summary>
    private async Task<(HttpClient User, string Claude, string OpenAi)> OpenAsync(bool claude = true, bool openAi = false)
    {
        var user = await cloud.NewUserAsync();
        var (first, second) = ($"sk-claude-{Guid.NewGuid():N}", $"sk-openai-{Guid.NewGuid():N}");
        if (claude) await KeyAsync(user, "anthropic", first);
        if (openAi) await KeyAsync(user, "openai", second);
        return (user, first, second);
    }

    private static async Task KeyAsync(HttpClient user, string provider, string key) => Assert.Equal(HttpStatusCode.NoContent,
        (await user.PutAsJsonAsync($"/api/ai/keys/{provider}", new AiKeyRequest(key, CloudFixture.Password))).StatusCode);

    private static Task<HttpResponseMessage> SendAsync(HttpClient user, string? question, Guid? conversation = null, string? device = null, string zone = "Europe/Paris") =>
        user.PostAsJsonAsync("/api/ai/questions", new QuestionRequest(question, zone, conversation, device));

    private static async Task<List<Line>> AskAsync(HttpClient user, string question, Guid? conversation = null, string? device = null, string zone = "Europe/Paris")
    {
        var response = await SendAsync(user, question, conversation, device, zone);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<Line>(l, Json)!)];
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<(Guid Place, string Device)> DeviceAsync(HttpClient user, string place, string name)
    {
        var id = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(place, null)))).Id;
        return (id, (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, id, null)))).DeviceId);
    }

    [Fact]
    public async Task Chacun_choisit_d_etre_tutoye_ou_vouvoye()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, _) = await DeviceAsync(boss, "Serre", "Sonde");
        var member = await MemberAsync(boss, MemberRole.User, place);
        async Task<string> InstructionsAsync(HttpClient user)
        {
            cloud.Brain.Says(key, "Bonjour.");
            await AskAsync(user, "Bonjour");
            return cloud.Brain.AskedWith(key)[^1].Options.Instructions!;
        }

        Assert.Contains("en vouvoyant", await InstructionsAsync(member));
        Assert.True((await member.PutAsJsonAsync("/api/ai/choices", new SetAssistantChoices(true))).IsSuccessStatusCode);
        Assert.True((await member.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Informal);
        Assert.Contains("en tutoyant", await InstructionsAsync(member));
        // Pour cette personne seulement.
        Assert.False((await boss.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Informal);
        Assert.Contains("en vouvoyant", await InstructionsAsync(boss));
    }

    private async Task<HttpClient> MemberAsync(HttpClient boss, MemberRole role, Guid place)
    {
        var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync("/api/users",
            new AddUserRequest("Membre", $"{Guid.NewGuid():N}@example.com", role, [place]), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return client;
    }

    private Task MeasureAsync(string device, DateTimeOffset at, double value) => cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "Measurements" ("AccountId", "DeviceId", "Metric", "At", "Value", "MessageId", "ReceivedAt")
        SELECT "AccountId", "Id", 'temperature', {at}, {value}, gen_random_uuid()::text, {at} FROM "Devices" WHERE "Id" = {device}
        """));

    private static DateTimeOffset Yesterday => new(DateTime.UtcNow.Date.AddHours(-12), TimeSpan.Zero);

    [Fact]
    public async Task Les_membres_ne_sont_donnes_a_l_ia_que_par_leur_pseudonyme()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, _) = await DeviceAsync(boss, "Serre", "Sonde");
        var email = $"camille.{Guid.NewGuid():N}@example.com";
        await ReadAsync<InvitationView>(boss.PostAsJsonAsync("/api/users", new AddUserRequest("Camille Martin", email, MemberRole.User, [place]), Json));
        string pseudonym;
        await using (var scope = cloud.Services.CreateAsyncScope())
            pseudonym = await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Users.Where(u => u.Email == email).Select(u => u.Pseudonym).SingleAsync();
        Assert.Matches("^P-[ACDEFGHJKMNPQRTUVWXY34679]{6}$", pseudonym);

        // L'IA cherche la personne par son pseudonyme, puis le recopie en deux morceaux.
        cloud.Brain.Reads(key, ("list_users", $$"""{"search":"{{pseudonym.ToLowerInvariant()}}"}"""));
        cloud.Brain.Says(key, "Oui, [", pseudonym[..4], pseudonym[4..], "] est membre.");
        var lines = await AskAsync(boss, $"Camille est-elle membre ? Son adresse : {email}, et aussi inconnu@example.org.");

        Assert.Equal("Oui, Camille Martin est membre.", string.Concat(lines.Where(l => l.Type == "text").Select(l => l.Text)));
        var asked = cloud.Brain.AskedWith(key);
        Assert.All(asked, a =>
        {
            Assert.DoesNotContain("Camille", a.Text);
            Assert.DoesNotContain(email, a.Text);
            Assert.DoesNotContain("inconnu@example.org", a.Text);
        });
        Assert.Contains(pseudonym, asked[0].Text);
        Assert.Contains("[adresse e-mail]", asked[0].Text);
        // La recherche a trouvé la personne : sa ligne revient avec son pseudonyme.
        Assert.Contains($$"""{"name":"{{pseudonym}}","role":""", asked[1].Text);
        Assert.Contains("pseudonyme", asked[0].Options.Instructions);

        // L'historique garde les noms.
        var conversation = lines[^1].Conversation!.Value;
        var messages = await boss.GetFromJsonAsync<List<ConversationMessageView>>($"/api/ai/conversations/{conversation}", Json);
        Assert.Equal("Oui, Camille Martin est membre.", messages![^1].Text);

        // Relu depuis la base quand le fil n'est plus en mémoire : l'IA le reçoit de nouveau sans les noms.
        await new ConversationThreads(cloud.Cache, NullLogger<ConversationThreads>.Instance).ForgetAsync(conversation, CancellationToken.None);
        cloud.Brain.Says(key, "D'accord.");
        await AskAsync(boss, "Merci", conversation);
        var again = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains($"Oui, {pseudonym} est membre.", again);
        Assert.DoesNotContain("Camille", again);
    }

    [Fact]
    public async Task Une_question_lit_les_mesures_repond_a_mesure_et_se_retrouve_dans_l_historique()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde du fond");
        // Toutes les cinq minutes, puis deux heures de silence.
        foreach (var (minute, value) in new[] { (0, 10.0), (5, 20), (10, 30), (15, 30), (135, 10) })
            await MeasureAsync(device, Yesterday.AddMinutes(minute), value);
        cloud.Brain.Reads(key, ("list_devices", "{}"));
        cloud.Brain.Reads(key,
            ("summarize_measure", $$"""{"device":"{{device}}","measure":"temperature","period":"yesterday"}"""),
            ("time_beyond", $$"""{"device":"{{device}}","measure":"temperature","side":"above","threshold":25,"period":"yesterday"}"""));
        cloud.Brain.Says(key, "Hier, 30 °C ", "au plus.");

        var lines = await AskAsync(user, "Quel a été le pic hier ?", device: device, zone: "UTC");

        Assert.Equal(["reading", "reading", "reading", "text", "text", "done"], lines.Select(l => l.Type));
        Assert.Equal(["list_devices", "summarize_measure", "time_beyond"], lines.Where(l => l.Type == "reading").Select(l => l.Tool));
        var done = lines[^1];
        Assert.Equal(("anthropic", "Quel a été le pic hier ?"), (done.Provider, done.Title));
        // Une seule preuve, même lue deux fois, et une courbe assez longue pour montrer hier.
        var source = Assert.Single(done.Sources!);
        Assert.Equal((AiSourceKind.Measure, device, "temperature"), (source.Kind, source.DeviceId, source.Metric));
        // Hier a commencé il y a 24 à 48 heures : juste après minuit, une courbe de 24 heures suffit (à six minutes près).
        var age = (DateTimeOffset.UtcNow - new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-1), TimeSpan.Zero)).TotalHours - 0.1;
        Assert.Equal(age <= 24 ? 24 : 168, source.Hours);

        var asked = cloud.Brain.AskedWith(key);
        Assert.Equal(3, asked.Count);
        Assert.Contains("Sonde du fond", asked[0].Text);
        Assert.Contains(device, asked[0].Text);
        Assert.Contains("Serre", asked[1].Text);
        Assert.All(asked, a => Assert.Equal(ChatToolMode.Auto, a.Options.ToolMode));
        var schema = asked[0].Options.Tools!.OfType<AIFunction>().Single(t => t.Name == "time_beyond").JsonSchema.GetRawText();
        Assert.Contains("\"yesterday\"", schema);
        Assert.Contains("\"last_24_hours\"", schema);
        Assert.Contains("\"above\"", schema);
        // Le raisonnement du service lui revient tel quel.
        Assert.Contains(asked[2].Messages.SelectMany(m => m.Contents), c => c is TextReasoningContent { Text: "secret du service" });
        // Les nombres sont faits par Kiwibi. Une valeur ne dure pas au-delà de trois fois le rythme de la carte.
        var read = asked[2].Text;
        Assert.Contains("\"min\":10", read);
        Assert.Contains("\"max\":30", read);
        Assert.Contains("\"average\":20", read);
        Assert.Contains("\"duration\":\"20 min\"", read);
        Assert.Contains("\"measuredTime\":\"45 min\"", read);
        Assert.Contains("\"longestSilence\":\"2 h 00 min\"", read);
        Assert.Contains($"\"maxAt\":\"{Yesterday.AddMinutes(10):yyyy-MM-dd HH:mm}\"", read);

        var listed = Assert.Single((await user.GetFromJsonAsync<Page<ConversationView>>("/api/ai/conversations", Json))!.Items);
        Assert.Equal(done.Conversation, listed.Id);
        var messages = (await user.GetFromJsonAsync<ConversationMessageView[]>($"/api/ai/conversations/{listed.Id}", Json))!;
        Assert.Equal(["Quel a été le pic hier ?", "Hier, 30 °C au plus."], messages.Select(m => m.Text));
        Assert.Equal([null, "anthropic"], messages.Select(m => m.Provider));
        Assert.Equal(done.Sources, messages[1].Sources);

        var usage = (await user.GetFromJsonAsync<AiUsageView>("/api/ai/usage", Json))!;
        Assert.Equal((3, 2000), (usage.Calls, usage.Limit));
        Assert.Equal(new AiProviderUsage("anthropic", 3, 300, 30), Assert.Single(usage.Providers));
        // Ni la question, ni la réponse, ni la clé dans les journaux.
        Assert.DoesNotContain(cloud.Logs, l => l.Contains("pic hier") || l.Contains("au plus.") || l.Contains(key));
    }

    [Fact]
    public async Task La_suite_se_souvient_des_lectures_et_reprend_avec_le_texte_si_le_fil_est_perdu()
    {
        var (user, key, _) = await OpenAsync();
        await DeviceAsync(user, "Cave", "Humidité du mur");
        cloud.Brain.Reads(key, ("list_devices", "{}"));
        cloud.Brain.Says(key, "Un appareil.");
        var first = (await AskAsync(user, "Combien d'appareils ?"))[^1].Conversation;

        cloud.Brain.Says(key, "Il est hors ligne.");
        Assert.Equal(first, (await AskAsync(user, "Et son état ?", first))[^1].Conversation);
        var second = cloud.Brain.AskedWith(key)[^1];
        Assert.Contains("Humidité du mur", second.Text);   // déjà lu : pas besoin d'y retourner
        Assert.DoesNotContain(second.Messages.SelectMany(m => m.Contents), c => c is TextReasoningContent);
        Assert.Equal(ChatRole.User, second.Messages[0].Role);

        // Redis vidé, ou une heure passée.
        await new ConversationThreads(cloud.Cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<ConversationThreads>.Instance)
            .ForgetAsync(first!.Value, default);
        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "Sûr ?", first);
        var third = cloud.Brain.AskedWith(key)[^1];
        Assert.DoesNotContain("Humidité du mur", third.Text);
        Assert.Contains("Un appareil.", third.Text);
        Assert.Equal(6, (await user.GetFromJsonAsync<ConversationMessageView[]>($"/api/ai/conversations/{first}", Json))!.Length);
    }

    [Fact]
    public async Task Une_conversation_n_est_visible_que_de_son_auteur_et_part_avec_lui()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, _) = await DeviceAsync(boss, "Bureau", "Lampe");
        var member = await MemberAsync(boss, MemberRole.User, place);
        cloud.Brain.Says(key, "Réponse privée.");
        var id = (await AskAsync(member, "Question privée"))[^1].Conversation;

        Assert.Empty((await boss.GetFromJsonAsync<Page<ConversationView>>("/api/ai/conversations", Json))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await boss.GetAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await boss.DeleteAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(boss, "Et alors ?", id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/ai/usage")).StatusCode);

        var export = await member.PostAsJsonAsync("/api/me/export", new ConfirmRequest(CloudFixture.Password));
        using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await export.Content.ReadAsByteArrayAsync())))
        using (var reader = new StreamReader(zip.GetEntry("assistant.json")!.Open()))
            Assert.Contains("Réponse privée.", await reader.ReadToEndAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsJsonAsync("/api/me/delete", new ConfirmRequest(CloudFixture.Password))).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.AiMessages.IgnoreQueryFilters().AnyAsync(m => m.ConversationId == id)));
        // Ce qu'il a consommé compte toujours, sans dire que c'était lui.
        Assert.Equal(1, (await boss.GetFromJsonAsync<AiUsageView>("/api/ai/usage", Json))!.Calls);
    }

    [Fact]
    public async Task Une_conversation_s_efface()
    {
        var (user, key, _) = await OpenAsync();
        cloud.Brain.Says(key, "Bonjour.");
        var id = (await AskAsync(user, "Bonjour"))[^1].Conversation;

        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync($"/api/ai/conversations/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.AiMessages.IgnoreQueryFilters().AnyAsync(m => m.ConversationId == id)));
    }

    [Fact]
    public async Task L_assistant_ne_lit_que_les_lieux_de_la_personne()
    {
        var (boss, key, _) = await OpenAsync();
        var (mine, _) = await DeviceAsync(boss, "Atelier", "Établi");
        var (_, hidden) = await DeviceAsync(boss, "Chambre", "Réveil caché");
        await MeasureAsync(hidden, Yesterday, 21);
        var member = await MemberAsync(boss, MemberRole.User, mine);
        cloud.Brain.Reads(key, ("list_devices", "{}"), ("get_device", $$"""{"device":"{{hidden}}"}"""),
            ("summarize_measure", $$"""{"device":"{{hidden}}","measure":"temperature","period":"last_7_days"}"""),
            ("list_events", $$"""{"device":"{{hidden}}","period":"today"}"""), ("list_problems", "{}"));
        cloud.Brain.Says(key, "Voilà.");

        var lines = await AskAsync(member, "Que vois-tu ?", device: hidden);

        var sent = string.Join('\n', cloud.Brain.AskedWith(key).Select(a => a.Text));
        Assert.Contains("Établi", sent);
        Assert.DoesNotContain("caché", sent);
        Assert.DoesNotContain("Chambre", sent);
        Assert.Equal(3, sent.Split("n'y a pas accès").Length - 1);
        Assert.DoesNotContain(lines[^1].Sources!, s => s.DeviceId == hidden);
    }

    [Fact]
    public async Task Les_lectures_disent_l_etat_les_evenements_et_les_problemes()
    {
        var (user, key, _) = await OpenAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Garage", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Porte", place, null)));
        await using (var card = cloud.Connectable(access))
        {
            await card.ConnectAsync();
            await card.MeasureAsync(new() { ["temperature"] = 21.456 });
            await CloudFixture.UntilAsync(() => cloud.QueryAsync(db =>
                db.Measurements.IgnoreQueryFilters().AnyAsync(m => m.DeviceId == access.DeviceId)), "la mesure");
        }
        await CloudFixture.UntilAsync(async () =>
            !(await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Online, "le passage hors ligne");
        cloud.Brain.Reads(key, ("get_device", $$"""{"device":"{{access.DeviceId}}"}"""),
            ("list_events", """{"period":"last_24_hours","kind":"connection"}"""), ("list_problems", "{}"));
        cloud.Brain.Says(key, "Hors ligne.");

        var lines = await AskAsync(user, "Comment va la porte ?");

        var read = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains("\"online\":false", read);
        Assert.Contains("21.5", read);   // arrondi comme à l'écran
        Assert.Contains("\"what\":\"En ligne\"", read);
        Assert.Contains("\"what\":\"Hors ligne\"", read);
        Assert.Contains("\"total\":2", read);
        Assert.Contains("\"offline\":[{", read);
        Assert.Equal([AiSourceKind.Device, AiSourceKind.Events, AiSourceKind.Alerts], lines[^1].Sources!.Select(s => s.Kind));
    }

    [Fact]
    public async Task Une_lecture_mal_demandee_dit_pourquoi_et_la_reponse_continue()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await DeviceAsync(user, "Serre", "Sonde");
        cloud.Brain.Reads(key, ("effacer_tout", "{}"),
            ("list_events", """{"period":"demain"}"""), ("list_events", "{}"),
            ("list_events", """{"period":"custom","from":"2026-12-19","to":"hier"}"""),
            ("summarize_measure", $$"""{"device":"{{device}}","measure":"temperature","period":"today"}"""));
        cloud.Brain.Says(key, "Rien trouvé.");

        Assert.Equal("done", (await AskAsync(user, "Test"))[^1].Type);

        var results = cloud.Brain.AskedWith(key)[^1].Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
            .Select(r => r.Result!.ToString()!).ToList();
        Assert.Equal(5, results.Count);
        Assert.All(results, r => Assert.StartsWith("""{"error":""", r));
        Assert.Contains("Aucune mesure", results[4]);
    }

    [Fact]
    public async Task Un_refus_net_passe_a_l_autre_service_et_une_cle_morte_ne_sert_plus()
    {
        var (user, claude, openAi) = await OpenAsync(openAi: true);
        cloud.Brain.Reads(claude, ("list_devices", "{}"));
        cloud.Brain.Fails(claude, new HttpRequestException("sk-claude", null, HttpStatusCode.Unauthorized));
        cloud.Brain.Says(openAi, "Aucun appareil.");

        var done = (await AskAsync(user, "Combien d'appareils ?"))[^1];

        Assert.Equal("openai", done.Provider);
        var taken = Assert.Single(cloud.Brain.AskedWith(openAi));
        Assert.Equal("gpt-6-luna", taken.Model);
        Assert.Contains("\"total\":0", taken.Text);   // la lecture déjà faite n'est pas refaite
        Assert.DoesNotContain(taken.Messages.SelectMany(m => m.Contents), c => c is TextReasoningContent);

        // Le refus n'a rien coûté ; la clé est signalée, et n'est plus présentée.
        Assert.Equal(2, (await user.GetFromJsonAsync<AiUsageView>("/api/ai/usage", Json))!.Calls);
        var keys = (await user.GetFromJsonAsync<AiKeyView[]>("/api/ai/keys", Json))!;
        Assert.Equal([true, false], keys.OrderBy(k => k.Provider).Select(k => k.RefusedAt is not null));
        cloud.Brain.Says(openAi, "Toujours aucun.");
        await AskAsync(user, "Et maintenant ?");
        Assert.Equal(2, cloud.Brain.AskedWith(claude).Count);

        // Une nouvelle clé la remet en service.
        var fresh = $"sk-claude-{Guid.NewGuid():N}";
        await KeyAsync(user, "anthropic", fresh);
        cloud.Brain.Says(fresh, "Me revoilà.");
        Assert.Equal("anthropic", (await AskAsync(user, "Encore ?"))[^1].Provider);
    }

    [Fact]
    public async Task Une_seule_cle_morte_ferme_l_assistant()
    {
        var (user, key, _) = await OpenAsync();
        cloud.Brain.Fails(key, new HttpRequestException("refus", null, HttpStatusCode.Unauthorized));

        Assert.Equal("error", (await AskAsync(user, "Bonjour"))[^1].Type);
        Assert.False((await user.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(user, "Bonjour")).StatusCode);
    }

    [Theory]
    [InlineData(true)]    // coupé en pleine réponse
    [InlineData(false)]   // sans nouvelles : la demande est peut-être en cours
    public async Task Un_resultat_incertain_ne_passe_pas_a_l_autre_service(bool started)
    {
        var (user, claude, openAi) = await OpenAsync(openAi: true);
        if (started) cloud.Brain.Fails(claude, new HttpRequestException("coupure", null, HttpStatusCode.InternalServerError), "Il fait ");
        else cloud.Brain.Fails(claude, new TaskCanceledException());

        var last = (await AskAsync(user, "Quelle température ?"))[^1];

        Assert.Equal("error", last.Type);
        Assert.Empty(cloud.Brain.AskedWith(openAi));
        Assert.Equal(1, (await user.GetFromJsonAsync<AiUsageView>("/api/ai/usage", Json))!.Calls);   // il a pu être facturé
        Assert.Empty((await user.GetFromJsonAsync<Page<ConversationView>>("/api/ai/conversations", Json))!.Items);
    }

    [Fact]
    public async Task Le_nombre_de_lectures_est_limite_et_la_derniere_etape_doit_conclure()
    {
        var (user, key, _) = await OpenAsync();
        for (var i = 0; i < 5; i++) cloud.Brain.Reads(key, [.. Enumerable.Repeat(("list_devices", "{}"), 5)]);
        cloud.Brain.Says(key, "Voici.");

        var lines = await AskAsync(user, "Tout, encore et encore");

        Assert.Equal(12, lines.Count(l => l.Type == "reading"));
        var asked = cloud.Brain.AskedWith(key);
        Assert.Equal(ChatToolMode.Auto, asked[2].Options.ToolMode);
        Assert.Equal(ChatToolMode.None, asked[^1].Options.ToolMode);
        // Chaque demande a sa réponse, même au-delà de la limite.
        Assert.Equal(25, asked[^1].Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Count());
    }

    [Fact]
    public async Task Le_plafond_du_mois_tient_meme_avec_deux_questions_a_la_fois()
    {
        var (user, key, _) = await OpenAsync();
        cloud.Brain.Says(key, "Un.");
        await AskAsync(user, "Un");
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "AiCalls" ("Id", "At", "AccountId", "UserId", "Need", "Provider", "Model", "InputTokens", "OutputTokens", "DurationMs", "Outcome")
            SELECT gen_random_uuid(), c."At", c."AccountId", c."UserId", c."Need", c."Provider", c."Model", 0, 0, 0, 'Done'
            FROM "AiCalls" c JOIN "AiKeys" k ON k."AccountId" = c."AccountId" CROSS JOIN generate_series(1, 1998) WHERE k."Hint" = {key[^4..]}
              AND c."AccountId" = (SELECT "AccountId" FROM "AiCalls" ORDER BY "At" DESC LIMIT 1)
            """));
        Assert.Equal(1999, (await user.GetFromJsonAsync<AiUsageView>("/api/ai/usage", Json))!.Calls);
        for (var i = 0; i < 5; i++) cloud.Brain.Says(key, "Oui.");

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            var response = await SendAsync(user, "Encore ?");
            return response.IsSuccessStatusCode && (await response.Content.ReadAsStringAsync()).Contains("\"done\"");
        }));

        Assert.Single(answers, done => done);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendAsync(user, "Et là ?")).StatusCode);
        Assert.Equal(2000, (await user.GetFromJsonAsync<AiUsageView>("/api/ai/usage", Json))!.Calls);
    }

    [Fact]
    public async Task Une_question_incorrecte_est_refusee_sans_rien_couter()
    {
        var (user, key, _) = await OpenAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(cloud.CreateClient(), "Bonjour")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(user, "   ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(user, new string('a', 1001))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(user, "Bonjour", zone: "Lune/Nord")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(user, "Bonjour", Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(await cloud.NewUserAsync(), "Bonjour")).StatusCode);

        // Dix par minute et par personne : quatre viennent de passer.
        for (var i = 0; i < 6; i++) Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(user, "")).StatusCode);
        var refused = await SendAsync(user, "");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("Trop de demandes", await refused.Content.ReadAsStringAsync());
        Assert.Empty(cloud.Brain.AskedWith(key));
    }

    [Fact]
    public async Task Les_appels_et_les_messages_sont_ranges_par_mois_et_effaces_apres_douze()
    {
        foreach (var table in new[] { "AiCalls", "AiMessages" })
            Assert.Equal("1 year", await cloud.QueryAsync(db => db.Database.SqlQuery<string>(
                $"""SELECT retention::interval::text AS "Value" FROM partman.part_config WHERE parent_table = {"public." + table}""").SingleAsync()),
                ignoreCase: true);
    }
}

/// <summary>Les vrais programmes des deux services, devant un faux réseau : ce qui part, et ce qu'un refus devient.</summary>
public class AiClientsTests
{
    private sealed class Network(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<string> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Sent.Add(await request.Content!.ReadAsStringAsync(stop));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    internal sealed class OneClient(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static async Task<(Exception Error, List<string> Sent)> AskAsync(AiProvider provider, HttpMessageHandler handler, List<string> sent)
    {
        using var client = new AiClients(new HttpClient(handler), new OneClient(handler), new AiSettings()).Open(provider, "sk-essai", "modele");
        var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Bonjour")],
                new ChatOptions { MaxOutputTokens = 100, Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } })) { }
        });
        return (error, sent);
    }

    [Theory]
    [InlineData(AiProvider.Anthropic, 401, AiRefusal.Key)]
    [InlineData(AiProvider.Anthropic, 429, AiRefusal.Service)]
    [InlineData(AiProvider.Anthropic, 529, AiRefusal.Service)]
    [InlineData(AiProvider.OpenAi, 401, AiRefusal.Key)]
    [InlineData(AiProvider.OpenAi, 429, AiRefusal.Service)]
    [InlineData(AiProvider.OpenAi, 503, AiRefusal.Service)]
    public async Task Un_refus_est_reconnu_et_n_est_pas_retente(AiProvider provider, int status, AiRefusal expected)
    {
        var network = new Network((HttpStatusCode)status, """{"type":"error","error":{"type":"x","message":"non"}}""");
        var (error, sent) = await AskAsync(provider, network, network.Sent);
        Assert.Equal(expected, AiClients.Explain(error));
        Assert.Single(sent);
    }

    [Fact]
    public async Task OpenAI_ne_garde_pas_les_reponses()
    {
        var network = new Network(HttpStatusCode.BadRequest, "{}");
        var body = (await AskAsync(AiProvider.OpenAi, network, network.Sent)).Sent.Single();
        using var sent = JsonDocument.Parse(body);
        Assert.False(sent.RootElement.GetProperty("store").GetBoolean());
        Assert.Equal("reasoning.encrypted_content", sent.RootElement.GetProperty("include")[0].GetString());
        Assert.Equal("low", sent.RootElement.GetProperty("reasoning").GetProperty("effort").GetString());
    }

    private sealed class Unplugged(Exception error) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop) => throw error;
    }

    [Theory]
    [InlineData(AiProvider.Anthropic)]
    [InlineData(AiProvider.OpenAi)]
    public async Task Un_service_jamais_joint_a_refuse_mais_une_coupure_est_incertaine(AiProvider provider)
    {
        var never = new HttpRequestException(HttpRequestError.ConnectionError, "injoignable");
        Assert.Equal(AiRefusal.Service, AiClients.Explain((await AskAsync(provider, new Unplugged(never), [])).Error));
        var cut = new HttpRequestException(HttpRequestError.ResponseEnded, "coupé");
        Assert.Null(AiClients.Explain((await AskAsync(provider, new Unplugged(cut), [])).Error));
    }
}

public class PeriodsTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-20T09:30:00Z");   // un dimanche

    private static string Words(NamedPeriod period, DateTimeOffset now, string? from = null, string? to = null)
    {
        var (span, error) = Periods.Resolve(period, from, to, now, Paris);
        return span is { } s ? $"{s.From.UtcDateTime:yyyy-MM-dd HH:mm} {s.To.UtcDateTime:yyyy-MM-dd HH:mm}" : error!;
    }

    [Theory]
    [InlineData(NamedPeriod.Today, "2026-12-19 23:00 2026-12-20 23:00")]
    [InlineData(NamedPeriod.Yesterday, "2026-12-18 23:00 2026-12-19 23:00")]
    [InlineData(NamedPeriod.Last24Hours, "2026-12-19 09:30 2026-12-20 09:30")]
    [InlineData(NamedPeriod.ThisWeek, "2026-12-13 23:00 2026-12-20 23:00")]
    [InlineData(NamedPeriod.LastWeek, "2026-12-06 23:00 2026-12-13 23:00")]
    [InlineData(NamedPeriod.ThisMonth, "2026-11-30 23:00 2026-12-31 23:00")]
    [InlineData(NamedPeriod.LastMonth, "2026-10-31 23:00 2026-11-30 23:00")]
    public void Les_jours_sont_ceux_de_la_personne(NamedPeriod period, string expected) => Assert.Equal(expected, Words(period, Now));

    [Fact]
    public void Le_jour_du_changement_d_heure_dure_vingt_cinq_heures() =>
        Assert.Equal("2026-10-24 22:00 2026-10-25 23:00", Words(NamedPeriod.Yesterday, DateTimeOffset.Parse("2026-10-26T12:00:00Z")));

    [Theory]
    [InlineData("2026-12-18", "2026-12-19", "2026-12-17 23:00 2026-12-19 23:00")]   // le dernier jour est compris
    [InlineData("2026-12-18T22:00", "2026-12-19T07:00", "2026-12-18 21:00 2026-12-19 06:00")]
    [InlineData("2026-12-19T07:00", "2026-12-18T22:00", "« to » doit être après « from ».")]
    [InlineData("2020-01-01", "2026-12-18", "La période dépasse 366 jours.")]
    [InlineData("9999-12-31", "9999-12-31", "Donnez « from » et « to », écrits 2026-12-19 ou 2026-12-19T22:00.")]
    [InlineData(null, "demain", "Donnez « from » et « to », écrits 2026-12-19 ou 2026-12-19T22:00.")]
    public void Une_periode_choisie_est_a_l_heure_de_la_personne(string? from, string? to, string expected) =>
        Assert.Equal(expected, Words(NamedPeriod.Custom, Now, from, to));

    [Theory]
    [InlineData(0, "0 min")]
    [InlineData(0.4, "moins d'une minute")]
    [InlineData(59.6, "1 h 00 min")]
    [InlineData(125, "2 h 05 min")]
    [InlineData(3000, "2 j 2 h")]
    public void Une_duree_se_lit_sans_calcul(double minutes, string expected) => Assert.Equal(expected, ReadingTools.Length(minutes));

    [Fact]
    public void Le_titre_est_le_debut_de_la_question_sans_couper_un_mot()
    {
        Assert.Equal("Quelle température ?", AskAssistantHandler.TitleOf("Quelle \n température ?"));
        var title = AskAssistantHandler.TitleOf(string.Concat(Enumerable.Repeat("température ", 20)));
        Assert.True(title.Length <= AiConversation.MaxTitle);
        Assert.EndsWith("température…", title);
        Assert.Equal(AiConversation.MaxTitle, AskAssistantHandler.TitleOf(new string('a', 300)).Length);
    }
}
