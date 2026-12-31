using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Notifications;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Notifications;
using Kiwibi.Core.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Scenarios;

/// <summary>Ce que ferait une étape si le scénario partait maintenant.</summary>
/// <param name="Offline">L'appareil ne recevrait rien : il est hors ligne.</param>
/// <param name="Lights">Pour une pièce ou une ambiance : ce qui changerait maintenant ; <paramref name="Missed"/>, celles qui ne répondraient pas.</param>
/// <param name="People">Pour un message ou une question : qui le recevrait, et <paramref name="Text"/> ce qui serait écrit.</param>
public sealed record ScenarioTrialStep(bool Offline, string[]? People = null, string? Text = null, string[]? Lights = null, string[]? Missed = null);

/// <param name="Leaves">Il partirait : rien ne le retient.</param>
/// <param name="Listening">L'appareil surveillé est là pour le déclencher.</param>
/// <param name="Gates">Ce que Kiwibi vérifierait avant de partir.</param>
/// <param name="Steps">Dans l'ordre des étapes ; une attente n'a rien à dire.</param>
public sealed record ScenarioTrial(bool Leaves, bool Listening, ScenarioGate[] Gates, ScenarioTrialStep[] Steps, ScenarioTrialStep? Back);

/// <summary>
/// Essaie un scénario, enregistré ou non : que se passerait-il si son déclencheur arrivait maintenant ? Rien n'est envoyé,
/// ni écrit.
/// </summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record TryScenario(SaveScenario Scenario);

public sealed class TryScenarioHandler(KiwibiDbContext db, CurrentAccount current, ScenarioCheck check, SceneSender scenes, Catalogs.CatalogCache catalogs, TimeProvider clock)
    : ICommandHandler<TryScenario, ScenarioTrial>
{
    public async Task<Result<ScenarioTrial>> HandleAsync(TryScenario command, CancellationToken stop)
    {
        var answer = await check.ReadAsync(command.Scenario, stop);
        if (answer.Value is not { } read) return answer.Error!;
        var now = clock.GetUtcNow();
        var scenario = new Scenario { Name = read.Name, DeviceId = read.Device?.Id, Device = read.Device, Place = read.Device is null ? read.Site : null, Steps = read.Steps };
        read.Fill(scenario, command.Scenario);

        var situation = await Situation.ReadAsync(db, [scenario], now, stop);
        ScenarioGate[] gates = [.. situation.Moment(scenario), .. situation.Conditions(scenario)];
        // Un collaborateur de Kiwibi n'a pas à savoir où en est la maison.
        if (current.Assistance is not null) gates = [.. gates.Where(g => g.Kind != ScenarioGateKind.Mode)];
        var targets = read.Steps.Append(read.ReturnStep).Select(s => s?.DeviceId).OfType<string>().Distinct().ToArray();
        var online = await db.Devices.Where(d => targets.Contains(d.Id) && d.Online).Select(d => d.Id).ToHashSetAsync(stop);
        var value = await ValueAsync(scenario, situation, stop);
        var steps = new List<ScenarioTrialStep>();
        foreach (var step in read.Steps) steps.Add(await StepAsync(step));
        return new ScenarioTrial(gates.All(g => g.Met), read.Device?.Online != false || scenario.Kind is AlertKind.Offline or AlertKind.Online, gates, [.. steps],
            read.ReturnStep is { } back ? await StepAsync(back) : null);

        async Task<ScenarioTrialStep> StepAsync(ScenarioStep step)
        {
            if (step.Room is { } room)
            {
                var plan = RoomLights.Plan(await RoomLights.OfTargetAsync(db, await catalogs.GetAsync(Language.Current, stop), room, stop),
                    RoomLights.Read(step.Type, step.Data) == true);
                return new(false, Lights: [.. plan.Send.Select(l => l.Name)], Missed: [.. plan.Missed.Select(l => l.Name)]);
            }
            if (step.Scene is { } scene)
            {
                var (changes, missed) = await scenes.PreviewAsync(await db.Scenes.AsNoTracking().SingleAsync(s => s.Id == scene, stop), stop);
                return new(false, Lights: changes, Missed: missed);
            }
            if (step.Ask is null && step.Message is null) return new(step.DeviceId is { } id && !online.Contains(id));
            var (chosen, words) = step.Ask is { } ask ? (ask.People, ask.Text!) : (step.Message!.People, step.Message.Text!);
            var people = new List<string>();
            foreach (var person in await db.PlaceReadersAsync(read.Site.AccountId, read.Site.Id, stop))
                if (chosen?.Contains(person) != false && (step.Ask is null ? await db.ReachableAsync(person, Topic.Automations, stop) : await db.CanAskAsync(person, now, stop)))
                    people.Add(await db.Users.Where(u => u.Id == person).Select(u => u.DisplayName).SingleAsync(stop));
            var hour = new LocalHour((await LocalTimes.ForUserAsync(db, current.UserId, now, stop)).At);
            return new(false, [.. people], MessageText.Fill(words, read.Device?.Name ?? read.Site.Name, hour, value).ToString());
        }
    }

    private async Task<Quantity?> ValueAsync(Scenario s, Situation situation, CancellationToken stop) => situation.ValueOf(s) is { } value
        ? (await catalogs.GetAsync(stop)).QuantityOf(s, value) : null;
}
