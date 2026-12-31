using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les lectures du compte : lieux, nombres, personnes, connexions, météo, et ce que l'assistant ne sait pas faire.</summary>
public partial class AssistantTests
{
    private async Task<Guid> PlaceAsync(HttpClient user, string name, Position? position = null) =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, position)))).Id;

    private static async Task<string> NewDeviceAsync(HttpClient user, Guid place, string name) =>
        (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)))).DeviceId;

    private Task LatestAsync(string device, string metric, double value) => cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At")
        SELECT "AccountId", "Id", {metric}, {value}, now() FROM "Devices" WHERE "Id" = {device}
        """));

    /// <summary>Ce que les lectures ont rendu, dans l'ordre où elles ont été demandées.</summary>
    private List<string> ResultsOf(string key) => [.. cloud.Brain.AskedWith(key)[^1].Messages.SelectMany(m => m.Contents)
        .OfType<Microsoft.Extensions.AI.FunctionResultContent>().Select(r => r.Result!.ToString()!)];

    [Fact]
    public async Task Les_pieces_se_lisent_et_se_cherchent_ampoules_comprises()
    {
        var (user, key, _) = await OpenAsync();
        var home = await PlaceAsync(user, "Maison");
        var kitchen = await ReadAsync<RoomView>(user.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "Cuisine")));
        var bedroom = await ReadAsync<RoomView>(user.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "Chambre de Zoé")));
        var gateway = await NewDeviceAsync(user, home, "Passerelle");
        await NewDeviceAsync(user, home, "Vanne");
        await LatestAsync(gateway, "temperature", 19.5);
        var contract = Kiwibi.Core.Catalog.DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(ElementRuleTests.Gateway)).Value;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == gateway).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Contract, contract)
            .SetProperty(d => d.Elements, new List<Kiwibi.Core.Catalog.Element> { new("lampe", "light", "Chevet", true, new() { ["on"] = "on" }) })));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(kitchen.Id));
        await user.PutAsJsonAsync($"/api/devices/{gateway}/room", new InRoomRequest(bedroom.Id, "lampe"));

        cloud.Brain.Reads(key, ("list_places", "{}"), ("list_devices", """{"search":"zoe"}"""), ("get_device", $$"""{"device":"{{gateway}}"}"""),
            ("latest_by_place", """{"measure":"temperature"}"""));
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(user, "Qu'y a-t-il dans la chambre de Zoé ?");

        var results = ResultsOf(key);
        Assert.Contains("{\"name\":\"Cuisine\",\"things\":1}", results[0]);
        Assert.Contains("\"total\":1", results[1]);   // la passerelle, par son ampoule ; pas la vanne
        Assert.All(results[1..3], r => Assert.Contains("\"elementRooms\":[{\"name\":\"Chevet\",\"room\":\"Chambre de Zoé\"}]", r));
        Assert.All(results[1..], r => Assert.Contains("\"room\":\"Cuisine\"", r));
    }

    [Fact]
    public async Task Les_lieux_et_les_nombres_d_appareils_sont_comptes_par_le_serveur()
    {
        var (user, key, _) = await OpenAsync();
        var salon = await PlaceAsync(user, "Salon", new Position(48.85, 2.35));
        var jardin = await PlaceAsync(user, "Jardin");
        await NewDeviceAsync(user, salon, "Lampe");
        await NewDeviceAsync(user, salon, "Sonde du salon");
        var probe = await NewDeviceAsync(user, jardin, "Sonde du jardin");
        await LatestAsync(probe, "temperature", 3.26);
        cloud.Brain.Reads(key, ("list_places", "{}"), ("count_devices", """{"place":"salon"}"""), ("count_devices", "{}"),
            ("latest_by_place", """{"measure":"temperature"}"""), ("count_devices", """{"place":"Grenier"}"""));
        cloud.Brain.Says(key, "Deux au salon.");

        var lines = await AskAsync(user, "Combien d'appareils au salon ?");

        var results = ResultsOf(key);
        Assert.Contains("\"name\":\"Salon\",\"hasPosition\":true,\"devices\":{\"total\":2,\"online\":0,\"offline\":2", results[0]);
        Assert.Contains("\"name\":\"Jardin\",\"hasPosition\":false,\"devices\":{\"total\":1", results[0]);
        Assert.DoesNotContain("48.85", results[0]);   // jamais la position elle-même
        Assert.StartsWith("""{"place":"Salon","all":{"total":2""", results[1]);
        Assert.Contains("\"all\":{\"total\":3", results[2]);
        Assert.Contains("\"byPlace\":[{\"place\":\"Jardin\"", results[2]);
        Assert.Contains("\"place\":\"Jardin\",\"average\":3.3", results[3]);
        Assert.Contains("n'y a pas accès", results[4]);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Places);
    }

    [Fact]
    public async Task Un_compte_ne_lit_rien_d_un_autre_meme_avec_ses_identifiants()
    {
        var (mine, key, _) = await OpenAsync();
        await NewDeviceAsync(mine, await PlaceAsync(mine, "Cuisine"), "Frigo");
        var email = $"{Guid.NewGuid():N}@example.com";
        var other = await cloud.NewUserAsync(email);
        var theirs = await PlaceAsync(other, "Villa secrète", new Position(43.3, 5.4));
        var device = await NewDeviceAsync(other, theirs, "Coffre secret");
        await LatestAsync(device, "temperature", 30);
        cloud.Brain.Reads(key, ("count_devices", $$"""{"place":"{{theirs}}"}"""), ("get_weather", $$"""{"place":"{{theirs}}"}"""),
            ("list_places", "{}"), ("list_users", "{}"), ("get_account", "{}"), ("latest_by_place", """{"measure":"temperature"}"""),
            ("list_sign_ins", """{"period":"today"}"""), ("get_device", $$"""{"device":"{{device}}"}"""));
        cloud.Brain.Says(key, "Rien.");

        await AskAsync(mine, "Et chez les autres ?");

        var sent = string.Join('\n', cloud.Brain.AskedWith(key).Select(a => a.Text));
        Assert.Contains("Cuisine", sent);
        Assert.DoesNotContain("Villa", sent);
        Assert.DoesNotContain("Coffre", sent);
        Assert.DoesNotContain(email, sent);
        Assert.DoesNotContain("30", ResultsOf(key)[5]);
        Assert.DoesNotContain(cloud.Weather.Asked, a => a.Latitude == 43.3);
    }

    [Fact]
    public async Task Un_simple_utilisateur_lit_les_noms_et_roles_mais_ni_adresses_ni_connexions()
    {
        var (boss, key, _) = await OpenAsync();
        var garage = await PlaceAsync(boss, "Garage");
        await NewDeviceAsync(boss, garage, "Porte");
        await NewDeviceAsync(boss, await PlaceAsync(boss, "Chambre"), "Réveil");
        var member = await MemberAsync(boss, MemberRole.User, garage);
        var reads = new[] { ("list_users", "{}"), ("list_sign_ins", """{"period":"today"}"""), ("count_devices", "{}"), ("get_account", "{}") };
        cloud.Brain.Reads(key, reads);
        cloud.Brain.Says(key, "Voilà.");

        await AskAsync(member, "Qui est là ?");

        var results = ResultsOf(key);
        Assert.Contains("\"role\":\"utilisateur\"", results[0]);
        Assert.Contains("réservés aux administrateurs", results[0]);
        Assert.DoesNotContain("@example.com", results[0]);
        Assert.Contains("réservées aux administrateurs", results[1]);
        Assert.Contains("\"all\":{\"total\":1", results[2]);
        Assert.DoesNotContain("Chambre", string.Join('\n', results));
        Assert.Contains("\"role\":\"utilisateur\",\"places\":[\"Garage\"],\"allPlaces\":false", results[3]);

        // Le super administrateur, lui, a les adresses et les connexions, mais jamais l'adresse IP. Ni une adresse ni un nom
        // ne part chez le service d'IA : le pseudonyme de la personne à leur place.
        cloud.Brain.Reads(key, reads);
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(boss, "Qui est là ?");
        results = ResultsOf(key);
        Assert.DoesNotContain("@example.com", results[0]);
        Assert.Matches("\"email\":\"P-[A-Z0-9]{6}\"", results[0]);
        Assert.Contains("\"byPerson\":[{\"person\":", results[1]);
        Assert.DoesNotContain("address", results[1], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", results[1]);
        Assert.Contains("\"all\":{\"total\":2", results[2]);
    }

    [Fact]
    public async Task La_meteo_d_un_lieu_part_avec_une_position_arrondie()
    {
        var (user, key, _) = await OpenAsync();
        var place = await PlaceAsync(user, "Potager", new Position(45.764043, 4.835659));
        await PlaceAsync(user, "Cave");
        cloud.Brain.Reads(key, ("get_weather", """{"place":"Potager","days":2}"""), ("get_weather", """{"place":"Cave"}"""));
        cloud.Brain.Says(key, "Il va pleuvoir.");

        var lines = await AskAsync(user, "Il va pleuvoir au potager ?");

        var results = ResultsOf(key);
        Assert.Contains("\"sky\":\"pluie\"", results[0]);
        Assert.Contains("\"sky\":\"ciel dégagé\",\"min\":-2.5", results[0]);
        Assert.Contains("Open-Meteo (CC BY 4.0)", results[0]);
        Assert.Contains((45.76, 4.84), cloud.Weather.Asked);
        Assert.DoesNotContain(cloud.Weather.Asked, a => a.Latitude == 45.764043);
        Assert.Contains("pas placé sur la carte", results[1]);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Weather && s.Label == "Open-Meteo, Potager");
        _ = place;
    }

    [Fact]
    public async Task Une_question_sans_outil_est_notee_sans_nom_ni_compte()
    {
        var (user, key, _) = await OpenAsync();
        var need = $"Nombre de mouvements PAR heure {Guid.NewGuid():N}.";
        var note = ("note_unanswered", $$"""{"topic":"events","need":"  {{need}} "}""");
        cloud.Brain.Reads(key, note, note, note, note);
        cloud.Brain.Says(key, "Je ne sais pas encore.");

        await AskAsync(user, "À quelle heure y a-t-il le plus de mouvements ?");

        var clean = need.TrimEnd('.').ToLowerInvariant();
        var saved = await cloud.QueryAsync(db => db.UnansweredQuestions.Where(q => q.Need == clean).ToListAsync());
        Assert.Equal(3, saved.Count);   // trois au plus par réponse
        Assert.All(saved, q => Assert.Equal((QuestionTopic.Events, "fr", null), (q.Topic, q.Language, q.HandledAt)));
        Assert.Contains("\"noted\":false", ResultsOf(key)[3]);
    }

    [Fact]
    public async Task Kiwa_se_presente_refuse_le_hors_sujet_et_connait_ses_outils()
    {
        var (user, key, _) = await OpenAsync();
        cloud.Brain.Says(key, "Bonjour, je suis Kiwa !");

        await AskAsync(user, "Qui es-tu ?");

        var asked = cloud.Brain.AskedWith(key)[^1];
        Assert.Contains("Tu t'appelles Kiwa", asked.Options.Instructions);
        Assert.Contains("culture générale", asked.Options.Instructions);
        string[] expected = ["list_places", "count_devices", "latest_by_place", "get_account", "list_users", "list_sign_ins", "get_weather", "note_unanswered"];
        Assert.All(expected, name => Assert.Contains(asked.Options.Tools!, t => t.Name == name));
    }
}
