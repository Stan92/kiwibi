using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Scenarios;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>« Demander d'abord » : ce qui suit une question ne part que si la première réponse est Oui.</summary>
public partial class ScenarioTests
{
    private static ScenarioStep Ask(string text, int minutes = 15, Guid[]? people = null) => new(null, null, null, Ask: new(people, text, minutes));

    /// <summary>Une serre trop chaude, qui demande avant d'allumer le ventilateur ; Camille voit aussi le lieu.</summary>
    private sealed record House(HttpClient User, HttpClient Camille, Guid CamilleId, Guid Place, DeviceKeyView Sensor, DeviceKeyView Lamp, Guid Scenario);

    private async Task<House> AskingAsync(Func<ScenarioRequest, ScenarioRequest>? change = null)
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (camille, id) = await MemberAsync(user, place);
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        var scenario = Heat(sensor.DeviceId, lamp.DeviceId) with { Steps = [Ask("Il fait {valeur} : j'allume ?"), Turn(lamp.DeviceId)], After = new(25, Turn(lamp.DeviceId, "off")) };
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, change?.Invoke(scenario) ?? scenario));
        return new(user, camille, id, place, sensor, lamp, (await OnlyAsync(user)).Id);
    }

    /// <summary>La carte simulée n'est pas nécessaire : une mesure récente et un appareil en ligne suffisent.</summary>
    private async Task HeatUpAsync(House house, double value, DateTimeOffset at)
    {
        await cloud.QueryAsync(async db =>
        {
            await db.Devices.IgnoreQueryFilters().Where(d => d.Id == house.Sensor.DeviceId || d.Id == house.Lamp.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.Online, true));
            var account = await db.Devices.IgnoreQueryFilters().Where(d => d.Id == house.Sensor.DeviceId).Select(d => d.AccountId).SingleAsync();
            await db.LatestValues.IgnoreQueryFilters().Where(l => l.DeviceId == house.Sensor.DeviceId).ExecuteDeleteAsync();
            return await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") VALUES ({account}, {house.Sensor.DeviceId}, 'temperature', {value}, {at.ToUniversalTime()})""");
        });
    }

    private static Task<List<QuestionView>> QuestionsAsync(HttpClient user) => ReadAsync<List<QuestionView>>(user.GetAsync("/api/questions"));

    private static Task<QuestionView> AnswerAsync(HttpClient user, Guid question, bool yes) =>
        ReadAsync<QuestionView>(user.PostAsJsonAsync($"/api/questions/{question}/answer", new AnswerRequest(yes)));

    private static Task<QuestionView> QuestionAsync(HttpClient user, Guid question) => ReadAsync<QuestionView>(user.GetAsync($"/api/questions/{question}"));

    private Task<List<string>> TurnedAsync(House house) => cloud.QueryAsync(async db =>
        (await db.Commands.IgnoreQueryFilters().AsNoTracking().Where(c => c.DeviceId == house.Lamp.DeviceId).OrderBy(c => c.Id).ToListAsync()).ConvertAll(c => c.Data["state"]));

    [Fact]
    public async Task La_suite_ne_part_que_si_la_premiere_reponse_est_oui()
    {
        var house = await AskingAsync();
        var now = DateTimeOffset.UtcNow;
        await HeatUpAsync(house, 32.5, now);
        await RunAsync(now);

        // Posée aux deux, avec la page où répondre ; rien n'est encore parti.
        Assert.Empty(await TurnedAsync(house));
        var question = Assert.Single(await QuestionsAsync(house.Camille));
        Assert.Equal(("Il fait 32,5\u00a0°C : j'allume ?", "Maison", "Trop chaud", QuestionState.Open), (question.Text, question.Place, question.Scenario, question.State));
        Assert.Equal(house.Lamp.DeviceId, Assert.Single(question.Next).DeviceId);
        var notice = Assert.Single(await NoticesAsync(house.CamilleId));
        Assert.Equal((question.Text, $"questions/{question.Id}"), (notice.Title, notice.Page));
        Assert.Matches("^Maison : répondez avant \\d\\dh\\d\\d\\.$", Assert.Single(notice.Lines));
        Assert.True(Assert.Single((await AllAsync(house.User)).Waiting).Asking);

        // Un simple utilisateur peut répondre ; quelqu'un d'un autre compte ne la voit même pas.
        var stranger = await cloud.NewUserAsync();
        await StatusAsync(HttpStatusCode.NotFound, stranger.GetAsync($"/api/questions/{question.Id}"));
        await StatusAsync(HttpStatusCode.NotFound, stranger.PostAsJsonAsync($"/api/questions/{question.Id}/answer", new AnswerRequest(true)));
        Assert.Equal((QuestionState.Yes, "Camille"), await AnswerAsync(house.Camille, question.Id, true) is var a ? (a.State, a.By) : default);
        // Trop tard : la première réponse compte pour tous.
        Assert.Equal((QuestionState.Yes, "Camille"), await AnswerAsync(house.User, question.Id, false) is var b ? (b.State, b.By) : default);
        Assert.Empty(await QuestionsAsync(house.User));

        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(["on"], await TurnedAsync(house));
        var run = Assert.Single(await RunsAsync(house.User, house.Scenario));
        Assert.Equal((true, house.CamilleId), (run.Steps[0].Ask!.Yes, run.Steps[0].Ask!.By));
        Assert.Equal(2, run.Steps[0].Told!.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Sans_un_oui_rien_n_est_fait_ni_defait(bool? answer)
    {
        var house = await AskingAsync();
        var now = DateTimeOffset.UtcNow;
        await HeatUpAsync(house, 32, now);
        await RunAsync(now);
        // Toujours trop chaud : la question n'est pas reposée.
        await RunAsync(now.AddMinutes(3));
        var question = Assert.Single(await QuestionsAsync(house.User));
        Assert.Single(await NoticesAsync(house.CamilleId));

        if (answer is { } said) await AnswerAsync(house.User, question.Id, said);
        await RunAsync(now.AddMinutes(16));
        Assert.Equal((ScenarioResult.Stopped, answer), Assert.Single(await RunsAsync(house.User, house.Scenario)) is var run ? (run.Result, run.Steps[^1].Ask!.Yes) : default);

        // Il fait frais : « Et après » n'a rien à refermer.
        await HeatUpAsync(house, 20, now.AddMinutes(20));
        await RunAsync(now.AddMinutes(20));
        Assert.Empty(await TurnedAsync(house));
        // Et la fois suivante, elle est posée de nouveau.
        await HeatUpAsync(house, 33, now.AddMinutes(30));
        await RunAsync(now.AddMinutes(30));
        Assert.Equal(2, (await RunsAsync(house.User, house.Scenario)).Count);
        Assert.Equal(2, (await NoticesAsync(house.CamilleId)).Count + (answer is null ? 0 : 1));
    }

    [Fact]
    public async Task Au_moment_du_oui_seulement_si_et_les_pauses_sont_verifies_de_nouveau()
    {
        var house = await AskingAsync();
        var now = DateTimeOffset.UtcNow;
        await HeatUpAsync(house, 32, now);
        await RunAsync(now);
        await StatusAsync(HttpStatusCode.NoContent, house.User.PutAsJsonAsync("/api/pauses", new PauseRequest(house.Place, now.AddHours(1))));
        var question = Assert.Single(await QuestionsAsync(house.User));
        await AnswerAsync(house.User, question.Id, true);
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await TurnedAsync(house));
        var seen = await QuestionAsync(house.Camille, question.Id);
        Assert.Equal((QuestionState.Yes, ScenarioResult.Stopped, ScenarioGateKind.Pause), (seen.State, seen.Run.Result, seen.Run.Why!.Kind));

        // Modifié pendant que la question attend : le Oui répondait à autre chose.
        var other = await AskingAsync();
        await HeatUpAsync(other, 32, now);
        await RunAsync(DateTimeOffset.UtcNow);
        question = Assert.Single(await QuestionsAsync(other.User));
        await StatusAsync(HttpStatusCode.NoContent, other.User.PutAsJsonAsync($"/api/scenarios/{other.Scenario}/enabled", new EnableRequest(false)));
        await AnswerAsync(other.User, question.Id, true);
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await TurnedAsync(other));
        Assert.Contains("modifié ou suspendu", (await QuestionAsync(other.User, question.Id)).Run.Steps[^1].Error);
    }

    [Fact]
    public async Task Personne_n_est_reveille_et_le_journal_dit_pourquoi_rien_n_a_ete_demande()
    {
        var house = await AskingAsync();
        var now = DateTimeOffset.UtcNow;
        var me = (await AllAsync(house.User)).People.Single(p => p.Id != house.CamilleId).Id;
        async Task QuietAsync(Guid person)
        {
            await cloud.QueryAsync(async db =>
            {
                db.AlertPreferences.Add(new AlertPreference
                {
                    UserId = person, TimeZone = "Etc/UTC", QuietFrom = TimeOnly.FromDateTime(now.UtcDateTime.AddHours(-1)), QuietTo = TimeOnly.FromDateTime(now.UtcDateTime.AddHours(1)),
                });
                return await db.SaveChangesAsync();
            });
        }
        await QuietAsync(house.CamilleId);
        await QuietAsync(me);
        await HeatUpAsync(house, 32, now);
        await RunAsync(now);
        var run = Assert.Single(await RunsAsync(house.User, house.Scenario));
        Assert.Equal(ScenarioResult.Stopped, run.Result);
        Assert.StartsWith("Personne ne pouvait recevoir la question", run.Steps[^1].Error);
        Assert.Empty(await NoticesAsync(house.CamilleId));
        Assert.Empty(await QuestionsAsync(house.User));
    }

    [Fact]
    public async Task Arretee_par_quelqu_un_une_question_ne_se_repond_plus()
    {
        var house = await AskingAsync();
        await HeatUpAsync(house, 32, DateTimeOffset.UtcNow);
        await RunAsync();
        var question = Assert.Single(await QuestionsAsync(house.User));
        await StatusAsync(HttpStatusCode.NoContent, house.User.PostAsync($"/api/scenarios/runs/{Assert.Single((await AllAsync(house.User)).Waiting).Id}/stop", null));
        Assert.Equal(QuestionState.Stopped, (await AnswerAsync(house.Camille, question.Id, true)).State);
        await RunAsync();
        Assert.Empty(await TurnedAsync(house));
        Assert.False((await OnlyAsync(house.User)).Engaged);
    }

    [Fact]
    public async Task Une_question_impossible_est_refusee()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var lamp = (await DeviceAsync(user, place, "Lampe")).DeviceId;
        var good = Heat(lamp, lamp) with { Steps = [Ask("J'allume ?"), Turn(lamp)] };
        foreach (var refused in new[]
                 {
                     good with { Steps = [Turn(lamp), Ask("Et ensuite ?")] }, good with { Steps = [Ask("Un ?"), Ask("Deux ?"), Turn(lamp)] },
                     good with { Steps = [Ask(" "), Turn(lamp)] }, good with { Steps = [Ask("J'allume ?", 7), Turn(lamp)] },
                     good with { Steps = [Ask("J'allume ?", 5, [Guid.NewGuid()]), Turn(lamp)] }, good with { After = new(25, Ask("J'éteins ?")) },
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, refused));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, good));
        // L'essai dit à qui, sans rien poser.
        var trial = await ReadAsync<ScenarioTrial>(user.PostAsJsonAsync("/api/scenarios/try", good, Json));
        Assert.Equal(("Test", "J'allume ?"), (Assert.Single(trial.Steps[0].People!), trial.Steps[0].Text));
        Assert.Empty(await QuestionsAsync(user));
    }
}
