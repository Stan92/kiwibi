using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Scenes;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les ambiances que l'assistant lit et prépare : rien n'est lancé avant l'accord de la personne.</summary>
public partial class AssistantTests
{
    private static async Task<Guid> SceneAsync(HttpClient user, Guid place, string name, string device) =>
        (await ReadAsync<SceneView>(user.PostAsJsonAsync("/api/scenes", new SceneRequest(place, name, "film", [new ScenarioStep(device, "switch", new() { ["state"] = "on" })])))).Id;

    /// <summary>Une prise éteinte, que Kiwibi croit en ligne ou non.</summary>
    private Task<int> PlugAsync(string device, bool online) => cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device)
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.Capabilities, new[] { "switch" }).SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off" })
            .SetProperty(d => d.Online, online)));

    [Fact]
    public async Task Une_ambiance_se_lit_et_ne_part_qu_avec_l_accord()
    {
        var (user, key, _) = await OpenAsync();
        var (place, plug) = await CardAsync(user, "Prise du sapin");
        await PlugAsync(plug, online: true);
        await SceneAsync(user, place, "Soirée film", plug);
        cloud.Brain.Reads(key, ("list_scenes", "{}"), ("propose_scene", """{"scene":"soirée FILM"}"""), ("propose_scene", """{"scene":"Soirée film"}"""));
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Lance la soirée film"))[^1];

        var told = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains("\"name\":\"Soirée film\"", told);
        Assert.Contains("\"device\":\"Prise du sapin\"", told);
        Assert.Contains("\"launched\":false", told);
        Assert.Contains(done.Sources!, s => s.Kind == AiSourceKind.Scenes);
        // Demandée deux fois, une seule fiche.
        var sheet = Assert.Single(done.Proposals!);
        Assert.Equal(("Soirée film", ProposalState.Pending), (sheet.Target, sheet.State));
        Assert.Equal("Prise du sapin", Assert.Single(sheet.Command!.Changes!));
        Assert.Empty(sheet.Command.Missed!);
        Assert.Equal(0, await CommandsOfAsync(plug));

        var answers = await Task.WhenAll(AcceptAsync(user, sheet.Id), AcceptAsync(user, sheet.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        var accepted = await ReadAsync<ProposalView>(Task.FromResult(answers.Single(a => a.IsSuccessStatusCode)));
        Assert.Equal("Prise du sapin", Assert.Single(accepted.Command!.Run!.Lines).Name);
        Assert.Equal(1, await CommandsOfAsync(plug));

        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est fait ?", done.Conversation);
        Assert.Contains("ambiance lancée par la personne", cloud.Brain.AskedWith(key)[^1].Text);
    }

    [Fact]
    public async Task Une_ambiance_attend_l_accord_meme_si_les_commandes_partent_seules()
    {
        var (user, key, _) = await OpenAsync();
        var (place, plug) = await CardAsync(user, "Prise");
        await PlugAsync(plug, online: true);
        await SceneAsync(user, place, "Matin", plug);
        (await user.PutAsJsonAsync("/api/ai/choices", new SetAssistantChoices(false, AutoSend: true))).EnsureSuccessStatusCode();
        cloud.Brain.Reads(key, ("propose_scene", """{"scene":"Matin"}"""));
        cloud.Brain.Says(key, "Voici la fiche.");
        Assert.Equal(ProposalState.Pending, Assert.Single((await AskAsync(user, "Lance le matin"))[^1].Proposals!).State);
        Assert.Equal(0, await CommandsOfAsync(plug));
    }

    [Fact]
    public async Task Le_mode_de_la_maison_n_est_lu_que_si_le_lieu_le_montre()
    {
        var (user, key, _) = await OpenAsync();
        var (place, _) = await CardAsync(user, "Prise");
        async Task<string> TellAsync(bool shown)
        {
            (await user.PutAsJsonAsync($"/api/modes/{place}/settings", new { enabled = true, forAssistant = shown })).EnsureSuccessStatusCode();
            (await user.PostAsJsonAsync($"/api/modes/{place}", new { mode = "away" })).EnsureSuccessStatusCode();
            cloud.Brain.Reads(key, ("list_house_modes", "{}"), ("list_scenarios", "{}"));
            cloud.Brain.Says(key, "Voilà.");
            await AskAsync(user, "La maison est en quel mode ?");
            return cloud.Brain.AskedWith(key)[^1].Text;
        }
        (await user.PutAsJsonAsync($"/api/modes/{place}/settings", new { enabled = true })).EnsureSuccessStatusCode();
        (await user.PostAsJsonAsync("/api/scenarios", new
        {
            name = "Quand je pars", kind = "mode", placeId = place, state = "away", enabled = true, minutes = 0,
            steps = new[] { new { message = new { text = "Bonne route" } } },
        })).EnsureSuccessStatusCode();

        var closed = await TellAsync(shown: false);
        Assert.Contains("confidentiel", closed);
        Assert.DoesNotContain("\"mode\":\"away\"", closed);
        Assert.DoesNotContain("Quand je pars", closed);
        var open = await TellAsync(shown: true);
        Assert.Contains("\"mode\":\"away\"", open);
        Assert.Contains("\"houseModeBecomes\":\"away\"", open);
    }

    [Fact]
    public async Task Une_ambiance_se_programme_et_entre_dans_un_scenario()
    {
        var (user, key, _) = await OpenAsync();
        var (place, plug) = await CardAsync(user, "Prise");
        await PlugAsync(plug, online: false);
        var scene = await SceneAsync(user, place, "Bonne nuit", plug);
        cloud.Brain.Reads(key,
            // Un jour sans heure : demande incomplète.
            ("propose_scene", """{"scene":"Bonne nuit","days":"1234567"}"""),
            ("propose_scene", """{"scene":"Bonne nuit","time":"23:00","days":"1234567"}"""),
            ("propose_scenario", Scenario(plug, """ "kind":"online","scenes":[{"scene":"Bonne nuit","afterMinutes":5}] """)));
        cloud.Brain.Says(key, "Voici les fiches.");
        var sheets = (await AskAsync(user, "Bonne nuit tous les soirs à 23 h"))[^1].Proposals!.ToList();
        Assert.Contains("Donne une heure", cloud.Brain.AskedWith(key)[^1].Text);
        Assert.Equal(2, sheets.Count);
        Assert.Equal(((Guid?)scene, 3, null), (sheets[0].Command!.Scene, sheets[0].Command!.Upcoming.Count, sheets[0].Command!.Changes));
        Assert.Equal(new int?[] { 5, null }, sheets[1].Scenario!.Settings.Steps!.Select(s => s.Wait));
        Assert.Equal(scene, sheets[1].Scenario!.Settings.Steps![1].Scene);
        foreach (var sheet in sheets) Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
        var made = await AutomationsAsync(user);
        Assert.Equal(scene, Assert.Single(made.Schedules).Scene);
        Assert.Single(made.Scenarios);
        Assert.Equal(0, await CommandsOfAsync(plug));
    }

    [Fact]
    public async Task Une_ambiance_fermee_inconnue_ou_ambigue_n_a_pas_de_fiche()
    {
        var (user, key, _) = await OpenAsync();
        var (home, plug) = await CardAsync(user, "Prise");
        var (other, second) = await CardAsync(user, "Berceau");
        await PlugAsync(plug, online: true);
        await PlugAsync(second, online: true);
        await SceneAsync(user, home, "Fête", plug);
        await SceneAsync(user, other, "Fête", second);
        await SceneAsync(user, other, "Sieste", second);
        await user.PutAsJsonAsync($"/api/devices/{second}", new DeviceRequest("Berceau", other, null, ForAssistant: false));
        cloud.Brain.Reads(key, ("propose_scene", """{"scene":"Fête"}"""), ("propose_scene", """{"scene":"Inconnue"}"""), ("propose_scene", """{"scene":"Sieste"}"""), ("list_scenes", "{}"));
        cloud.Brain.Says(key, "Impossible.");
        Assert.Empty((await AskAsync(user, "Lance la fête"))[^1].Proposals!);
        var told = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var reason in new[] { "Plusieurs ambiances portent ce nom", "Cette ambiance n'existe pas", "n'est pas ouvert à l'assistant" }) Assert.Contains(reason, told);
        Assert.DoesNotContain("\"device\":\"Berceau\"", told);
        Assert.Contains("un appareil fermé à l'assistant", told);

        // Un simple utilisateur sait lesquelles existent, pas ce qu'elles règlent, et n'a pas de fiche.
        var member = await MemberAsync(user, MemberRole.User, home);
        cloud.Brain.Reads(key, ("list_scenes", "{}"), ("propose_scene", """{"scene":"Fête"}"""));
        cloud.Brain.Says(key, "Sur l'accueil.");
        Assert.Empty((await AskAsync(member, "Lance la fête"))[^1].Proposals!);
        told = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains("\"total\":1", told);
        Assert.DoesNotContain("\"sets\":[", told);
        Assert.Contains("Cet outil n'existe pas", told);
    }
}
