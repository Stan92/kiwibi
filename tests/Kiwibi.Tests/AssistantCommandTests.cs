using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sky;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

public class OrderStateTests
{
    private static OrderParameter Parameter(string code, ParameterKind kind, string? from = null) => new(code, code, kind, true, null, null, [], null, from);

    [Fact]
    public void Un_reglage_se_lit_dans_l_etat_de_la_carte()
    {
        var volume = new Order("volume", "Volume", 30, true, [Parameter("value", ParameterKind.Number)]);
        var alarm = new Order("alarm", "Réveil", 30, true, [Parameter("state", ParameterKind.Switch), Parameter("time", ParameterKind.Time)]);
        var state = new Dictionary<string, string> { ["volume"] = "40", ["alarm_time"] = "07:30" };

        Assert.Equal(new Dictionary<string, string> { ["value"] = "40" }, volume.Current(state));
        Assert.Equal(new Dictionary<string, string> { ["time"] = "07:30" }, alarm.Current(state));
        Assert.Empty(volume.Current(new Dictionary<string, string>()));
    }

    [Fact]
    public void Les_choix_annonces_par_la_carte_remplacent_le_texte_libre()
    {
        var station = new Order("radio_station", "Station", 30, true, [Parameter("value", ParameterKind.Text, "stations")]);

        var known = station.WithChoices(new Dictionary<string, string> { ["stations"] = "FIP\thttp://a\nFIP\thttp://b\n\nNova" });
        Assert.Equal(["FIP", "Nova"], known.Parameters[0].Choices.Select(c => c.Code));
        Assert.NotNull(known.Read(new Dictionary<string, string> { ["value"] = "Inconnue" }).Error);
        Assert.Equal(ParameterKind.Text, station.WithChoices(new Dictionary<string, string>()).Parameters[0].Kind);
    }
}

