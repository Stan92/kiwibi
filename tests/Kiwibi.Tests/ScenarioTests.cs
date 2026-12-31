using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Scenarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class TriggerTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-20T12:00+01:00");
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    /// <summary>Joue une suite de passages, une minute après l'autre, et rend ce qui est parti.</summary>
    private static string Play(IEnumerable<Reading> readings, int delay = 0, bool returns = false, int every = 60)
    {
        var (state, gone, now) = (new TriggerState(null, false, false, null), "", Start);
        foreach (var reading in readings)
        {
            (state, var departure) = Trigger.Next(state, reading, TimeSpan.FromMinutes(delay), returns, now);
            gone += departure switch { Departure.Forward => 'A', Departure.Back => 'R', _ => '.' };
            now = now.AddSeconds(every);
        }
        return gone;
    }

    // v : vrai, f : faux, ? : on ne sait pas, n : vrai hors des heures choisies, r : revenu de l'autre côté du second seuil.
    private static Reading Of(char c) => c switch
    {
        'v' => new(true), 'f' => new(false), 'n' => new(true, Allowed: false), 'r' => new(false, Returned: true), _ => new(null),
    };

    [Theory]
    [InlineData("vvvv", 0, false, "A...")]      // une fois, pas tant que la condition dure
    [InlineData("vfv", 0, false, "A.A")]        // de nouveau vraie : de nouveau parti
    [InlineData("vvvvv", 3, false, "...A.")]    // après la durée demandée
    [InlineData("vvfvvvv", 3, false, "......A")] // interrompue, elle repart de zéro
    [InlineData("vv?vvvv", 3, false, "......A")] // hors ligne, la durée n'est plus prouvée
    [InlineData("v?v", 0, false, "A..")]        // mais ce qui est parti ne repart pas au retour de la carte
    [InlineData("nnvv", 0, false, "..A.")]      // hors des heures choisies : à l'ouverture
    [InlineData("vffrrv", 0, true, "A..R.A")]   // le retour attend le second seuil, et ne part qu'une fois
    [InlineData("vfvfr", 0, true, "A...R")]     // entre les deux seuils, rien ne se répète
    [InlineData("rrfr", 0, true, "....")]       // jamais parti : pas de retour
    [InlineData("nrr", 0, true, "...")]         // hors des heures choisies non plus
    [InlineData("vr", 0, false, "A.")]          // sans « et après »
    public void Un_scenario_part_quand_sa_condition_devient_vraie(string readings, int delay, bool returns, string expected) =>
        Assert.Equal(expected, Play(readings.Select(Of), delay, returns));

    [Fact]
    public void Deux_departs_sont_separes_d_une_minute()
    {
        Assert.Equal("A.....A", Play("vfvfvfv".Select(Of), every: 10));
        Assert.Equal("A.....R", Play("vrrrrrr".Select(Of), returns: true, every: 10));
        // Un événement trop rapproché est perdu : la lumière est déjà allumée.
        var motion = new Reading(true, Momentary: true);
        Assert.Equal("A..A", Play([motion, motion, new(false, Momentary: true), motion], every: 20));
        Assert.Equal(".", Play([motion with { Allowed = false }]));
    }

    [Fact]
    public void Pendant_une_attente_un_nouveau_passage_compte_aussitot_et_le_retour_patiente()
    {
        var state = new TriggerState(null, false, false, Start);
        (state, var departure) = Trigger.Next(state, new(true, Momentary: true), TimeSpan.Zero, false, Start.AddSeconds(5), waiting: true);
        Assert.Equal((Departure.Forward, Start.AddSeconds(5)), (departure, state.LastAt));
        var engaged = new TriggerState(Start, true, true, Start);
        Assert.Equal(Departure.None, Trigger.Next(engaged, new(false, Returned: true), TimeSpan.Zero, true, Start.AddMinutes(5), waiting: true).Departure);
        Assert.Equal(Departure.Back, Trigger.Next(engaged, new(false, Returned: true), TimeSpan.Zero, true, Start.AddMinutes(5)).Departure);
    }

    [Fact]
    public void Retenu_se_distingue_de_pas_encore()
    {
        var idle = new TriggerState(null, false, false, null);
        Assert.Equal(Departure.Held, Trigger.Next(idle, new(true, Allowed: false), TimeSpan.Zero, false, Start).Departure);
        Assert.Equal(Departure.None, Trigger.Next(idle, new(true, Allowed: false), TimeSpan.FromMinutes(5), false, Start).Departure);
        Assert.Equal(Departure.Held, Trigger.Next(idle, new(true, Allowed: false, Momentary: true), TimeSpan.Zero, false, Start).Departure);
    }

    [Fact]
    public void Une_absence_se_compte_depuis_le_depart_de_la_carte() =>
        Assert.Equal("A", Play([new(true, Since: Start.AddMinutes(-10))], delay: 10));

    [Theory]
    [InlineData("12345", "08:00", "18:00", "2026-12-21T08:00+01:00", true)]
    [InlineData("12345", "08:00", "18:00", "2026-12-21T18:00+01:00", false)]   // la fin n'en fait pas partie
    [InlineData("12345", "08:00", "18:00", "2026-12-20T12:00+01:00", false)]   // un dimanche
    [InlineData("5", "22:00", "07:00", "2026-12-18T23:00+01:00", true)]        // vendredi soir
    [InlineData("5", "22:00", "07:00", "2026-12-19T06:59+01:00", true)]        // encore la nuit de vendredi
    [InlineData("5", "22:00", "07:00", "2026-12-18T06:59+01:00", false)]       // celle de jeudi
    [InlineData("5", "22:00", "07:00", "2026-12-18T12:00+01:00", false)]
    [InlineData("7", null, null, "2026-12-19T23:30Z", true)]                   // déjà dimanche à Paris
    public void Les_heures_choisies_peuvent_passer_minuit(string days, string? from, string? to, string at, bool expected) =>
        Assert.Equal(expected, TimeWindow.Read(days, from, to).Value!.Contains(DateTimeOffset.Parse(at), Paris));

    [Theory]
    [InlineData("", null, null)]
    [InlineData("18", null, null)]
    [InlineData("11", null, null)]
    [InlineData("1", "08:00", null)]
    [InlineData("1", "08:00", "08:00")]
    [InlineData("1", "8h", "10h")]
    public void Des_heures_incompletes_sont_refusees(string days, string? from, string? to) => Assert.NotNull(TimeWindow.Read(days, from, to).Error);
}

