using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Scenarios;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les scénarios que l'assistant prépare : rien n'est créé avant l'accord de la personne.</summary>
public partial class AssistantTests
{
    private static string Scenario(string device, string rest) => $$"""{"device":"{{device}}",{{rest}}}""";

    private static Task<AutomationsView> AutomationsAsync(HttpClient user) => ReadAsync<AutomationsView>(user.GetAsync("/api/automations"));

    [Fact]
    public async Task Un_scenario_propose_se_cree_une_seule_fois_avec_l_accord()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");
        var (_, other) = await CardAsync(user, "Montre");
        string Volume(int value) => $$$"""{"device":"{{{other}}}","command":"volume","values":{"value":{{{value}}}}}""";
        cloud.Brain.Reads(key, ("propose_scenario", Scenario(device,
            $$""" "kind":"offline","commands":[{{Volume(20)}}],"days":"12345","from":"22:00","to":"07:00" """)));
        cloud.Brain.Says(key, "Voici la fiche.");
        var done = (await AskAsync(user, "Si le compagnon disparaît la nuit, baisse le son"))[^1];

        var sheet = Assert.Single(done.Proposals!);
        var settings = sheet.Scenario!.Settings;
        Assert.Equal(("Hors ligne, Compagnon", AlertKind.Offline, 10), (settings.Name, settings.Kind, settings.Minutes));
        Assert.Equal(("12345", "22:00", "07:00", "Europe/Paris"), (settings.Only!.Days, settings.Only.From, settings.Only.To, settings.Only.TimeZone));
        Assert.Equal("20", Assert.Single(settings.Steps!).Data!["value"]);
        Assert.Equal(("Compagnon", "Montre"), (sheet.Scenario.Names[device], sheet.Scenario.Names[other]));
        Assert.Contains("\"created\":false", cloud.Brain.AskedWith(key)[^1].Text);
        Assert.Empty((await AutomationsAsync(user)).Scenarios);

