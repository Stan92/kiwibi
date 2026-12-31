using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Kiwibi.Application.Domain;
using NSubstitute;

namespace Kiwibi.Tests;

/// <summary>L'assistant de l'administration : volet et conversations (plan de l'assistant de l'administration, étape 2).</summary>
[Collection(nameof(AdminCollection))]
public class AdminAssistantTests(AdminFixture admin)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record Line(string Type, string? Tool = null, string? Text = null, string? Message = null, Guid? Conversation = null, string? Title = null, string? Provider = null);

    private async Task<HttpClient> OperatorAsync(OperatorRole role)
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, role);
        return client;
    }

    /// <summary>Une seule clé, Claude, neuve : les réponses suivent ce que l'essai prévoit pour elle.</summary>
    private async Task<string> KeyAsync()
    {
        var super = await OperatorAsync(OperatorRole.SuperAdministrator);
        var key = $"sk-ant-admin-{Guid.NewGuid():N}";
        Assert.Equal(HttpStatusCode.NoContent, (await super.PostAsJsonAsync("/api/ai/keys/openai/remove", new { password = AdminFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await super.PutAsJsonAsync("/api/ai/keys/anthropic", new { key, password = AdminFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await super.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = 100_000, password = AdminFixture.Password })).StatusCode);
        return key;
    }

    private static async Task<List<Line>> AskAsync(HttpClient http, string question, Guid? conversation = null)
    {
        var response = await http.PostAsJsonAsync("/api/ai/questions", new { question, timeZone = "Europe/Paris", conversation });
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<Line>(l, Json)!)];
    }

    [Fact]
    public async Task Kiwa_lit_les_demandes_d_aide_sans_le_nom_du_client()
    {
        var key = await KeyAsync();
        var plain = await OperatorAsync(OperatorRole.Administrator);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var person = $"Dominique Exemple{tag}";
        var client = await admin.ClientAsync($"Famille {tag}", "Garage", "Sonde", person: person);
        string pseudonym;
        await using (var scope = admin.Services.CreateAsyncScope())
            pseudonym = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Members.Where(m => m.UserId == client.User).Select(m => m.Pseudonym).SingleAsync();
        await admin.KiwibiAsync(client.Account, async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var thread = new Kiwibi.Application.Domain.HelpThread
            {
                AccountId = client.Account, AuthorId = client.User, AuthorName = person, Subject = Kiwibi.Application.Domain.HelpSubject.Connection,
                State = Kiwibi.Application.Domain.HelpState.Waiting, CreatedAt = now, LastAt = now,
                Context = new Kiwibi.Application.Domain.HelpContext("1.0.0", null, "fr", "/devices", "SuperAdministrator", null),
            };
            thread.Messages.Add(new Kiwibi.Application.Domain.HelpMessage
            {
                AccountId = client.Account, ThreadId = thread.Id, At = now, AuthorName = person,
                Text = $"Bonjour, c'est {person}. La sonde du garage ne remonte plus ({tag}).",
            });
            db.HelpThreads.Add(thread);
            return await db.SaveChangesAsync();
        });

        admin.Brain.Reads(key, ("list_help_requests", $$"""{"account":"{{client.Account}}"}"""));
        admin.Brain.Says(key, "Une demande attend.");
        await AskAsync(plain, "Quelles demandes d'aide attendent ?");
        var read = admin.Brain.AskedWith(key)[^1].Text;
        Assert.Contains($"La sonde du garage ne remonte plus ({tag})", read);
        Assert.Contains(pseudonym, read);
        Assert.DoesNotContain("Dominique", read);
    }

    [Fact]
    public async Task Kiwa_lit_les_notes_d_un_compte_sans_les_noms()
    {
        var key = await KeyAsync();
        var plain = await OperatorAsync(OperatorRole.Administrator);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var person = $"Dominique Exemple{tag}";
        var client = await admin.ClientAsync($"Famille {tag}", "Garage", "Sonde", person: person);
        (await plain.PostAsJsonAsync($"/api/accounts/{client.Account}/notes",
            new Kiwibi.Admin.Api.NoteRequest(Kiwibi.Admin.Domain.NoteKind.Call, $"Appelé {person} : box changée ({tag})."))).EnsureSuccessStatusCode();

        admin.Brain.Reads(key, ("list_account_notes", $$"""{"account":"{{client.Account}}"}"""));
        admin.Brain.Says(key, "Une note.");
        await AskAsync(plain, "Que sait-on de ce compte ?");
        var read = admin.Brain.AskedWith(key)[^1].Text;
        Assert.Contains($"box changée ({tag})", read);
        Assert.DoesNotContain("Dominique", read);
    }

    [Fact]
    public async Task Kiwa_lit_les_invitations_sans_l_adresse_des_invites()
    {
        var key = await KeyAsync();
        var plain = await OperatorAsync(OperatorRole.Administrator);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var guest = $"invite{tag}@example.com";
        (await plain.PostAsJsonAsync("/api/invitations", new Kiwibi.Admin.Api.CustomerInvitationRequest(guest, "fr", $"Famille {tag}", null))).EnsureSuccessStatusCode();

        admin.Brain.Reads(key, ("list_sign_up_invitations", """{"state":"sending"}"""));
        admin.Brain.Says(key, "Une invitation part.");
        await AskAsync(plain, "Quelles invitations n'ont pas encore été envoyées ?");
        var read = admin.Brain.AskedWith(key)[^1].Text;
        Assert.Contains($"Famille {tag}", read);
        Assert.Contains("sending", read);
        Assert.DoesNotContain(guest, read);
    }

    [Fact]
    public async Task Sans_cle_l_assistant_est_ferme()
    {
        var super = await OperatorAsync(OperatorRole.SuperAdministrator);
        foreach (var provider in new[] { "openai", "anthropic" })
            await super.PostAsJsonAsync($"/api/ai/keys/{provider}/remove", new { password = AdminFixture.Password });
        var plain = await OperatorAsync(OperatorRole.Administrator);
        Assert.False((await AdminFixture.ReadAsync<Kiwibi.Admin.UseCases.AdminAiStatus>(await plain.GetAsync("/api/ai"))).Available);
        var refused = await plain.PostAsJsonAsync("/api/ai/questions", new { question = "Combien de comptes ?", timeZone = "Europe/Paris" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/ai")).StatusCode);
    }

    [Fact]
    public async Task Un_collaborateur_pose_une_question_et_retrouve_sa_conversation_lui_seul()
    {
        var key = await KeyAsync();
        var plain = await OperatorAsync(OperatorRole.Administrator);
        Assert.True((await AdminFixture.ReadAsync<Kiwibi.Admin.UseCases.AdminAiStatus>(await plain.GetAsync("/api/ai"))).Available);

        admin.Brain.Says(key, "Bonjour, je suis ", "Kiwa.");
        var question = $"Qui es-tu ? {Guid.NewGuid():N}";
        var lines = await AskAsync(plain, question);
        Assert.Equal("Bonjour, je suis Kiwa.", string.Concat(lines.Where(l => l.Type == "text").Select(l => l.Text)));
        var done = Assert.Single(lines, l => l.Type == "done");
        Assert.Equal("anthropic", done.Provider);
        Assert.Contains("Kiwa", admin.Brain.AskedWith(key)[^1].Options.Instructions);
        Assert.Contains(question, admin.Brain.AskedWith(key)[^1].Text);

        // La suite de la conversation reprend ce qui a été dit.
        admin.Brain.Says(key, "Oui.");
        await AskAsync(plain, "Vraiment ?", done.Conversation);
        Assert.Contains("Bonjour, je suis Kiwa.", admin.Brain.AskedWith(key)[^1].Text);

        var list = await AdminFixture.ReadAsync<Page<ConversationView>>(await plain.GetAsync("/api/ai/conversations"));
        var row = Assert.Single(list.Items);
        Assert.Equal(question, row.Title);
        var messages = await AdminFixture.ReadAsync<List<ConversationMessageView>>(await plain.GetAsync($"/api/ai/conversations/{row.Id}"));
        Assert.Equal([question, "Bonjour, je suis Kiwa.", "Vraiment ?", "Oui."], messages.Select(m => m.Text));

        // Le journal note la question, jamais son texte.
        var journal = await plain.GetStringAsync("/api/journal?page=1");
        Assert.Contains(ActionKinds.AssistantQuestion, journal);
        Assert.DoesNotContain(question, journal);

        // Un autre collaborateur, même super administrateur, ne la voit pas.
        var other = await OperatorAsync(OperatorRole.SuperAdministrator);
        Assert.Empty((await AdminFixture.ReadAsync<Page<ConversationView>>(await other.GetAsync("/api/ai/conversations"))).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/ai/conversations/{row.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/ai/conversations/{row.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/ai/questions",
            new { question = "Et ?", timeZone = "Europe/Paris", conversation = row.Id })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await plain.DeleteAsync($"/api/ai/conversations/{row.Id}")).StatusCode);
        Assert.Empty((await AdminFixture.ReadAsync<Page<ConversationView>>(await plain.GetAsync("/api/ai/conversations"))).Items);
        await using var scope = admin.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AdminDbContext>().AiMessages.AnyAsync(m => m.ConversationId == row.Id));
    }

    [Fact]
    public async Task Le_plafond_arrete_l_assistant_et_chaque_appel_est_note()
    {
        var key = await KeyAsync();
        var super = await OperatorAsync(OperatorRole.SuperAdministrator);
        var before = (await AdminFixture.ReadAsync<AiUsageView>(await super.GetAsync("/api/ai/usage"))).Calls;
        admin.Brain.Says(key, "Un.");
        await AskAsync(super, "Compte-moi.");
        Assert.Equal(before + 1, (await AdminFixture.ReadAsync<AiUsageView>(await super.GetAsync("/api/ai/usage"))).Calls);

        Assert.Equal(HttpStatusCode.NoContent, (await super.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = before + 1, password = AdminFixture.Password })).StatusCode);
        var refused = await super.PostAsJsonAsync("/api/ai/questions", new { question = "Encore ?", timeZone = "Europe/Paris" });
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("plafond", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await super.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = 100_000, password = AdminFixture.Password })).StatusCode);
    }

    [Fact]
    public async Task Les_lectures_ne_donnent_a_l_ia_ni_nom_ni_adresse_ni_lieu()
    {
        var key = await KeyAsync();
        var plain = await OperatorAsync(OperatorRole.Administrator);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var client = await admin.ClientAsync($"Famille {tag}", $"Maison {tag}", $"Lampe {tag}", person: $"Dominique Exemple{tag}");
        string pseudonym;
        await using (var scope = admin.Services.CreateAsyncScope())
            pseudonym = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Members.Where(m => m.UserId == client.User).Select(m => m.Pseudonym).SingleAsync();

        admin.Brain.Reads(key, ("list_accounts", $$"""{"search":"{{pseudonym}}"}"""));
        admin.Brain.Reads(key, ("get_account", $$"""{"account":"{{client.Account}}"}"""),
            ("list_account_members", $$"""{"account":"{{client.Account}}"}"""), ("list_account_devices", $$"""{"account":"{{client.Account}}"}"""));
        admin.Brain.Says(key, $"{pseudonym} est super administrateur de Famille {tag}.");
        var lines = await AskAsync(plain, $"Que fait Dominique Exemple{tag} ({client.Email}) ?");

        Assert.Equal($"Dominique Exemple{tag} est super administrateur de Famille {tag}.", string.Concat(lines.Where(l => l.Type == "text").Select(l => l.Text)));
        var asked = admin.Brain.AskedWith(key);
        Assert.All(asked, a =>
        {
            Assert.DoesNotContain("Dominique", a.Text);
            Assert.DoesNotContain(client.Email, a.Text);
            Assert.DoesNotContain($"Maison {tag}", a.Text);
            Assert.DoesNotContain($"Lampe {tag}", a.Text);
            Assert.DoesNotContain("45.75", a.Text);
        });
        Assert.Contains(pseudonym, asked[0].Text);
        // Le compte a été trouvé par le pseudonyme de son utilisateur ; son nom reste, comme décidé.
        Assert.Contains($"\"owner\":\"{pseudonym}\"", asked[1].Text);
        Assert.Contains($"Famille {tag}", asked[1].Text);
        Assert.Contains("montre-essai", asked[2].Text);
        Assert.Contains("\"place\":1", asked[2].Text);
        // Un administrateur ne lit pas la liste des collaborateurs.
        Assert.DoesNotContain(asked[0].Options.Tools!, t => t.Name == "list_operators");

        // L'ouverture de la fiche par l'assistant est notée au journal, comme depuis la page.
        var journal = await plain.GetStringAsync("/api/journal?page=1");
        Assert.Contains($"Famille {tag}", journal);
    }

    [Fact]
    public async Task Une_question_sans_outil_est_notee_comme_venant_de_l_administration()
    {
        var key = await KeyAsync();
        var super = await OperatorAsync(OperatorRole.SuperAdministrator);
        var need = $"comptes créés par semaine {Guid.NewGuid():N}";
        admin.Brain.Reads(key, ("note_unanswered", $$"""{"topic":"account","need":"{{need}}"}"""));
        admin.Brain.Says(key, "Je ne sais pas encore.");
        await AskAsync(super, "Combien de comptes par semaine ?");
        Assert.Contains(admin.Brain.AskedWith(key)[0].Options.Tools!, t => t.Name == "list_operators");

        await using var scope = admin.Services.CreateAsyncScope();
        var noted = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().UnansweredQuestions.SingleAsync(q => q.Need == need);
        Assert.Equal((Kiwibi.Core.Ai.QuestionTopic.Account, Kiwibi.Core.Ai.QuestionSource.Administration), (noted.Topic, noted.Source));
    }

    [Fact]
    public async Task Les_comptages_sont_faits_par_la_base()
    {
        var key = await KeyAsync();
        var plain = await OperatorAsync(OperatorRole.Administrator);
        var tag = Guid.NewGuid().ToString("N")[..8];
        // Deux cartes du même modèle, en SDK 0.7.0 (voir AdminFixture.ClientAsync).
        await admin.ClientAsync($"Comptage {tag}", "Lieu", "Carte");
        await admin.ClientAsync($"Comptage {tag} bis", "Lieu", "Carte");
        admin.Brain.Reads(key, ("count_devices", """{"by":"sdk","model":"montre-essai"}"""),
            ("count_accounts", """{"by":"month","period":"this_month"}"""),
            ("count_ai_calls", """{"scope":"administration","by":"person","period":"today"}"""),
            ("count_ai_calls", """{"scope":"clients","by":"account"}"""));
        admin.Brain.Says(key, "Voilà.");

        await AskAsync(plain, "Combien de montres par SDK ?");

        var results = admin.Brain.AskedWith(key)[^1].Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
            .Select(r => r.Result?.ToString() ?? "").ToList();
        Assert.Matches("\"by\":\"sdk\",\"total\":\\d+,\"most\":\\{\"key\":\"0.7.0\"", results[0]);
        // Le mois de la question est celui de Paris, comme le fuseau envoyé.
        var paris = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));
        Assert.Matches($"\"key\":\"{paris:yyyy-MM} \\(", results[1]);
        // Le collaborateur qui vient de poser la question n'est donné que par son pseudonyme.
        Assert.Matches("\"key\":\"C-[A-Z0-9]{6}\"", results[2]);
        // Deux comptes du même nom restent deux : chacun avec son numéro.
        Assert.DoesNotMatch("\"key\":\"[^\"(]+\",", results[3]);
    }
}

