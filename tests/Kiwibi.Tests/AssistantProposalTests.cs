using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les règles que l'assistant prépare : rien n'existe avant l'accord de la personne.</summary>
public partial class AssistantTests
{
    /// <summary>Un appareil en ligne, qui vient d'envoyer cette température.</summary>
    private Task WarmAsync(string device, double value) => cloud.QueryAsync(async db =>
    {
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "LatestValues" ("DeviceId", "Metric", "AccountId", "Value", "At")
            SELECT "Id", 'temperature', "AccountId", {value}, now() FROM "Devices" WHERE "Id" = {device}
            """);
        return await db.Database.ExecuteSqlAsync($"""UPDATE "Devices" SET "Online" = true, "LastSeenAt" = now() WHERE "Id" = {device}""");
    });

    private static async Task<string> NewDeviceAsync(HttpClient user, Guid place, string name, bool? forAssistant = null) =>
        (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null, ForAssistant: forAssistant)))).DeviceId;

    private static async Task<AlertRuleView[]> RulesAsync(HttpClient user) =>
        (await user.GetFromJsonAsync<AlertRuleView[]>("/api/alert-rules", Json))!;

    private static Task<HttpResponseMessage> AcceptAsync(HttpClient user, Guid proposal, ProposedRule? rule = null) =>
        user.PostAsJsonAsync($"/api/ai/proposals/{proposal}/accept", new AcceptRequest(rule), Json);

    private static string Heat(string device, double threshold = 30) =>
        $$"""{"kind":"measure","device":"{{device}}","signal":"temperature","comparison":"above","threshold":{{threshold}}}""";

    /// <summary>Une question dont la réponse porte ces fiches.</summary>
    private async Task<(Guid Conversation, ProposalView[] Proposals)> ProposeAsync(HttpClient user, string key, params string[] demands)
    {
        cloud.Brain.Reads(key, [.. demands.Select(d => ("propose_alert_rule", d))]);
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Préviens-moi"))[^1];
        Assert.Equal("done", done.Type);
        return (done.Conversation!.Value, done.Proposals!);
    }

    [Fact]
    public async Task Une_regle_proposee_n_existe_qu_une_fois_acceptee_et_une_seule_fois()
    {
        var (user, key, _) = await OpenAsync();
        var (place, probe) = await DeviceAsync(user, "Serre", "Sonde");
        await NewDeviceAsync(user, place, "Lampe");
        await WarmAsync(probe, 3);

        var (conversation, proposals) = await ProposeAsync(user, key,
            """{"kind":"measure","place":"serre","signal":"temperature","comparison":"below","threshold":5}""");

        var card = Assert.Single(proposals);
        Assert.Equal((ProposalState.Pending, "Serre", (string?)null), (card.State, card.Target, card.Same));
        Assert.Equal(new ProposedRule("Température, Serre", place, null, AlertKind.Measure, "temperature", Comparison.Below, 5, 0), card.Rule);
        // Seulement ceux qui envoient cette mesure, et il fait déjà trop froid.
        Assert.Equal(new WatchedDeviceView(probe, "Sonde", true, 3), Assert.Single(card.Devices));
        Assert.Empty(await RulesAsync(user));
        Assert.Contains("\"created\":false", cloud.Brain.AskedWith(key)[^1].Text);

        // Deux appuis en même temps : une seule règle.
        var answers = await Task.WhenAll(AcceptAsync(user, card.Id), AcceptAsync(user, card.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        var rule = Assert.Single(await RulesAsync(user));
        Assert.Equal(("Température, Serre", (Guid?)place, true), (rule.Name, rule.PlaceId, rule.Enabled));
        Assert.Equal(HttpStatusCode.Conflict, (await user.PostAsync($"/api/ai/proposals/{card.Id}/dismiss", null)).StatusCode);

        // La conversation rouverte montre ce que la fiche est devenue, et l'assistant le sait.
        var kept = (await user.GetFromJsonAsync<ConversationMessageView[]>($"/api/ai/conversations/{conversation}", Json))!;
        Assert.Empty(kept[0].Proposals);
        Assert.Equal(ProposalState.Accepted, Assert.Single(kept[1].Proposals).State);
        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est fait ?", conversation);
        Assert.Contains("« Température, Serre », règle créée par la personne", cloud.Brain.AskedWith(key)[^1].Text);
    }

    [Fact]
    public async Task Une_fiche_se_modifie_avant_d_etre_acceptee_ou_s_ecarte()
    {
        var (user, key, _) = await OpenAsync();
        var (_, probe) = await DeviceAsync(user, "Serre", "Sonde");
        await WarmAsync(probe, 20);
        var (_, cards) = await ProposeAsync(user, key, Heat(probe), $$"""{"kind":"offline","device":"{{probe}}"}""");
        Assert.Equal(["Température, Sonde", "Hors ligne, Sonde"], cards.Select(c => c.Rule!.Name));
        Assert.Equal(10, cards[1].Rule!.Minutes);
        Assert.All(cards, c => Assert.False(c.Devices.Single().Now));

        // Une règle impossible est refusée, et la fiche reste utilisable.
        Assert.Equal(HttpStatusCode.BadRequest, (await AcceptAsync(user, cards[0].Id, cards[0].Rule! with { Threshold = null })).StatusCode);
        var made = await ReadAsync<ProposalView>(AcceptAsync(user, cards[0].Id, cards[0].Rule! with { Name = "Canicule", Threshold = 35 }));
        Assert.Equal((ProposalState.Accepted, "Canicule", "Sonde"), (made.State, made.Rule!.Name, made.Target));
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/ai/proposals/{cards[1].Id}/dismiss", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AcceptAsync(user, cards[1].Id)).StatusCode);
        var rule = Assert.Single(await RulesAsync(user));
        Assert.Equal(("Canicule", 35), (rule.Name, rule.Threshold));

        // La même, proposée de nouveau : la fiche le signale.
        Assert.Equal("Canicule", Assert.Single((await ProposeAsync(user, key, Heat(probe, 35))).Proposals).Same);
    }

    [Fact]
    public async Task Une_proposition_impossible_est_rendue_au_modele_sans_fiche()
    {
        var (user, key, _) = await OpenAsync();
        var (place, probe) = await DeviceAsync(user, "Serre", "Sonde");
        await DeviceAsync(user, "Double", "A");
        await DeviceAsync(user, "Double", "B");
        await WarmAsync(probe, 20);
        var (other, _, _) = await OpenAsync();
        var (_, foreign) = await DeviceAsync(other, "Ailleurs", "Étranger");

        var (_, cards) = await ProposeAsync(user, key,
            $$"""{"kind":"measure","device":"{{probe}}","signal":"temperature","comparison":"above"}""",
            $$"""{"kind":"measure","device":"{{probe}}","signal":"inconnue","comparison":"above","threshold":1}""",
            $$"""{"kind":"event","device":"{{probe}}","signal":"motion"}""",
            """{"kind":"offline"}""", $$"""{"kind":"offline","device":"{{probe}}","place":"Serre"}""",
            """{"kind":"offline","place":"Double"}""", """{"kind":"offline","place":"Grenier"}""", Heat(foreign));

        Assert.Empty(cards);
        var read = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var reason in new[] { "Donnez un seuil", "Cette mesure n'existe pas", "n'envoie cela", "un appareil ou un lieu", "Plusieurs lieux", "Ce lieu n'existe pas", "n'y a pas accès" })
            Assert.Contains(reason, read);
        Assert.DoesNotContain("Étranger", read);

        // Trois fiches au plus, et une seule pour deux demandes identiques.
        Assert.Equal(3, (await ProposeAsync(user, key, Heat(probe, 1), Heat(probe, 1), Heat(probe, 2), Heat(probe, 3), Heat(probe, 4))).Proposals.Length);
    }

    [Fact]
    public async Task Un_simple_utilisateur_n_a_pas_de_fiche_et_chacun_ne_voit_que_les_siennes()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, probe) = await DeviceAsync(boss, "Serre", "Sonde");
        await WarmAsync(probe, 20);
        var member = await MemberAsync(boss, MemberRole.User, place);
        var admin = await MemberAsync(boss, MemberRole.Administrator, place);

        cloud.Brain.Reads(key, ("propose_alert_rule", Heat(probe)));
        cloud.Brain.Says(key, "Je ne peux pas.");
        Assert.Empty((await AskAsync(member, "Préviens-moi"))[^1].Proposals!);
        var asked = cloud.Brain.AskedWith(key)[^1];
        Assert.DoesNotContain(asked.Options.Tools!, t => t.Name == "propose_alert_rule");
        Assert.Contains("Cet outil n'existe pas", asked.Text);
        Assert.Contains("Tu ne peux que lire", asked.Options.Instructions);

        var mine = (await ProposeAsync(admin, key, Heat(probe))).Proposals[0].Id;
        Assert.Contains("propose_alert_rule", cloud.Brain.AskedWith(key)[^1].Options.Instructions);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(boss, mine)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await boss.PostAsync($"/api/ai/proposals/{mine}/dismiss", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AcceptAsync(member, mine)).StatusCode);
        Assert.Empty(await RulesAsync(boss));

        // L'appareil a disparu entre la fiche et l'accord.
        Assert.Equal(HttpStatusCode.NoContent, (await boss.DeleteAsync($"/api/devices/{probe}")).StatusCode);
        Assert.False((await AcceptAsync(admin, mine)).IsSuccessStatusCode);
        Assert.Empty(await RulesAsync(boss));
    }

    [Fact]
    public async Task Un_appareil_ferme_a_l_assistant_n_existe_pas_pour_lui()
    {
        var (user, key, _) = await OpenAsync();
        var (place, probe) = await DeviceAsync(user, "Serre", "Sonde");
        var hidden = await NewDeviceAsync(user, place, "Berceau discret", false);
        await WarmAsync(probe, 20);
        await WarmAsync(hidden, 40);
        await MeasureAsync(hidden, Yesterday, 21);
        await cloud.QueryAsync(async db =>
        {
            var account = await db.Devices.IgnoreQueryFilters().Where(d => d.Id == hidden).Select(d => d.AccountId).SingleAsync();
            return await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "At", "Type", "Data") VALUES ({Guid.CreateVersion7()}, {account}, {hidden}, now(), 'Offline', {"{}"}::jsonb)
                """);
        });

        cloud.Brain.Reads(key, ("list_devices", "{}"), ("get_device", $$"""{"device":"{{hidden}}"}"""),
            ("summarize_measure", $$"""{"device":"{{hidden}}","measure":"temperature","period":"last_7_days"}"""),
            ("list_events", """{"period":"last_7_days"}"""), ("list_problems", "{}"), ("propose_alert_rule", Heat(hidden)),
            ("propose_alert_rule", """{"kind":"measure","place":"Serre","signal":"temperature","comparison":"above","threshold":30}"""));
        cloud.Brain.Says(key, "Voilà.");
        var done = (await AskAsync(user, "Que vois-tu ?", device: hidden))[^1];

        var sent = string.Join('\n', cloud.Brain.AskedWith(key).Select(a => a.Text));
        Assert.Contains("Sonde", sent);
        Assert.DoesNotContain("discret", sent);
        Assert.DoesNotContain("\"total\":2", sent);
        // La règle du lieu le surveillera : la personne doit le savoir, pas le service d'IA.
        Assert.Equal(["Berceau discret", "Sonde"], Assert.Single(done.Proposals!).Devices.Select(d => d.Name));

        // Une ancienne page, qui ignore ce choix, ne le change pas ; une nouvelle le peut.
        await user.PutAsJsonAsync($"/api/devices/{hidden}", new DeviceRequest("Berceau", place, null));
        Assert.False((await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{hidden}"))).ForAssistant);
        await user.PutAsJsonAsync($"/api/devices/{hidden}", new DeviceRequest("Berceau", place, null, ForAssistant: true));
        Assert.True((await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{hidden}"))).ForAssistant);
    }
}