/// <summary>Les scénarios « si… alors », de leur création à ce que les cartes en font.</summary>
[Collection(nameof(CloudCollection))]
public partial class ScenarioTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<Guid> PlaceAsync(HttpClient user, string name = "Maison") =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private async Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name)
    {
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Capabilities, new[] { "switch", "shutdown", "drawing" })));
        return access;
    }

    private async Task<global::Kiwibi.Simulator.SimulatedDevice> PlugAsync(HttpClient user, DeviceKeyView access)
    {
        var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Online, "le passage en ligne");
        return card;
    }

    private static ScenarioStep Turn(string device, string state = "on", string type = "switch") => new(device, type, new() { ["state"] = state });

    private static ScenarioRequest Heat(string sensor, string lamp, int minutes = 0, ScenarioReturn? after = null) =>
        new("Trop chaud", sensor, AlertKind.Measure, "temperature", Comparison.Above, 30, minutes, null, [Turn(lamp)], after, true);

    private static Task<HttpResponseMessage> SaveAsync(HttpClient user, ScenarioRequest scenario) => user.PostAsJsonAsync("/api/scenarios", scenario, Json);

    private static Task<AutomationsView> AllAsync(HttpClient user) => ReadAsync<AutomationsView>(user.GetAsync("/api/automations"));

    private static async Task<ScenarioView> OnlyAsync(HttpClient user) => Assert.Single((await AllAsync(user)).Scenarios);

    private static async Task<List<ScenarioRunView>> RunsAsync(HttpClient user, Guid id) =>
        (await ReadAsync<Page<ScenarioRunView>>(user.GetAsync($"/api/scenarios/{id}/runs"))).Items;

    private Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScenarioRunner>().RunAsync(now, CancellationToken.None);

    private Task RunAsync() => RunAsync(DateTimeOffset.UtcNow);

    private Task TellAsync() => cloud.Services.GetRequiredService<NoticeSender>().RunAsync(DateTimeOffset.UtcNow.AddHours(2), CancellationToken.None);

    private Task<List<DeviceCommand>> CommandsAsync(string device) => cloud.QueryAsync(db =>
        db.Commands.IgnoreQueryFilters().AsNoTracking().Where(c => c.DeviceId == device).OrderBy(c => c.Id).ToListAsync());

    private static Task MeasuredAsync(HttpClient user, string device, double value) => CloudFixture.UntilAsync(async () =>
        (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{device}"))).Latest.Any(l => l.Value == value), "la mesure");

    [Fact]
    public async Task Une_mesure_assez_longtemps_au_dela_du_seuil_envoie_la_commande_puis_celle_du_retour()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var fan = await PlugAsync(user, lamp);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId, 10, new(25, Turn(lamp.DeviceId, "off")))));

        await thermometer.MeasureAsync(new() { ["temperature"] = 32 });
        await MeasuredAsync(user, sensor.DeviceId, 32);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(now);
        await RunAsync(now.AddMinutes(9));
        Assert.Empty(await CommandsAsync(lamp.DeviceId));

        // Deux passages en même temps, puis un autre : une seule commande.
        await Task.WhenAll(RunAsync(now.AddMinutes(11)), RunAsync(now.AddMinutes(11)));
        await RunAsync(now.AddMinutes(12));
        var sent = Assert.Single(await CommandsAsync(lamp.DeviceId));
        Assert.Equal(("switch", "on", true), (sent.Type, sent.Data["state"], sent.Scheduled));
        var scenario = await OnlyAsync(user);
        Assert.Equal((true, true, "Test"), (scenario.Engaged, scenario.Enabled, scenario.Author!.DisplayName));
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync();
            return (await OnlyAsync(user)).Last is { Result: ScenarioResult.Done, Back: false };
        }, "la réponse de la carte");

        // Entre les deux seuils, rien ; au-dessous du second, le retour, une fois.
        await thermometer.MeasureAsync(new() { ["temperature"] = 27 });
        await MeasuredAsync(user, sensor.DeviceId, 27);
        await RunAsync(now.AddMinutes(20));
        Assert.Single(await CommandsAsync(lamp.DeviceId));
        await thermometer.MeasureAsync(new() { ["temperature"] = 24 });
        await MeasuredAsync(user, sensor.DeviceId, 24);
        await RunAsync(now.AddMinutes(21));
        await RunAsync(now.AddMinutes(23));
        Assert.Equal(["on", "off"], (await CommandsAsync(lamp.DeviceId)).Select(c => c.Data["state"]));
        Assert.False((await OnlyAsync(user)).Engaged);
        Assert.Equal([true, false], (await RunsAsync(user, scenario.Id)).OrderByDescending(r => r.Back).Select(r => r.Back));
    }

    [Fact]
    public async Task Un_evenement_declenche_des_son_arrivee_et_jusqu_a_trois_commandes()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp, other) = (await DeviceAsync(user, place, "Entrée"), await DeviceAsync(user, place, "Lampe"), await DeviceAsync(user, place, "Couloir"));
        await using var detector = await PlugAsync(user, sensor);
        await using var light = await PlugAsync(user, lamp);
        await using var second = await PlugAsync(user, other);
        // Arrivé avant le scénario : il ne compte pas.
        await detector.ReportAsync("motion");
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db =>
            db.Events.IgnoreQueryFilters().AnyAsync(e => e.DeviceId == sensor.DeviceId && e.Signal == "motion")), "l'événement");
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, new("Entrée", sensor.DeviceId, AlertKind.Event, "motion", null, null, 0, null,
            [Turn(lamp.DeviceId), Turn(other.DeviceId)], null, true)));
        await RunAsync();
        Assert.Empty(await CommandsAsync(lamp.DeviceId));

        // Personne ne demande de passage ici : c'est l'arrivée de l'événement qui le fait.
        await detector.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () => (await CommandsAsync(lamp.DeviceId)).Count == 1 && (await CommandsAsync(other.DeviceId)).Count == 1, "les commandes", 5);

        // Moins d'une minute après : rien de plus.
        await detector.ReportAsync("motion");
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db =>
            await db.Events.IgnoreQueryFilters().CountAsync(e => e.DeviceId == sensor.DeviceId && e.Signal == "motion") == 3), "le dernier événement");
        await RunAsync();
        Assert.Single(await CommandsAsync(lamp.DeviceId));
        Assert.Equal(2, Assert.Single(await RunsAsync(user, (await OnlyAsync(user)).Id)).Steps.Length);
    }

    [Fact]
    public async Task Une_carte_hors_ligne_ne_prouve_rien_et_ne_recoit_rien_et_l_auteur_l_apprend_une_fois()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await using (var thermometer = await PlugAsync(user, sensor))
        {
            await thermometer.MeasureAsync(new() { ["temperature"] = 32 });
            await MeasuredAsync(user, sensor.DeviceId, 32);
            await thermometer.DisconnectAsync();
        }
        await CloudFixture.UntilAsync(async () => !(await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{sensor.DeviceId}"))).Online, "le passage hors ligne");
        await SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId));
        await RunAsync();
        Assert.Null((await OnlyAsync(user)).Last);

        // Elle revient ; c'est la lampe qui manque.
        await using var back = await PlugAsync(user, sensor);
        await RunAsync();
        var last = (await OnlyAsync(user)).Last!;
        Assert.Equal(ScenarioResult.Failed, last.Result);
        Assert.Contains("hors ligne", Assert.Single(last.Steps).Error);
        Assert.Empty(await CommandsAsync(lamp.DeviceId));
        Assert.True((await OnlyAsync(user)).Enabled);
        await TellAsync();
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Scénario : Trop chaud", mail.Subject);
        Assert.Contains("Ventilateur : ", mail.Content.Paragraphs[1]);
        Assert.EndsWith("/automations", mail.Content.Button!.Url);

        // Le départ suivant échoue aussi : déjà dit.
        await back.MeasureAsync(new() { ["temperature"] = 20 });
        await MeasuredAsync(user, sensor.DeviceId, 20);
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(2));
        await back.MeasureAsync(new() { ["temperature"] = 33 });
        await MeasuredAsync(user, sensor.DeviceId, 33);
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(4));
        Assert.Equal(2, (await RunsAsync(user, (await OnlyAsync(user)).Id)).Count);
        Assert.Equal(0, await cloud.QueryAsync(db => db.Notices.CountAsync(n => n.User!.Email == email)));
    }

    [Fact]
    public async Task Un_scenario_qui_part_sans_arret_est_suspendu_et_son_auteur_prevenu()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var fan = await PlugAsync(user, lamp);
        await SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId));
        var id = (await OnlyAsync(user)).Id;
        await cloud.QueryAsync(db => db.Scenarios.IgnoreQueryFilters().Where(s => s.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RestartedAt, DateTimeOffset.UtcNow.AddDays(-1))));
        await cloud.QueryAsync(async db =>
        {
            var account = await db.Scenarios.IgnoreQueryFilters().Where(s => s.Id == id).Select(s => s.AccountId).SingleAsync();
            // Vingt départs dans l'heure, écrits directement.
            return await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "ScenarioRuns" ("Id", "At", "AccountId", "ScenarioId", "Back", "Result", "Steps")
                SELECT gen_random_uuid(), now() - n * interval '2 minutes', {account}, {id}, false, 'Done', '[]' FROM generate_series(1, 20) n
                """);
        });
        await thermometer.MeasureAsync(new() { ["temperature"] = 32 });
        await MeasuredAsync(user, sensor.DeviceId, 32);
        await RunAsync();
        var stopped = await OnlyAsync(user);
        Assert.False(stopped.Enabled);
        Assert.Contains("20 fois en une heure", stopped.Suspended);
        Assert.Empty(await CommandsAsync(lamp.DeviceId));
        await TellAsync();
        Assert.Contains("suspendu", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);

        // Repris par une personne, il a de nouveau toute sa limite.
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/scenarios/{id}/enabled", new EnableRequest(true)));
        await RunAsync();
        Assert.Single(await CommandsAsync(lamp.DeviceId));
        var resumed = await OnlyAsync(user);
        Assert.Equal((true, null), (resumed.Enabled, resumed.Suspended));
    }

    [Fact]
    public async Task Sans_les_droits_de_son_auteur_un_scenario_s_arrete_et_les_administrateurs_sont_prevenus()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var boss = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(boss);
        var (sensor, lamp) = (await DeviceAsync(boss, place, "Serre"), await DeviceAsync(boss, place, "Ventilateur"));
        var secret = await DeviceAsync(boss, await PlaceAsync(boss, "Bureau"), "Coffre");
        await using var thermometer = await PlugAsync(boss, sensor);
        await using var fan = await PlugAsync(boss, lamp);

        var invitation = await ReadAsync<InvitationView>(boss.PostAsJsonAsync(
            "/api/users", new AddUserRequest("Camille", $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, [place]), Json));
        var admin = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(admin, await admin.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        // Ni surveiller ni commander l'appareil d'un lieu auquel on n'a pas accès.
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(admin, Heat(sensor.DeviceId, secret.DeviceId)));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(admin, Heat(secret.DeviceId, lamp.DeviceId)));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(admin, Heat(sensor.DeviceId, lamp.DeviceId)));
        var id = (await OnlyAsync(admin)).Id;

        await StatusAsync(HttpStatusCode.NoContent, boss.PutAsJsonAsync($"/api/users/{invitation.UserId}", new UpdateUserRequest(MemberRole.User, [place]), Json));
        // Un simple utilisateur lit, et ne change rien.
        Assert.Equal(id, (await OnlyAsync(admin)).Id);
        await StatusAsync(HttpStatusCode.Forbidden, SaveAsync(admin, Heat(sensor.DeviceId, lamp.DeviceId)));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PutAsJsonAsync($"/api/scenarios/{id}/enabled", new EnableRequest(false)));
        await StatusAsync(HttpStatusCode.Forbidden, admin.DeleteAsync($"/api/scenarios/{id}"));

        await thermometer.MeasureAsync(new() { ["temperature"] = 32 });
        await MeasuredAsync(boss, sensor.DeviceId, 32);
        await RunAsync();
        var stopped = await OnlyAsync(boss);
        Assert.False(stopped.Enabled);
        Assert.Contains("Camille", stopped.Suspended);
        Assert.Empty(await CommandsAsync(lamp.DeviceId));
        await TellAsync();
        Assert.Contains("suspendu", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);
    }

    [Fact]
    public async Task Un_scenario_se_modifie_se_suspend_et_se_supprime_dans_son_compte_seulement()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId, 5, new(25, Turn(lamp.DeviceId, "off"))));
        var made = await OnlyAsync(user);
        Assert.Equal((25d, "off"), (made.After!.Threshold, made.After.Step!.Data!["state"]));
        Assert.Equal(["Serre", "Ventilateur"], (await AllAsync(user)).Devices.Select(d => d.Name));

        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/scenarios/{made.Id}", new ScenarioRequest(
            "Serre muette", sensor.DeviceId, AlertKind.Offline, null, null, null, 30, new("71", "22:00", "07:00", "Europe/Paris"),
            [Turn(lamp.DeviceId), Turn(lamp.DeviceId, "off")], null, false), Json));
        var changed = await OnlyAsync(user);
        Assert.Equal(("Serre muette", AlertKind.Offline, 30, false, 2), (changed.Name, changed.Kind, changed.Minutes, changed.Enabled, changed.Steps.Length));
        Assert.Equal(("17", "22:00", "07:00"), (changed.Only!.Days, changed.Only.From, changed.Only.To));
        Assert.Null(changed.After);
        Assert.Null(changed.Threshold);

        var stranger = await cloud.NewUserAsync();
        Assert.Empty((await AllAsync(stranger)).Scenarios);
        Assert.Empty(await RunsAsync(stranger, made.Id));
        await StatusAsync(HttpStatusCode.NotFound, stranger.DeleteAsync($"/api/scenarios/{made.Id}"));
        await StatusAsync(HttpStatusCode.NotFound, stranger.PutAsJsonAsync($"/api/scenarios/{made.Id}/enabled", new EnableRequest(true)));
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(stranger, Heat(sensor.DeviceId, lamp.DeviceId)));

        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/scenarios/{made.Id}"));
        Assert.Empty((await AllAsync(user)).Scenarios);

        // Supprimer l'appareil surveillé supprime son scénario ; un appareil à commander le laisse, et il ne reprend pas.
        await SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId) with { Enabled = false });
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/devices/{lamp.DeviceId}"));
        var orphan = await OnlyAsync(user);
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync($"/api/scenarios/{orphan.Id}/enabled", new EnableRequest(true)));
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/devices/{sensor.DeviceId}"));
        Assert.Empty((await AllAsync(user)).Scenarios);
    }

    [Fact]
    public async Task Ce_qui_est_dangereux_ou_impossible_est_refuse_et_le_nombre_est_limite()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        var good = Heat(sensor.DeviceId, lamp.DeviceId);
        foreach (var refused in new[]
                 {
                     good with { Name = " " }, good with { DeviceId = "absent" }, good with { Signal = "licornes" }, good with { Threshold = null },
                     good with { Minutes = -1 }, good with { Steps = [] }, good with { Steps = null }, good with { Steps = [.. Enumerable.Repeat(Turn(lamp.DeviceId), ScenarioCheck.MaxSteps + 1)] },
                     good with { Steps = [Turn(lamp.DeviceId, type: "shutdown")] }, good with { Steps = [Turn(lamp.DeviceId, type: "drawing")] },
                     good with { Steps = [Turn(lamp.DeviceId, "peut-être")] }, good with { Steps = [Turn("absent")] },
                     good with { After = new(30, Turn(lamp.DeviceId, "off")) }, good with { After = new(25, null) }, good with { After = new(25, Turn(lamp.DeviceId, type: "shutdown")) },
                     good with { Comparison = Comparison.Below, After = new(25, Turn(lamp.DeviceId, "off")) },
                     good with { Kind = AlertKind.Event, Signal = "motion", After = new(25, Turn(lamp.DeviceId, "off")) },
                     good with { Only = new("", null, null, "Europe/Paris") }, good with { Only = new("1", "08:00", null, "Europe/Paris") },
                     good with { Only = new("1", "08:00", "09:00", "Mars/Olympus") },
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, refused));
        Assert.Empty((await AllAsync(user)).Scenarios);

        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, good with { Steps = [.. Enumerable.Repeat(Turn(lamp.DeviceId), ScenarioCheck.MaxSteps)] }));
        for (var i = 0; i < 29; i++) await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, good));
        await StatusAsync(HttpStatusCode.Conflict, SaveAsync(user, good));
    }
}