        var answers = await Task.WhenAll(AcceptAsync(user, sheet.Id), AcceptAsync(user, sheet.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        Assert.Equal("Hors ligne, Compagnon", Assert.Single((await AutomationsAsync(user)).Scenarios).Name);
        Assert.Equal(0, await CommandsOfAsync(other));

        cloud.Brain.Says(key, "Oui.");
        await AskAsync(user, "C'est fait ?", done.Conversation);
        Assert.Contains("scénario créé par la personne", cloud.Brain.AskedWith(key)[^1].Text);
    }

    [Fact]
    public async Task Un_scenario_impossible_n_a_pas_de_fiche_et_l_assistant_en_apprend_la_raison()
    {
        var (user, key, _) = await OpenAsync();
        var (place, device) = await CardAsync(user, "Compagnon");
        var (_, closed) = await CardAsync(user, "Berceau");
        await user.PutAsJsonAsync($"/api/devices/{closed}", new DeviceRequest("Berceau", place, null, ForAssistant: false));
        string Off(string on, string command) => $$"""{"device":"{{on}}","command":"{{command}}"}""";
        cloud.Brain.Reads(key,
            ("propose_scenario", Scenario(device, $""" "kind":"offline","commands":[{Off(device, "shutdown")}] """)),
            ("propose_scenario", Scenario(device, $""" "kind":"offline","commands":[{Off(closed, "reboot")}] """)),
            ("propose_scenario", Scenario(closed, $""" "kind":"offline","commands":[{Off(device, "reboot")}] """)),
            ("propose_scenario", Scenario(device, """ "kind":"offline","commands":[] """)),
            // Hors ligne, elle ne peut pas redémarrer.
            ("propose_scenario", Scenario(device, $""" "kind":"offline","commands":[{Off(device, "reboot")}] """)),
            ("propose_scenario", Scenario(device, $""" "kind":"offline","commands":[{Off(device, "reboot")}],"returnThreshold":5 """)),
            ("propose_scenario", Scenario(device, $""" "kind":"measure","signal":"humidity","comparison":"above","threshold":70,"commands":[{Off(device, "reboot")}] """)));
        cloud.Brain.Says(key, "Impossible.");
        Assert.Empty((await AskAsync(user, "Automatise"))[^1].Proposals!);
        var told = cloud.Brain.AskedWith(key)[^1].Text;
        foreach (var reason in new[] { "sur la page de l'appareil", "n'y a pas accès", "Pour le retour", "puisqu'il sera hors ligne", "de 1 à 8 étapes", "n'envoie pas cela" }) Assert.Contains(reason, told);
    }

    [Fact]
    public async Task Un_utilisateur_ne_prepare_pas_de_scenario()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, device) = await CardAsync(boss, "Compagnon");
        var member = await MemberAsync(boss, MemberRole.User, place);
        cloud.Brain.Reads(key, ("propose_scenario", Scenario(device, $$""" "kind":"offline","commands":[{"device":"{{device}}","command":"reboot"}] """)));
        cloud.Brain.Says(key, "Non.");
        Assert.Empty((await AskAsync(member, "Automatise"))[^1].Proposals!);
        Assert.Contains("Cet outil n'existe pas", cloud.Brain.AskedWith(key)[^1].Text);
    }

    private Task<int> LocateAsync(Guid place) => cloud.QueryAsync(db => db.Places.IgnoreQueryFilters().Where(p => p.Id == place)
        .ExecuteUpdateAsync(s => s.SetProperty(p => p.Latitude, 48.85).SetProperty(p => p.Longitude, 2.35)));

    [Fact]
    public async Task Un_scenario_propose_peut_prevenir_quelqu_un_la_nuit()
    {
        var (user, key, _) = await OpenAsync();
        var (place, device) = await CardAsync(user, "Compagnon");
        await MemberAsync(user, MemberRole.User, place);
        var member = await cloud.QueryAsync(db => db.PlaceAccess.IgnoreQueryFilters().Where(a => a.PlaceId == place)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { u.Id, u.DisplayName, u.Pseudonym }).SingleAsync());
        var night = Scenario(device, $$""" "kind":"offline","night":true,"messages":[{"text":"{appareil} ne répond plus à {heure}","people":["me","{{member.Pseudonym}}"]}] """);
        cloud.Brain.Reads(key, ("propose_scenario", night));
        cloud.Brain.Says(key, "Impossible.");
        Assert.Empty((await AskAsync(user, "Préviens-nous la nuit"))[^1].Proposals!);
        Assert.Contains("n'a pas de position", cloud.Brain.AskedWith(key)[^1].Text);

        await LocateAsync(place);
        cloud.Brain.Reads(key, ("propose_scenario", night));
        cloud.Brain.Says(key, "Voici la fiche.");
        var sheet = Assert.Single((await AskAsync(user, "Préviens-nous la nuit"))[^1].Proposals!);
        var settings = sheet.Scenario!.Settings;
        Assert.Equal((true, null, "1234567"), (settings.Only!.Night, settings.Only.From, settings.Only.Days));
        var message = Assert.Single(settings.Steps!).Message!;
        Assert.Equal("{appareil} ne répond plus à {heure}", message.Text);
        Assert.Equal(2, message.People!.Length);
        Assert.Equal(member.DisplayName, sheet.Scenario.People[member.Id]);
        Assert.Equal(2, sheet.Scenario.People.Count);
        Assert.DoesNotContain(member.DisplayName, cloud.Brain.AskedWith(key)[^1].Text);

        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
        var made = Assert.Single((await AutomationsAsync(user)).Scenarios);
        Assert.True(made.Only!.Night);
        Assert.Equal(message.People, Assert.Single(made.Steps).Message!.People);
    }

    [Fact]
    public async Task Un_scenario_propose_attend_et_verifie_un_autre_appareil()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");
        var (_, other) = await CardAsync(user, "Montre");
        string Volume(int value, int after) => $$$"""{"device":"{{{other}}}","command":"volume","values":{"value":{{{value}}}},"afterMinutes":{{{after}}}}""";
        cloud.Brain.Reads(key,
            ("propose_scenario", Scenario(device, """ "kind":"offline","messages":[{"text":"Panne"}],"onlyIf":[{"device":"inconnu","signal":"temperature","comparison":"below","threshold":18}] """)),
            // Dans le désordre : l'attente se place d'elle-même.
            ("propose_scenario", Scenario(device,
                $$""" "kind":"offline","commands":[{{Volume(5, 10)}},{{Volume(20, 0)}}],"messages":[{"text":"Panne","afterMinutes":15}],"onlyIf":[{"device":"{{other}}","signal":"temperature","comparison":"below","threshold":18}] """)));
        cloud.Brain.Says(key, "Voici la fiche.");
        var sheet = Assert.Single((await AskAsync(user, "Baisse le son, puis encore dix minutes après"))[^1].Proposals!);
        Assert.Contains("n'y a pas accès", cloud.Brain.AskedWith(key)[^1].Text);
        var settings = sheet.Scenario!.Settings;
        Assert.Equal(["20", "10", "5", "5", "Panne"], settings.Steps!.Select(s => s.Wait?.ToString() ?? s.Message?.Text ?? s.Data!["value"]));
        Assert.Equal(new ScenarioCondition(other, AlertKind.Measure, "temperature", Comparison.Below, 18), Assert.Single(settings.Conditions!));
        Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
        Assert.Equal(5, Assert.Single((await AutomationsAsync(user)).Scenarios).Steps.Length);
    }

    [Fact]
    public async Task Un_message_au_retour_se_propose_et_une_personne_sans_acces_est_refusee()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Compagnon");
        cloud.Brain.Reads(key,
            ("propose_scenario", Scenario(device, """ "kind":"offline","messages":[{"text":"Panne","people":["Inconnue"]}] """)),
            ("propose_scenario", Scenario(device, """ "kind":"offline","messages":[{"text":"Il fait {valeur}"}] """)),
            ("propose_scenario", Scenario(device, """ "kind":"offline","messages":[{"text":"Panne"}] """)));
        cloud.Brain.Says(key, "Voici la fiche.");
        var sheet = Assert.Single((await AskAsync(user, "Préviens tout le monde"))[^1].Proposals!);
        Assert.Null(Assert.Single(sheet.Scenario!.Settings.Steps!).Message!.People);
        Assert.Empty(sheet.Scenario.People);
        var told = cloud.Brain.AskedWith(key)[^1].Text;
        Assert.Contains("n'a pas accès au lieu de cet appareil", told);
        Assert.Contains("que si le scénario suit une mesure", told);
    }

    [Fact]
    public async Task Les_lumieres_d_une_piece_se_proposent_et_restent_ouvertes_a_l_assistant()
    {
        var (user, key, _) = await OpenAsync();
        var (place, lamp) = await CardAsync(user, "Lampe");
        var (_, other) = await CardAsync(user, "Montre");
        var room = (await ReadAsync<Kiwibi.Application.Places.RoomView>(user.PostAsJsonAsync("/api/rooms", new RoomRequest(place, "Coin lecture")))).Id;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == lamp).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.RoomId, room).SetProperty(d => d.Category, "light").SetProperty(d => d.Capabilities, new[] { "switch" })));
        const string where = """ "place":"salon de lampe","room":"coin lecture" """;
        cloud.Brain.Reads(key,
            ("propose_room_schedule", $$"""{ {{where}},"on":false,"time":"23:00","days":"1234567"}"""),
            ("propose_room_schedule", """{"place":"Salon de Lampe","room":"Grenier","on":false,"time":"23:00","days":"1234567"}"""),
            ("propose_scenario", Scenario(other, $$""" "kind":"offline","lights":[{ {{where}},"on":true}] """)),
            ("propose_alert_rule", $$"""{ {{where}},"kind":"offline"}"""));
        cloud.Brain.Says(key, "Voici les fiches.");
        var sheets = (await AskAsync(user, "Éteins le coin lecture à 23 h"))[^1].Proposals!;
        Assert.Equal(3, sheets.Count());
        Assert.Contains("Cette pièce n'existe pas dans ce lieu.", cloud.Brain.AskedWith(key)[^1].Text);

        var command = sheets[0].Command!;
        Assert.Equal(("Coin lecture", "off", new RoomTarget(place, room), 3), (sheets[0].Target, command.Data["lights"], command.Room, command.Upcoming.Count));
        Assert.Equal(["Lampe"], command.Lights!);
        Assert.Equal(new RoomTarget(place, room), Assert.Single(sheets[1].Scenario!.Settings.Steps!).Room);
        Assert.Equal((room, "Hors ligne, Coin lecture"), (sheets[2].Rule!.RoomId!.Value, sheets[2].Rule!.Name));
        foreach (var sheet in sheets) Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
        var made = await AutomationsAsync(user);
        Assert.Equal((null, new RoomTarget(place, room)), (Assert.Single(made.Schedules).DeviceId, made.Schedules[0].Room));
        Assert.Single(made.Scenarios);
        Assert.Equal(0, await CommandsOfAsync(lamp));

        // Une lumière fermée à l'assistant ferme sa pièce.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == lamp).ExecuteUpdateAsync(s => s.SetProperty(d => d.ForAssistant, false)));
        cloud.Brain.Reads(key, ("propose_room_schedule", $$"""{ {{where}},"on":false,"time":"22:00","days":"1234567"}"""));
        cloud.Brain.Says(key, "Impossible.");
        Assert.Empty((await AskAsync(user, "Et à 22 h"))[^1].Proposals!);
        Assert.Contains("n'est pas ouverte à l'assistant", cloud.Brain.AskedWith(key)[^1].Text);
    }
}
