using System.Net.Http.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Walls;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Photos sans image, navigateurs de la personne, consommation de l'IA.</summary>
public partial class AssistantTests
{
    private Task PhotoAsync(string device, string signal, TimeSpan ago, Dictionary<string, string> data) => AsAccountOfAsync(device, db =>
    {
        var at = DateTimeOffset.UtcNow - ago;
        var reported = new DeviceEvent { DeviceId = device, Type = EventType.Reported, Signal = signal, Data = data, At = at };
        db.Events.Add(reported);
        db.Photos.Add(new Photo { EventId = reported.Id, DeviceId = device, At = at, Signal = signal, Content = [1, 2, 3] });
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Les_photos_se_lisent_sans_image_et_ce_qui_est_ferme_ne_se_compte_pas()
    {
        var (boss, key, _) = await OpenAsync();
        var garden = await PlaceAsync(boss, "Jardin");
        var camera = await NewDeviceAsync(boss, garden, "Caméra du jardin");
        var door = await NewDeviceAsync(boss, garden, "Caméra de l'entrée");
        await PhotoAsync(camera, "person", TimeSpan.FromHours(1), new() { ["score"] = "70", ["server_score"] = "12" });
        await PhotoAsync(camera, "person", TimeSpan.FromHours(2), new() { ["score"] = "55", ["refuted"] = "yes" });
        await PhotoAsync(camera, "motion", TimeSpan.FromHours(3), new() { ["score"] = "20" });
        await PhotoAsync(door, "person", TimeSpan.FromHours(1), new() { ["score"] = "90" });
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == door)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Closed, new[] { "person" })));
        var member = await MemberAsync(boss, MemberRole.User, garden);
        cloud.Brain.Reads(key, ("list_photos", """{"period":"last_24_hours"}"""),
            ("list_photos", $$"""{"period":"last_24_hours","device":"{{camera}}","kind":"person"}"""),
            ("list_photos", $$"""{"period":"last_24_hours","device":"{{door}}","kind":"person"}"""));
        cloud.Brain.Says(key, "Voilà.");

        var lines = await AskAsync(member, "Combien de photos de personne aujourd'hui ?");

        var results = ResultsOf(key);
        Assert.Contains("\"total\":3", results[0]);   // pas celle de l'entrée : ses personnes sont fermées
        Assert.Contains("\"cardScore\":\"70\",\"serverScore\":\"12\"", results[0]);
        Assert.Contains("\"notAPerson\":true", results[0]);
        Assert.Contains("\"confidential\":[", results[0]);
        Assert.DoesNotContain("\"90\"", results[0]);
        Assert.DoesNotContain("Caméra de l'entrée", results[0]);
        Assert.Contains("\"total\":2", results[1]);
        Assert.Contains("confidentielle", results[2]);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Photos && s.DeviceId == camera);

        var (other, theirs, _) = await OpenAsync();
        cloud.Brain.Reads(theirs, ("list_photos", """{"period":"last_24_hours"}"""));
        cloud.Brain.Says(theirs, "Rien.");
        await AskAsync(other, "Des photos ?");
        Assert.Contains("\"total\":0", ResultsOf(theirs)[0]);
    }

    [Fact]
    public async Task Chacun_lit_ses_navigateurs_et_ce_qu_il_reste_d_appels_le_detail_au_super_administrateur()
    {
        var (boss, key, _) = await OpenAsync();
        var member = await MemberAsync(boss, MemberRole.User, await PlaceAsync(boss, "Bureau"));
        var reads = new[] { ("list_sessions", "{}"), ("get_ai_usage", "{}") };
        cloud.Brain.Reads(key, reads);
        cloud.Brain.Says(key, "Voilà.");

        await AskAsync(member, "Où suis-je connecté ?");

        var results = ResultsOf(key);
        Assert.Contains("\"total\":1", results[0]);   // le sien, pas celui du super administrateur
        Assert.Contains("\"thisOne\":true", results[0]);
        Assert.Contains("\"calls\":", results[1]);
        Assert.Contains("réservé au super administrateur", results[1]);
        Assert.DoesNotContain("byService", results[1]);

        cloud.Brain.Reads(key, reads);
        cloud.Brain.Says(key, "Voilà.");
        await AskAsync(boss, "Et la consommation ?");
        Assert.Contains("\"byService\":[{\"service\":", ResultsOf(key)[1]);
    }

    [Fact]
    public async Task Kiwa_dit_ce_que_la_personne_recoit_sans_rien_changer()
    {
        var (boss, key, _) = await OpenAsync();
        (await boss.PutAsJsonAsync("/api/me/notifications/alerts", new Kiwibi.Cloud.Api.NotificationChoiceRequest(false, true))).EnsureSuccessStatusCode();
        cloud.Brain.Reads(key, ("get_notification_choices", "{}"));
        cloud.Brain.Says(key, "Pas d'e-mail pour les alertes.");

        var lines = await AskAsync(boss, "Est-ce que je reçois les alertes par e-mail ?");

        var result = ResultsOf(key)[0];
        // Sans appareil abonné, rien ne part sur un téléphone, même choisi.
        Assert.Contains("{\"topic\":\"alerts\",\"email\":false,\"phone\":false}", result);
        Assert.Contains("{\"topic\":\"trash\",\"email\":true}", result);
        Assert.Contains("\"bulletin\":\"never\"", result);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Account);
    }

    [Fact]
    public async Task Ce_qui_est_inhabituel_se_lit_sauf_une_mesure_fermee()
    {
        var (boss, key, _) = await OpenAsync();
        var cave = await PlaceAsync(boss, "Cave");
        var (open, closed) = (await NewDeviceAsync(boss, cave, "Sonde de la cave"), await NewDeviceAsync(boss, cave, "Sonde secrète"));
        foreach (var device in new[] { open, closed })
            await cloud.AsAccountOfAsync(device, db =>
            {
                db.UnusualValues.Add(new UnusualValue { DeviceId = device, Metric = "humidity", Side = Kiwibi.Core.Alerts.Comparison.Above, Since = DateTimeOffset.UtcNow, Value = 74, Low = 53, High = 62 });
                return db.SaveChangesAsync();
            });
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == closed).ExecuteUpdateAsync(s => s.SetProperty(d => d.Closed, new[] { "humidity" })));
        cloud.Brain.Reads(key, ("list_unusual", "{}"));
        cloud.Brain.Says(key, "La cave est plus humide que d'habitude.");

        var lines = await AskAsync(boss, "Qu'est-ce qui est inhabituel ?");

        var result = ResultsOf(key)[0];
        Assert.Contains("\"total\":1,\"confidential\":1", result);
        Assert.Contains("\"side\":\"above\",\"value\":74,\"usual\":{\"low\":53,\"high\":62}", result);
        Assert.DoesNotContain("secrète", result);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Device && s.DeviceId == open);
    }

    [Fact]
    public async Task Les_ecrans_muraux_se_lisent_par_un_administrateur_seulement()
    {
        var (boss, key, _) = await OpenAsync();
        var hall = await PlaceAsync(boss, "Entrée");
        (await boss.PostAsJsonAsync("/api/walls", new WallSettings("Tablette de l'entrée", false, "22:00", "07:00", [new(Kiwibi.Core.Walls.WidgetKind.Weather), new(Kiwibi.Core.Walls.WidgetKind.Place, 4, PlaceId: hall)])))
            .EnsureSuccessStatusCode();
        cloud.Brain.Reads(key, ("list_wall_screens", "{}"));
        cloud.Brain.Says(key, "Un écran, pas encore relié.");

        var lines = await AskAsync(boss, "Quels écrans muraux sont reliés ?");

        var result = ResultsOf(key)[0];
        Assert.Contains("\"total\":1,\"linked\":0", result);
        Assert.Contains("\"name\":\"Tablette de l'entrée\",\"places\":[\"Entrée\"],\"widgets\":{\"weather\":1,\"place\":1}", result);
        Assert.Contains("\"night\":\"22:00-07:00\"", result);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Walls);

        var member = await MemberAsync(boss, MemberRole.User, hall);
        cloud.Brain.Reads(key, ("list_wall_screens", "{}"));
        cloud.Brain.Says(key, "Réservé.");
        await AskAsync(member, "Et les écrans ?");
        Assert.Contains("réservés aux administrateurs", ResultsOf(key)[0]);
        Assert.DoesNotContain("Tablette", ResultsOf(key)[0]);
    }

    [Fact]
    public async Task Les_acces_en_lecture_se_lisent_sans_leur_cle_et_par_un_administrateur_seulement()
    {
        var (boss, key, _) = await OpenAsync();
        var hall = await PlaceAsync(boss, "Entrée");
        var sent = await boss.PostAsJsonAsync("/api/data-keys", new Kiwibi.Application.DataAccess.CreateDataKey("Excel de la compta", [hall], "Europe/Paris", null, CloudFixture.Password));
        var secret = (await sent.Content.ReadFromJsonAsync<Kiwibi.Application.DataAccess.DataKeySecretView>())!.Key;
        cloud.Brain.Reads(key, ("list_data_accesses", "{}"));
        cloud.Brain.Says(key, "Un accès, jamais utilisé.");

        var lines = await AskAsync(boss, "Qui lit mes mesures depuis Excel ?");

        var result = ResultsOf(key)[0];
        Assert.Contains("\"total\":1", result);
        Assert.Contains("\"name\":\"Excel de la compta\",\"places\":[\"Entrée\"]", result);
        Assert.DoesNotContain("lastRead", result);
        Assert.DoesNotContain(secret[^4..], result);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.Integrations);

        var member = await MemberAsync(boss, MemberRole.User, hall);
        cloud.Brain.Reads(key, ("list_data_accesses", "{}"));
        cloud.Brain.Says(key, "Réservé.");
        await AskAsync(member, "Et les accès ?");
        Assert.Contains("réservés aux administrateurs", ResultsOf(key)[0]);
        Assert.DoesNotContain("compta", ResultsOf(key)[0]);
    }

    [Fact]
    public async Task L_historique_des_reglages_se_lit_par_un_administrateur_seulement()
    {
        var (boss, key, _) = await OpenAsync();
        var cellar = await PlaceAsync(boss, "Cave");
        (await boss.PutAsJsonAsync($"/api/places/{cellar}", new Kiwibi.Cloud.Api.PlaceRequest("Cave à vin", null))).EnsureSuccessStatusCode();
        cloud.Brain.Reads(key, ("list_setting_changes", """{"period":"last_24_hours","subject":"place"}"""));
        cloud.Brain.Says(key, "La cave a été renommée.");

        var lines = await AskAsync(boss, "Qui a renommé la cave ?");

        var result = ResultsOf(key)[0];
        Assert.Contains("\"what\":\"Lieu\",\"action\":\"Modification\",\"target\":\"Cave à vin\"", result);
        Assert.Contains("\"changes\":[\"Nom : Cave → Cave à vin\"]", result);
        Assert.Contains(lines[^1].Sources!, s => s.Kind == AiSourceKind.History);

        var member = await MemberAsync(boss, MemberRole.User, cellar);
        cloud.Brain.Reads(key, ("list_setting_changes", """{"period":"last_24_hours"}"""));
        cloud.Brain.Says(key, "Réservé.");
        await AskAsync(member, "Et l'historique ?");
        Assert.Contains("Seuls les administrateurs", ResultsOf(key)[0]);
        Assert.DoesNotContain("Cave", ResultsOf(key)[0]);
    }

    [Fact]
    public async Task Kiwa_dit_pourquoi_un_appareil_est_hors_ligne_et_donne_les_conseils_du_role()
    {
        var (boss, key, _) = await OpenAsync();
        var cellar = await PlaceAsync(boss, "Cave");
        var probe = await NewDeviceAsync(boss, cellar, "Sonde");
        cloud.Brain.Reads(key, ("get_device", $$"""{"device":"{{probe}}"}"""));
        cloud.Brain.Says(key, "Elle ne s'est jamais connectée.");

        await AskAsync(boss, "Pourquoi la sonde est-elle hors ligne ?");

        var result = ResultsOf(key)[0];
        Assert.Contains("\"offline\":{\"cause\":\"Jamais connectée\"", result);
        Assert.Contains("alimentée", result);
    }
}