/// <summary>Fichier Excel et e-mail du Kiwa de l'administration : pour le collaborateur qui parle, et lui seul.</summary>
[Collection(nameof(AdminCollection))]
public class AdminKiwaOutputTests(AdminFixture admin)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record Line(string Type, Guid? Conversation = null, AiOutputView[]? Outputs = null);

    [Fact]
    public async Task Le_fichier_lit_toutes_les_pages_et_l_e_mail_part_au_collaborateur()
    {
        var super = $"{Guid.NewGuid():N}@example.com";
        var (boss, _) = await admin.NewOperatorAsync(super);
        await admin.SetRoleAsync(super, OperatorRole.SuperAdministrator);
        var key = $"sk-ant-admin-{Guid.NewGuid():N}";
        Assert.Equal(HttpStatusCode.NoContent, (await boss.PostAsJsonAsync("/api/ai/keys/openai/remove", new { password = AdminFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await boss.PutAsJsonAsync("/api/ai/keys/anthropic", new { key, password = AdminFixture.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await boss.PutAsJsonAsync("/api/ai/limit", new { monthlyCalls = 100_000, password = AdminFixture.Password })).StatusCode);
        var tag = Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < 12; i++) await admin.ClientAsync($"Famille {tag} {i}", "Garage", "Sonde");
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);

        admin.Brain.Reads(key, ("export_excel", $$$"""{"title":"Comptes","sheets":[{"name":"Comptes","tool":"list_accounts","arguments":{"search":"{{{tag}}}"}}]}"""));
        admin.Brain.Reads(key, ("send_me_email", """{"subject":"Comptes","text":"Le fichier.","attachFile":true}"""));
        admin.Brain.Says(key, "Envoyé.");
        var response = await http.PostAsJsonAsync("/api/ai/questions", new { question = "Envoie-moi les comptes en Excel.", timeZone = "Europe/Paris" });
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<Line>(l, Json)!).ToList();

        var file = Assert.Single(lines[^1].Outputs!, o => o.Kind == AiOutputKind.Excel);
        Assert.Equal(12, file.Rows);   // dix par page : les deux pages
        var mail = Assert.Single(lines[^1].Outputs!, o => o.Kind == AiOutputKind.Mail);
        Assert.Equal((email, true, true), (mail.SentTo, mail.Sent, mail.Attached));
        Assert.Contains(admin.Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Kiwibi.Application.Mails.Mail>(),
            m => m.To == email && m.Attachments is [{ Name: var name }] && name == file.Name);

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/ai/files/{file.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await boss.GetAsync($"/api/ai/files/{file.Id}")).StatusCode);
        var kept = await http.GetFromJsonAsync<List<ConversationMessageView>>($"/api/ai/conversations/{lines[^1].Conversation}", Json);
        Assert.Equal(2, kept![^1].Outputs.Length);
    }
}