/// <summary>Les commandes que l'assistant prépare : rien ne part avant l'accord de la personne.</summary>
public partial class AssistantTests
{
    /// <summary>Un appareil qui annonce ces commandes et ces réglages, sans vraie carte derrière.</summary>
    private async Task<(Guid Place, string Device)> CardAsync(HttpClient user, string name, bool online = true)
    {
        var (place, device) = await DeviceAsync(user, $"Salon de {name}", name);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Online, online).SetProperty(d => d.LastSeenAt, DateTimeOffset.UtcNow)
            .SetProperty(d => d.Capabilities, new[] { "volume", "alarm", "notify", "reboot", "shutdown", "drawing", "radio_station", Order.Unlink })
            .SetProperty(d => d.State, new Dictionary<string, string>
            {
                ["volume"] = "40", ["alarm_enabled"] = "off", ["alarm_time"] = "07:30", ["notify"] = "texte secret",
                ["radio_stations"] = "FIP\thttp://exemple/fip\nNova\thttp://exemple/nova", ["radio_station"] = "FIP",
            })));
        return (place, device);
    }

    private static string Command(string device, string command, string values = "{}") =>
        $$"""{"device":"{{device}}","command":"{{command}}","values":{{values}}}""";

    private async Task<(Guid Conversation, ProposalView[] Proposals)> PrepareAsync(HttpClient user, string key, params string[] demands)
    {
        cloud.Brain.Reads(key, [.. demands.Select(d => ("propose_command", d))]);
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Règle l'appareil"))[^1];
        Assert.Equal("done", done.Type);
        return (done.Conversation!.Value, done.Proposals!);
    }

    private Task<int> CommandsOfAsync(string device) => cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().CountAsync(c => c.DeviceId == device));

    [Fact]
    public async Task Une_commande_proposee_ne_part_qu_avec_l_accord_et_se_suit_jusqu_a_la_reponse_de_la_carte()
    {
        var (user, key, _) = await OpenAsync();
        var place = (await ReadAsync<Application.Places.PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place, null)));
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Capabilities.Contains("switch"), "l'annonce de la carte");

        var (conversation, proposals) = await PrepareAsync(user, key, Command(access.DeviceId, "switch", """{"state":true}"""));

        var sheet = Assert.Single(proposals);
        Assert.Equal((ProposalState.Pending, "Lampe", (ProposedRule?)null), (sheet.State, sheet.Target, sheet.Rule));
        Assert.Equal(("switch", "on", "off", true, false),
            (sheet.Command!.Type, sheet.Command.Data["state"], sheet.Command.Current["state"], sheet.Command.Online, sheet.Command.Expired));
        Assert.Equal(0, await CommandsOfAsync(access.DeviceId));
        Assert.Contains("\"sent\":false", cloud.Brain.AskedWith(key)[^1].Text);

        // Deux appuis en même temps : une seule commande.
        var answers = await Task.WhenAll(AcceptAsync(user, sheet.Id), AcceptAsync(user, sheet.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<ProposalView>(user.GetAsync($"/api/ai/proposals/{sheet.Id}"))).Command!.Sent?.Status == CommandStatus.Done, "la réponse de la carte");
        Assert.Equal(1, await CommandsOfAsync(access.DeviceId));

        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est fait ?", conversation);
        Assert.Contains("commande envoyée par la personne, faite", cloud.Brain.AskedWith(key)[^1].Text);
    }

    [Fact]
    public async Task Les_commandes_se_lisent_sans_les_textes_de_la_carte_ni_celles_qui_ne_se_proposent_pas()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");
        cloud.Brain.Reads(key, ("list_commands", $$"""{"device":"{{device}}"}"""));
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(user, "Que sait-il faire ?");

        var read = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var shown in new[] { "\"volume\"", "\"current\":\"40\"", "\"max\":100", "\"reboot\"", "\"FIP\"", "\"Nova\"", "\"notify\"" }) Assert.Contains(shown, read);
        foreach (var hidden in new[] { "shutdown", "drawing", "unlink", "texte secret", "http://exemple" }) Assert.DoesNotContain(hidden, read);

        // Sans appareil : qui sait faire quoi, sans les valeurs.
        var (place, closed) = await CardAsync(user, "Berceau");
        await user.PutAsJsonAsync($"/api/devices/{closed}", new DeviceRequest("Berceau", place, null, ForAssistant: false));
        cloud.Brain.Reads(key, ("list_commands", "{}"));
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(user, "Qui a un réveil ?");
        var all = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var shown in new[] { device, "\"Compagnon\"", "\"Volume\"", "\"Réveil\"" }) Assert.Contains(shown, all);
        foreach (var hidden in new[] { closed, "Berceau", "07:30", "Éteindre" }) Assert.DoesNotContain(hidden, all);
    }

    [Fact]
    public async Task Une_commande_partielle_garde_les_valeurs_actuelles_et_une_commande_impossible_n_a_pas_de_fiche()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");

        var (_, sheets) = await PrepareAsync(user, key, Command(device, "alarm", """{"enabled":"on"}"""), Command(device, "volume", """{"value":55}"""),
            Command(device, "volume", """{"value":"55"}"""), Command(device, "radio_station", """{"value":"nova"}"""), Command(device, "reboot"));
        Assert.Equal(3, sheets.Length);   // trois au plus, et une seule pour deux demandes identiques
        Assert.Equal(("on", "07:30"), (sheets[0].Command!.Data["enabled"], sheets[0].Command!.Data["time"]));
        Assert.Equal("55", sheets[1].Command!.Data["value"]);
        Assert.Equal("Nova", sheets[2].Command!.Data.Values.Single());

        Assert.Empty((await PrepareAsync(user, key, Command(device, "volume", """{"value":400}"""), Command(device, "volume", """{"niveau":4}"""),
            Command(device, "radio_station", """{"value":"Inconnue"}"""), Command(device, "shutdown"), Command(device, "drawing", """{"strokes":"1"}"""),
            Command(device, Order.Unlink), Command(device, "take_photo"))).Proposals);
        var refused = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var reason in new[] { "hors limites", "pas de valeur « niveau »", "choix inconnu", "sur la page de l'appareil", "n'a pas cette commande" }) Assert.Contains(reason, refused);
        Assert.Equal(0, await CommandsOfAsync(device));
    }

    [Fact]
    public async Task Une_fiche_de_commande_perime_et_reste_utilisable_si_la_carte_etait_hors_ligne()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon", online: false);
        var sheet = (await PrepareAsync(user, key, Command(device, "volume", """{"value":55}"""))).Proposals[0];
        Assert.False(sheet.Command!.Online);

        var refused = await AcceptAsync(user, sheet.Id);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("hors ligne", await refused.Content.ReadAsStringAsync());
        Assert.Equal(ProposalState.Pending, (await ReadAsync<ProposalView>(user.GetAsync($"/api/ai/proposals/{sheet.Id}"))).State);

        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, true)));
        await cloud.QueryAsync(db => db.AiProposals.IgnoreQueryFilters().Where(p => p.Id == sheet.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-11))));
        var late = await AcceptAsync(user, sheet.Id);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains("trop ancienne", await late.Content.ReadAsStringAsync());
        Assert.True((await ReadAsync<ProposalView>(user.GetAsync($"/api/ai/proposals/{sheet.Id}"))).Command!.Expired);
        Assert.Equal(0, await CommandsOfAsync(device));
    }

    [Fact]
    public async Task Seul_un_administrateur_propose_et_envoie_et_chacun_les_siennes()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, device) = await CardAsync(boss, "Compagnon");
        var (_, elsewhere) = await CardAsync(boss, "Chambre fermée");
        var member = await MemberAsync(boss, MemberRole.User, place);
        var admin = await MemberAsync(boss, MemberRole.Administrator, place);

        Assert.Empty((await PrepareAsync(member, key, Command(device, "volume", """{"value":55}"""))).Proposals);
        Assert.Contains("Cet outil n'existe pas", cloud.Brain.AskedWith(key)[^1].Text);

        var (_, sheets) = await PrepareAsync(admin, key, Command(device, "volume", """{"value":55}"""), Command(elsewhere, "volume", """{"value":55}"""));
        var mine = Assert.Single(sheets).Id;
        Assert.Contains("n'y a pas accès", cloud.Brain.AskedWith(key)[^1].Text);
        Assert.Equal(HttpStatusCode.NotFound, (await boss.GetAsync($"/api/ai/proposals/{mine}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(boss, mine)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AcceptAsync(member, mine)).StatusCode);
        Assert.Equal(0, await CommandsOfAsync(device));

        // Fermé à l'assistant : plus aucune commande ne s'y prépare.
        await boss.PutAsJsonAsync($"/api/devices/{device}", new DeviceRequest("Compagnon", place, null, ForAssistant: false));
        Assert.Empty((await PrepareAsync(admin, key, Command(device, "volume", """{"value":55}"""))).Proposals);
    }

    [Fact]
    public async Task Une_personne_peut_laisser_partir_ses_commandes_sans_accord_si_le_compte_le_permet()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");
        var (_, asleep) = await CardAsync(user, "Veilleuse", online: false);
        Assert.Equal((false, true), (await ReadAsync<AiStatus>(user.GetAsync("/api/ai"))) is var status ? (status.AutoSend, status.AutoSendAllowed) : default);

        // Par défaut, rien ne part.
        Assert.Equal(ProposalState.Pending, (await PrepareAsync(user, key, Command(device, "volume", """{"value":55}"""))).Proposals[0].State);
        Assert.Equal(0, await CommandsOfAsync(device));

        Assert.True((await user.PutAsJsonAsync("/api/ai/choices", new SetAssistantChoices(false, AutoSend: true))).IsSuccessStatusCode);
        var (conversation, sheets) = await PrepareAsync(user, key,
            Command(device, "volume", """{"value":60}"""), Command(device, "reboot"), Command(asleep, "volume", """{"value":60}"""));
        Assert.Contains("\"automatic\":true", cloud.Brain.AskedWith(key)[^1].Text);
        // Envoyée par le même chemin que le bouton ; avec un avertissement ou hors ligne, elle attend l'accord.
        Assert.Equal((ProposalState.Accepted, true), (sheets[0].State, sheets[0].Command!.Automatic));
        Assert.NotNull(sheets[0].Command!.Sent);
        Assert.Equal([ProposalState.Pending, ProposalState.Pending], sheets[1..].Select(s => s.State));
        Assert.Equal(1, await CommandsOfAsync(device));
        Assert.Equal(0, await CommandsOfAsync(asleep));
        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est parti ?", conversation);
        Assert.Contains("commande envoyée automatiquement", cloud.Brain.AskedWith(key)[^1].Text);

        // Le super administrateur l'interdit pour tout le compte : le choix de la personne ne sert plus.
        var admin = await MemberAsync(user, MemberRole.Administrator, (await CardAsync(user, "Lampe")).Place);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync("/api/ai/auto-send", new AllowAutoSend(false))).StatusCode);
        Assert.True((await user.PutAsJsonAsync("/api/ai/auto-send", new AllowAutoSend(false))).IsSuccessStatusCode);
        Assert.False((await ReadAsync<AiStatus>(user.GetAsync("/api/ai"))).AutoSendAllowed);
        Assert.Equal(ProposalState.Pending, (await PrepareAsync(user, key, Command(device, "volume", """{"value":65}"""))).Proposals[0].State);
        Assert.Equal(1, await CommandsOfAsync(device));
    }

    [Fact]
    public async Task Une_commande_proposee_pour_une_duree_remet_ensuite_la_valeur_d_avant()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");
        cloud.Brain.Reads(key, ("list_commands", $$"""{"device":"{{device}}"}"""));
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(user, "Que sait-il faire pour un temps ?");
        Assert.Contains("\"forDuration\":true", cloud.Brain.AskedWith(key)[^1].Text);

        var (_, sheets) = await PrepareAsync(user, key, """{"device":"{{device}}","command":"volume","values":{"value":70},"minutes":20}""".Replace("{{device}}", device),
            """{"device":"{{device}}","command":"notify","values":{"text":"Bonjour"},"minutes":20}""".Replace("{{device}}", device),
            """{"device":"{{device}}","command":"volume","values":{"value":40},"minutes":20}""".Replace("{{device}}", device));
        var sheet = Assert.Single(sheets);
        Assert.Equal((20, "70"), (sheet.Command!.Minutes, sheet.Command.Data["value"]));
        var told = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var reason in new[] { "\"minutes\":20", "pas pour une durée", "déjà cette valeur" }) Assert.Contains(reason, told);

        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
        var end = await cloud.QueryAsync(db => db.Schedules.IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.DeviceId == device));
        Assert.Equal(("40", "70"), (end.Data["value"], end.Undoes!["value"]));
        Assert.InRange(end.NextAt!.Value, DateTimeOffset.UtcNow.AddMinutes(19), DateTimeOffset.UtcNow.AddMinutes(21));
    }

    [Fact]
    public async Task Une_commande_proposee_peut_suivre_le_soleil()
    {
        var (user, key, _) = await OpenAsync();
        var (place, device) = await CardAsync(user, "Compagnon");
        string At(string when) => $$"""{"device":"{{device}}","command":"volume","values":{"value":20},"days":"1234567",{{when}}}""";
        cloud.Brain.Reads(key, ("propose_schedule", At(""" "sun":"set" """)));
        cloud.Brain.Says(key, "Impossible.");
        Assert.Empty((await AskAsync(user, "Au coucher du soleil"))[^1].Proposals!);
        Assert.Contains("n'a pas de position", cloud.Brain.AskedWith(key)[^1].Text);

        await LocateAsync(place);
        cloud.Brain.Reads(key, ("propose_schedule", At(""" "sun":"set","time":"22:00" """)), ("propose_schedule", At(""" "sun":"set","sunOffset":-300 """)),
            ("propose_schedule", At(""" "sun":"set","sunOffset":-30 """)));
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Une demi-heure avant le coucher du soleil"))[^1];
        var sheet = Assert.Single(done.Proposals!);
        Assert.Equal((SunEvent.Set, -30, false), (sheet.Command!.When!.Sun!.Value, sheet.Command.When.SunOffset, sheet.Command.Expired));
        Assert.Equal(3, sheet.Command.Upcoming.Count);
        var told = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var text in new[] { "pas les deux", "deux heures au plus" }) Assert.Contains(text, told);

        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
        var planned = await cloud.QueryAsync(db => db.Schedules.IgnoreQueryFilters().Where(s => s.DeviceId == device).SingleAsync());
        Assert.Equal((SunEvent.Set, -30, sheet.Command.Upcoming[0]), (planned.Sun!.Value, planned.SunOffset, planned.NextAt!.Value));

        cloud.Brain.Reads(key, ("list_commands", $$"""{"device":"{{device}}"}"""));
        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est programmé ?", done.Conversation);
        Assert.Contains("\"minutesAfter\":-30", cloud.Brain.AskedWith(key)[^1].Text);
    }

    [Fact]
    public async Task Une_commande_proposee_pour_plus_tard_montre_ses_prochaines_dates_et_se_programme_avec_l_accord()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon", online: false);
        cloud.Brain.Reads(key, ("propose_schedule", $$"""{"device":"{{device}}","command":"volume","values":{"value":20},"time":"22:00","days":"1234567"}"""),
            ("propose_schedule", $$"""{"device":"{{device}}","command":"volume","values":{"value":20},"time":"22:00","date":"2020-01-01"}"""),
            ("propose_schedule", $$"""{"device":"{{device}}","command":"shutdown","time":"22:00","days":"1"}"""));
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Baisse le son tous les soirs à 22 h"))[^1];
        var sheet = Assert.Single(done.Proposals!);
        Assert.Equal(("1234567", "22:00", "Europe/Paris", false), (sheet.Command!.When!.Days, sheet.Command.When.Time, sheet.Command.When.TimeZone, sheet.Command.Expired));
        Assert.Equal(3, sheet.Command.Upcoming.Count);
        var told = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var text in new[] { "\"scheduled\":false", "22h00", "Cette date est passée", "sur la page de l'appareil" }) Assert.Contains(text, told);
        Assert.Equal(0, await PlannedAsync(device));

        // Retrouvée plus tard, elle sert encore ; hors ligne aussi. Deux appuis : une seule programmation.
        await cloud.QueryAsync(db => db.AiProposals.IgnoreQueryFilters().Where(p => p.Id == sheet.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTimeOffset.UtcNow.AddHours(-5))));
        var answers = await Task.WhenAll(AcceptAsync(user, sheet.Id), AcceptAsync(user, sheet.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(1, await PlannedAsync(device));
        Assert.Equal(0, await CommandsOfAsync(device));

        cloud.Brain.Reads(key, ("list_commands", $$"""{"device":"{{device}}"}"""));
        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est programmé ?", done.Conversation);
        told = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains("programmée par la personne", told);
        Assert.Contains("\"time\":\"22:00\"", told);
    }

    private Task<int> PlannedAsync(string device) => cloud.QueryAsync(db => db.Schedules.IgnoreQueryFilters().CountAsync(s => s.DeviceId == device));
}
