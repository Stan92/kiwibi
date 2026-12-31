using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les règles qui existent, changées en parlant à l'assistant : rien ne bouge avant l'accord de la personne.</summary>
public partial class AssistantTests
{
    private static async Task<AlertRuleView> HeatRuleAsync(HttpClient user, string name, Guid? place, string? device, double threshold = 15)
    {
        var made = await user.PostAsJsonAsync("/api/alert-rules",
            new SaveAlertRule(null, name, place, device, AlertKind.Measure, "temperature", Comparison.Above, threshold, 0, true), Json);
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());
        return (await RulesAsync(user)).Single(r => r.Name == name);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient user, AlertRuleView r, double? threshold) =>
        user.PutAsJsonAsync($"/api/alert-rules/{r.Id}", new SaveAlertRule(r.Id, r.Name, r.PlaceId, r.DeviceId, r.Kind, r.Signal, r.Comparison, threshold, r.Minutes, r.Enabled), Json);

    /// <summary>Une question dont la réponse porte ces changements.</summary>
    private async Task<ProposalView[]> ChangeAsync(HttpClient user, string key, params string[] demands)
    {
        cloud.Brain.Reads(key, [.. demands.Select(d => ("propose_rule_change", d))]);
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Change la règle"))[^1];
        Assert.Equal("done", done.Type);
        return done.Proposals!;
    }

    private static string Demand(Guid rule, string gesture, string more = "") => $$"""{"rule":"{{rule}}","gesture":"{{gesture}}"{{more}}}""";

    [Fact]
    public async Task Une_regle_se_modifie_se_suspend_se_reprend_et_se_supprime_par_des_fiches()
    {
        var (user, key, _) = await OpenAsync();
        var (place, probe) = await DeviceAsync(user, "Cave", "Sonde");
        await WarmAsync(probe, 20);
        var rule = await HeatRuleAsync(user, "Cave chaude", place, null);
        await cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        cloud.Brain.Reads(key, ("list_rules", "{}"));
        cloud.Brain.Says(key, "Une règle.");
        await AskAsync(user, "Quelles règles ?");
        var read = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var part in new[] { rule.Id.ToString(), "Cave chaude", "\"place\":\"Cave\"", "\"threshold\":15", "\"suspended\":false", "\"openAlerts\":1" }) Assert.Contains(part, read);

        // Modifier : le seuil seul change, et l'alerte en cours se ferme.
        var edit = Assert.Single(await ChangeAsync(user, key, Demand(rule.Id, "edit", ""","threshold":25""")));
        Assert.Equal(("Cave", 15d, 25d, 1, 1, false),
            (edit.Target, edit.Change!.Before.Threshold, edit.Change.After.Threshold, edit.Change.Open, edit.Change.Alerts, edit.Change.Outdated));
        Assert.Null(edit.Rule);
        Assert.Contains("\"changed\":false", cloud.Brain.AskedWith(key)[^1].Text);
        Assert.Equal(15, Assert.Single(await RulesAsync(user)).Threshold);
        var answers = await Task.WhenAll(AcceptAsync(user, edit.Id), AcceptAsync(user, edit.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(rule with { Threshold = 25 }, Assert.Single(await RulesAsync(user)));
        Assert.Equal(0, await user.GetFromJsonAsync<int>("/api/alerts/open"));

        foreach (var (gesture, enabled) in new[] { ("suspend", false), ("resume", true) })
        {
            Assert.Equal(ProposalState.Accepted, (await ReadAsync<ProposalView>(AcceptAsync(user, (await ChangeAsync(user, key, Demand(rule.Id, gesture)))[0].Id))).State);
            Assert.Equal(enabled, Assert.Single(await RulesAsync(user)).Enabled);
        }

        // Supprimer emporte aussi l'alerte passée.
        var removal = Assert.Single(await ChangeAsync(user, key, Demand(rule.Id, "delete")));
        Assert.Equal((0, 1), (removal.Change!.Open, removal.Change.Alerts));
        Assert.True((await AcceptAsync(user, removal.Id)).IsSuccessStatusCode);
        Assert.Empty(await RulesAsync(user));
    }

    [Fact]
    public async Task Une_regle_changee_depuis_la_fiche_n_est_pas_touchee()
    {
        var (user, key, _) = await OpenAsync();
        var (_, probe) = await DeviceAsync(user, "Cave", "Sonde");
        await WarmAsync(probe, 10);
        var rule = await HeatRuleAsync(user, "Cave chaude", null, probe);
        var edit = (await ChangeAsync(user, key, Demand(rule.Id, "edit", ""","threshold":12""")))[0];
        Assert.True((await PutAsync(user, rule, 18)).IsSuccessStatusCode);

        Assert.True((await user.GetFromJsonAsync<ProposalView>($"/api/ai/proposals/{edit.Id}", Json))!.Change!.Outdated);
        Assert.Equal(HttpStatusCode.Conflict, (await AcceptAsync(user, edit.Id)).StatusCode);
        Assert.Equal(18, Assert.Single(await RulesAsync(user)).Threshold);

        var removal = (await ChangeAsync(user, key, Demand(rule.Id, "delete")))[0];
        Assert.True((await user.DeleteAsync($"/api/alert-rules/{rule.Id}")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AcceptAsync(user, removal.Id)).StatusCode);
        // Refusée, la fiche n'est pas marquée comme acceptée.
        Assert.Equal(ProposalState.Pending, (await user.GetFromJsonAsync<ProposalView>($"/api/ai/proposals/{removal.Id}", Json))!.State);
    }

    [Fact]
    public async Task Un_changement_impossible_ou_hors_de_vue_ne_donne_pas_de_fiche()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, probe) = await DeviceAsync(boss, "Cave", "Sonde");
        var (attic, far) = await DeviceAsync(boss, "Grenier", "Lointain");
        var hidden = await NewDeviceAsync(boss, place, "Discret", false);
        foreach (var device in new[] { probe, far, hidden }) await WarmAsync(device, 10);
        var rule = await HeatRuleAsync(boss, "Cave chaude", null, probe);
        var secret = await HeatRuleAsync(boss, "Berceau chaud", null, hidden);
        var away = await HeatRuleAsync(boss, "Grenier chaud", attic, null);
        var (other, _, _) = await OpenAsync();
        var (_, foreign) = await DeviceAsync(other, "Ailleurs", "Étranger");
        await WarmAsync(foreign, 10);
        var theirs = await HeatRuleAsync(other, "Règle étrangère", null, foreign);

        Assert.Empty(await ChangeAsync(boss, key, Demand(secret.Id, "delete"), Demand(theirs.Id, "delete"), Demand(rule.Id, "resume"),
            Demand(rule.Id, "edit"), Demand(rule.Id, "edit", ""","minutes":9999""")));
        var read = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var reason in new[] { "n'y a pas accès", "déjà active", "Rien ne changerait", "Le délai va de" }) Assert.Contains(reason, read);

        cloud.Brain.Reads(key, ("list_rules", "{}"));
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(boss, "Quelles règles ?");
        read = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains("Grenier chaud", read);
        Assert.DoesNotContain("Berceau chaud", read);
        Assert.DoesNotContain("étrangère", read);

        // Une seule fiche par règle ; un administrateur ne touche qu'à ses lieux, un simple utilisateur à rien.
        Assert.Single(await ChangeAsync(boss, key, Demand(rule.Id, "suspend"), Demand(rule.Id, "delete")));
        var admin = await MemberAsync(boss, MemberRole.Administrator, place);
        Assert.Empty(await ChangeAsync(admin, key, Demand(away.Id, "delete")));
        var mine = Assert.Single(await ChangeAsync(admin, key, Demand(rule.Id, "suspend")));
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(boss, mine.Id)).StatusCode);
        var member = await MemberAsync(boss, MemberRole.User, place);
        Assert.Empty(await ChangeAsync(member, key, Demand(rule.Id, "suspend")));
        Assert.DoesNotContain(cloud.Brain.AskedWith(key)[^1].Options.Tools!, t => t.Name == "propose_rule_change");
        // Les règles, elles, se lisent à tout rôle, comme la page « Alertes ».
        Assert.Contains(cloud.Brain.AskedWith(key)[^1].Options.Tools!, t => t.Name == "list_rules");
        Assert.Equal(3, (await RulesAsync(boss)).Count(r => r.Enabled));
    }
}
