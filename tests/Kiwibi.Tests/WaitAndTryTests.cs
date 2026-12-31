using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Scenarios;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>« Attendre », « Essayer » et ce qui s'est passé, y compris les fois où rien n'est parti.</summary>
public partial class PauseAndConditionTests
{
    private static ScenarioStep Wait(int minutes) => new(null, null, null, Wait: minutes);

    private static ScenarioRequest Corridor(string detector, params ScenarioStep[] steps) =>
        new("Couloir", detector, AlertKind.Event, "motion", null, null, 0, null, steps, null, true);

    private async Task PassAsync(global::Kiwibi.Simulator.SimulatedDevice detector, string device)
    {
        Task<int> CountAsync() => cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().CountAsync(e => e.DeviceId == device && e.Signal == "motion"));
        var before = await CountAsync();
        await detector.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () => await CountAsync() > before, "l'événement");
    }

    private static async Task<List<ScenarioRunView>> RunsAsync(HttpClient user) =>
        [.. (await ReadAsync<Page<ScenarioRunView>>(user.GetAsync($"/api/scenarios/{(await OnlyAsync(user)).Id}/runs"))).Items];

    private static async Task<List<WaitingRunView>> WaitingAsync(HttpClient user) =>
        (await ReadAsync<AutomationsView>(user.GetAsync("/api/automations"))).Waiting;

    [Fact]
    public async Task Une_attente_repart_de_zero_quand_quelqu_un_repasse_puis_eteint()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (detector, lamp) = (await DeviceAsync(user, place, "Détecteur"), await DeviceAsync(user, place, "Lampe"));
        await using var eye = await PlugAsync(user, detector);
        await using var light = await PlugAsync(user, lamp);
        foreach (var bad in new ScenarioStep[][]
                 {
                     [Wait(5)], [Turn(lamp.DeviceId), Wait(5)], [Turn(lamp.DeviceId), Wait(0), Turn(lamp.DeviceId, "off")],
                     [Turn(lamp.DeviceId), Wait(1000), Turn(lamp.DeviceId), Wait(1000), Turn(lamp.DeviceId, "off")],
                     [Wait(1), Wait(1), Wait(1), Wait(1), Turn(lamp.DeviceId)],
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, Corridor(detector.DeviceId, bad)));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Corridor(detector.DeviceId, Turn(lamp.DeviceId), Wait(5), Turn(lamp.DeviceId, "off"))));

        // Un événement réveille aussi le vrai passage : l'heure exacte se lit donc dans la réponse.
        await PassAsync(eye, detector.DeviceId);
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));
        var waiting = Assert.Single(await WaitingAsync(user));
        Assert.Equal(DateTimeOffset.UtcNow.AddMinutes(5), waiting.NextAt, TimeSpan.FromSeconds(10));
        Assert.Equal("off", Assert.Single(waiting.Next).Data!["state"]);

        // Aussitôt après, sans le repos d'une minute : la lumière ne s'éteindra pas sur quelqu'un qui vient de passer.
        await PassAsync(eye, detector.DeviceId);
        await RunAsync(DateTimeOffset.UtcNow);
        var end = Assert.Single(await WaitingAsync(user)).NextAt;
        Assert.True(end > waiting.NextAt);
        await RunAsync(waiting.NextAt);
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));

        await RunAsync(end);
        Assert.Equal(["on", "off"], await SentAsync(lamp.DeviceId));
        Assert.Empty(await WaitingAsync(user));
        await RunAsync(end.AddMinutes(7));
        Assert.Equal(2, (await SentAsync(lamp.DeviceId)).Count);
        var run = Assert.Single(await RunsAsync(user));
        Assert.Equal((null, 5, null), (run.Steps[0].Wait, run.Steps[1].Wait, run.Steps[2].Wait));
        Assert.Equal((1, null), (run.Steps[1].Again, run.Steps[1].Late));
    }

    [Fact]
    public async Task Ce_qui_a_commence_se_termine_meme_en_retard_modifie_en_pause_ou_a_la_corbeille()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (detector, lamp) = (await DeviceAsync(user, place, "Détecteur"), await DeviceAsync(user, place, "Vanne"));
        await using var eye = await PlugAsync(user, detector);
        await using var valve = await PlugAsync(user, lamp);
        var steps = Corridor(detector.DeviceId, Turn(lamp.DeviceId), Wait(10), Turn(lamp.DeviceId, "off"));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, steps));
        await PassAsync(eye, detector.DeviceId);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(now);
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));

        // Modifié, mis en pause, puis jeté avec l'appareil qui le déclenche : la vanne sera refermée quand même.
        var scenario = await OnlyAsync(user);
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/scenarios/{scenario.Id}", steps with { Steps = [Turn(lamp.DeviceId)] }, Json));
        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(user, null, now.AddHours(5)));
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/scenarios/{scenario.Id}"));
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/devices/{detector.DeviceId}"));
        // Kiwibi était arrêté : deux heures de retard.
        await RunAsync(now.AddMinutes(130));
        Assert.Equal(["on", "off"], await SentAsync(lamp.DeviceId));
        var run = await cloud.QueryAsync(db => db.ScenarioRuns.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.ScenarioId == scenario.Id));
        Assert.InRange(run.Steps[1].Late!.Value, 119, 121);
        Assert.Null(run.Rest);
    }

    [Fact]
    public async Task On_peut_arreter_une_attente_et_le_retour_attend_la_fin_des_etapes()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var fan = await PlugAsync(user, lamp);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId) with { Steps = [Turn(lamp.DeviceId), Wait(10), Turn(lamp.DeviceId)] }));
        await MeasureAsync(user, thermometer, sensor.DeviceId, 32);
        var now = DateTimeOffset.UtcNow;
        await RunAsync(now);
        // La mesure est déjà revenue, mais les étapes ne sont pas finies.
        await MeasureAsync(user, thermometer, sensor.DeviceId, 20);
        await RunAsync(now.AddMinutes(3));
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));

        var waiting = Assert.Single(await WaitingAsync(user));
        await StatusAsync(HttpStatusCode.NotFound, (await cloud.NewUserAsync()).PostAsync($"/api/scenarios/runs/{waiting.Id}/stop", null));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync($"/api/scenarios/runs/{waiting.Id}/stop", null));
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsync($"/api/scenarios/runs/{waiting.Id}/stop", null));
        Assert.Empty(await WaitingAsync(user));
        // Arrêtées, elles ne retiennent plus « Et après ».
        await RunAsync(now.AddMinutes(4));
        Assert.Equal(["on", "off"], await SentAsync(lamp.DeviceId));
        await RunAsync(now.AddMinutes(15));
        Assert.Equal(2, (await SentAsync(lamp.DeviceId)).Count);
        Assert.Contains(await RunsAsync(user), r => r.Result == ScenarioResult.Stopped);
    }

    [Fact]
    public async Task Le_journal_dit_pourquoi_rien_n_est_parti_sans_se_repeter()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (detector, lamp, outside) = (await DeviceAsync(user, place, "Détecteur"), await DeviceAsync(user, place, "Lampe"), await DeviceAsync(user, place, "Jardin"));
        await using var eye = await PlugAsync(user, detector);
        await using var light = await PlugAsync(user, lamp);
        await using var garden = await PlugAsync(user, outside);
        await MeasureAsync(user, garden, outside.DeviceId, 26);
        var cool = new ScenarioCondition(outside.DeviceId, AlertKind.Measure, "temperature", Comparison.Below, 20);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Corridor(detector.DeviceId, Turn(lamp.DeviceId)) with { Conditions = [cool] }));

        // Au début d'une heure, pour que les passages restent dans la même.
        var now = DateTimeOffset.UtcNow;
        now = now.Minute > 55 ? now.AddMinutes(-5) : now;
        await PassAsync(eye, detector.DeviceId);
        await RunAsync(now);
        await PassAsync(eye, detector.DeviceId);
        await RunAsync(now.AddMinutes(2));
        Assert.Empty(await SentAsync(lamp.DeviceId));
        var held = Assert.Single(await RunsAsync(user));
        Assert.Equal((ScenarioResult.Held, 2, ScenarioGateKind.Device, "26"), (held.Result, held.Count, held.Why!.Kind, held.Why.Value));
        Assert.Equal(cool, held.Why.Condition);
        Assert.Equal(ScenarioResult.Held, (await OnlyAsync(user)).Last!.Result);

        // Une autre raison, une autre ligne.
        await StatusAsync(HttpStatusCode.NoContent, PauseAsync(user, place, now.AddHours(2)));
        await PassAsync(eye, detector.DeviceId);
        await RunAsync(now.AddMinutes(3));
        Assert.Equal([ScenarioGateKind.Pause, ScenarioGateKind.Device], (await RunsAsync(user)).Select(r => r.Why!.Kind));
    }

    [Fact]
    public async Task Une_situation_qui_dure_n_est_notee_qu_une_fois()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp, outside) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"), await DeviceAsync(user, place, "Jardin"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var fan = await PlugAsync(user, lamp);
        await using var garden = await PlugAsync(user, outside);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId,
            new ScenarioCondition(outside.DeviceId, AlertKind.Measure, "temperature", Comparison.Below, 20))));
        await MeasureAsync(user, thermometer, sensor.DeviceId, 32);
        var now = DateTimeOffset.UtcNow;
        for (var second = 0; second < 60; second += 10) await RunAsync(now.AddSeconds(second));
        var held = Assert.Single(await RunsAsync(user));
        // Le jardin n'a jamais rien mesuré : Kiwibi ne le sait pas.
        Assert.Equal((ScenarioResult.Held, 1, null), (held.Result, held.Count, held.Why!.Value));
        await MeasureAsync(user, garden, outside.DeviceId, 12);
        await RunAsync(now.AddMinutes(2));
        Assert.Equal(["on"], await SentAsync(lamp.DeviceId));
    }

    [Fact]
    public async Task Essayer_dit_ce_qui_se_passerait_sans_rien_envoyer_ni_ecrire()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (sensor, lamp, outside) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"), await DeviceAsync(user, place, "Jardin"));
        await using var thermometer = await PlugAsync(user, sensor);
        await using var garden = await PlugAsync(user, outside);
        await using (await PlugAsync(user, lamp)) { }
        await CloudFixture.UntilAsync(async () => !(await OfAsync(user, lamp.DeviceId)).Online, "le débranchement");
        await MeasureAsync(user, thermometer, sensor.DeviceId, 21.5);
        await MeasureAsync(user, garden, outside.DeviceId, 26);
        var scenario = Heat(sensor.DeviceId, lamp.DeviceId, new ScenarioCondition(outside.DeviceId, AlertKind.Measure, "temperature", Comparison.Below, 20))
            with { Steps = [Turn(lamp.DeviceId), Wait(5), new(null, null, null, new(null, "Il fait {valeur} dans {appareil}"))] };
        Task<ScenarioTrial> TryAsync(ScenarioRequest request) => ReadAsync<ScenarioTrial>(user.PostAsJsonAsync("/api/scenarios/try", request, Json));

        var trial = await TryAsync(scenario);
        Assert.False(trial.Leaves);
        Assert.True(trial.Listening);
        var gate = Assert.Single(trial.Gates);
        Assert.Equal((false, "26"), (gate.Met, gate.Value));
        // Le ventilateur n'est pas branché : il ne recevrait rien.
        Assert.Equal([true, false, false], trial.Steps.Select(s => s.Offline));
        Assert.Single(trial.Steps[2].People!);
        Assert.Matches("Il fait 21,5.°C dans Serre", trial.Steps[2].Text!);
        Assert.True(trial.Back!.Offline);
        Assert.True((await TryAsync(scenario with { Conditions = [] })).Leaves);

        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/scenarios/try", scenario with { Steps = [] }, Json));
        await StatusAsync(HttpStatusCode.BadRequest, (await cloud.NewUserAsync()).PostAsJsonAsync("/api/scenarios/try", scenario, Json));
        Assert.Empty((await ReadAsync<AutomationsView>(user.GetAsync("/api/automations"))).Scenarios);
        Assert.Empty(await SentAsync(lamp.DeviceId));
    }
}
