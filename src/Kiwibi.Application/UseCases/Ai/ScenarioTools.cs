using System.ComponentModel;
using System.Text.Json;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>Une commande d'un scénario, telle qu'une IA la donne.</summary>
public sealed record StepDemand(
    [property: Description("Identifiant de l'appareil à commander.")] string Device,
    [property: Description("Code de la commande, tel que list_commands le donne.")] string Command,
    [property: Description(CommandTools.Values)] Dictionary<string, JsonElement>? Values = null,
    [property: Description(CommandTools.Target)] string? Element = null,
    [property: Description(ScenarioTools.Later)] int? AfterMinutes = null);

/// <summary>Les lumières d'une pièce, telles qu'une IA les vise.</summary>
public sealed record LightsDemand(
    [property: Description(CommandTools.LightsPlace)] string Place,
    [property: Description(CommandTools.LightsOn)] bool On,
    [property: Description(CommandTools.LightsRoom)] string? Room = null,
    [property: Description(ScenarioTools.Later)] int? AfterMinutes = null);

/// <summary>Une ambiance à lancer, telle qu'une IA la nomme.</summary>
public sealed record SceneDemand(
    [property: Description(CommandTools.SceneName)] string Scene,
    [property: Description(CommandTools.ScenePlace)] string? Place = null,
    [property: Description(ScenarioTools.Later)] int? AfterMinutes = null);

/// <summary>« Seulement si » : ce qu'un autre appareil doit permettre, tel qu'une IA le donne.</summary>
public sealed record ConditionDemand(
    [property: Description("Identifiant de l'appareil à vérifier.")] string Device,
    [property: Description("Code de la mesure ; pour l'état d'un élément, la sorte et l'état tels que list_commands les donne : door.contact.")] string Signal,
    [property: Description("Pour une mesure seulement.")] Comparison? Comparison = null,
    [property: Description("Pour une mesure seulement, dans son unité.")] double? Threshold = null,
    [property: Description("Pour l'état d'un élément : la valeur exigée, son code tel que list_commands le donne.")] string? State = null,
    [property: Description("Pour l'état d'un élément : l'identifiant de cet élément.")] string? Element = null);

/// <summary>Un message d'un scénario, tel qu'une IA le donne.</summary>
public sealed record MessageDemand(
    [property: Description("Le message, 200 caractères au plus. {appareil} et {heure} y sont remplacés au départ par le nom de l'appareil et l'heure ; {valeur}, par la mesure, avec measure seulement.")] string Text,
    [property: Description("Qui prévenir : « me » pour la personne qui te parle, et le pseudonyme de chaque autre. Absent : toutes celles qui ont accès au lieu, à demander d'abord si ce n'est pas dit.")] string[]? People = null,
    [property: Description(ScenarioTools.Later)] int? AfterMinutes = null);

/// <summary>
/// Le scénario « si… alors » qu'une IA peut préparer. Rien n'est créé ici : il est vérifié, puis montré sur une fiche
/// que seule la personne peut accepter.
/// </summary>
public sealed class ScenarioTools(
    KiwibiDbContext db, CatalogCache catalogs, ScenarioCheck check, CommandTools orders, ReadingTools reading, ProposalCards cards, ProposalDrafts drafts,
    CurrentAccount current)
{
    internal const string Later = "Minutes entre le déclenchement et cette étape : 5 pour éteindre cinq minutes après avoir allumé. Absent : tout de suite. Le compte repart de zéro si le déclencheur revient entre-temps. Jamais au retour.";

    public AIFunction[] All() => [ReadingTools.Tool(ProposeScenarioAsync, "propose_scenario")];

    [Description("Prépare un scénario « si… alors » : Kiwibi enverra de lui-même des commandes, des messages, ou les deux, quand une condition devient vraie. Le montre à la personne sur une fiche, avec un bouton pour le créer. Ne crée rien.")]
    private async Task<object> ProposeScenarioAsync(
        [Description("offline : l'appareil ne répond plus ; online : il revient en ligne ; measure : une de ses mesures passe un seuil ; event : il signale un événement ; state : un de ses éléments (porte, ampoule) entre dans un état.")] AlertKind kind,
        [Description("Identifiant de l'appareil qui déclenche.")] string device,
        [Description("Les commandes. Elles partent ensemble, sauf celles qui ont afterMinutes. Pour toutes les ampoules d'une carte, une seule suffit : element « * ». Absent s'il ne fait que prévenir.")] StepDemand[]? commands = null,
        [Description("Les messages à envoyer. Huit étapes au plus en tout, commandes comprises.")] MessageDemand[]? messages = null,
        [Description("Pour toutes les lumières d'une pièce ou d'un lieu, à la place d'une commande par lampe : jamais les prises ni le chauffage.")] LightsDemand[]? lights = null,
        [Description("Les ambiances à lancer, à la place d'une commande par appareil.")] SceneDemand[]? scenes = null,
        [Description("Code de la mesure ou de l'événement ; pour state, la sorte et l'état tels que list_commands les donne : door.contact. Absent pour offline et online.")] string? signal = null,
        [Description("Pour measure seulement.")] Comparison? comparison = null,
        [Description("Pour measure seulement, dans l'unité de la mesure.")] double? threshold = null,
        [Description("Durée minimale de la condition, en minutes ; pour online, absence minimale. Absent : 10 pour offline, 0 sinon.")] int? minutes = null,
        [Description("Seulement certains jours, de 1 (lundi) à 7 (dimanche). Absent : tous les jours.")] string? days = null,
        [Description("Seulement à partir de cette heure : 18:00. Avec to. La plage peut passer minuit.")] string? from = null,
        [Description("Seulement avant cette heure : 07:00. Avec from.")] string? to = null,
        [Description("Vrai : seulement la nuit, de la tombée du jour à l'aube, à la place de from et to. Le lieu doit avoir une position.")] bool night = false,
        [Description("Ce que d'autres appareils doivent permettre au moment de partir (« seulement si la fenêtre est fermée ») : trois au plus, toutes exigées. Si Kiwibi ne le sait pas, rien ne part.")] ConditionDemand[]? onlyIf = null,
        [Description("Pour state seulement : la valeur attendue, son code tel que list_commands le donne.")] string? state = null,
        [Description("Pour state seulement : l'identifiant du seul élément surveillé. Absent : n'importe lequel de cette sorte.")] string? element = null,
        [Description("Pour measure seulement, si une commande doit suivre quand la mesure est revenue : le second seuil, plus bas que threshold si « above », plus haut si « below ».")] double? returnThreshold = null,
        [Description("La commande à envoyer à ce retour, pour arrêter ce qui a été lancé par exemple. Avec returnThreshold pour measure ; seule pour state : elle part quand l'état cesse.")] StepDemand? returnCommand = null,
        [Description("Le message à envoyer à ce retour, à la place de returnCommand.")] MessageDemand? returnMessage = null,
        [Description("Les lumières d'une pièce à allumer ou éteindre à ce retour, à la place de returnCommand.")] LightsDemand? returnLights = null,
        [Description("L'ambiance à lancer à ce retour, à la place de returnCommand.")] SceneDemand? returnScene = null,
        CancellationToken stop = default)
    {
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        if (kind == AlertKind.Mode) return ProposalDrafts.Refused("Un scénario qui suit le mode de la maison se crée à la main : page « Automatismes », bouton « Nouveau scénario ».");
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == device && d.ForAssistant, stop) is not { } trigger) return ReadingTools.Missing;
        if (trigger.Ai.Hides(signal)) return ReadingTools.Confidential;
        if (kind == AlertKind.State && trigger.Ai.HidesElementNames) return ReadingTools.Confidential;
        if (kind == AlertKind.State ? returnThreshold is not null : returnThreshold is null != (returnCommand is null && returnMessage is null && returnLights is null && returnScene is null))
            return ProposalDrafts.Refused("Pour le retour, donne le second seuil et la commande ou le message, ou rien.");
        if (new object?[] { returnCommand, returnMessage, returnLights, returnScene }.Count(r => r is not null) > 1) return ProposalDrafts.Refused("Au retour, une seule chose : une commande, une ambiance ou un message.");

        if (returnCommand?.AfterMinutes is not null || returnMessage?.AfterMinutes is not null || returnLights?.AfterMinutes is not null || returnScene?.AfterMinutes is not null) return ProposalDrafts.Refused("Au retour, la commande ou le message part tout de suite : sans afterMinutes.");

        var steps = new List<ScenarioStep>();
        var elapsed = 0;
        foreach (var (demand, at) in (commands ?? []).Select(c => ((object)c, c.AfterMinutes ?? 0)).Concat((messages ?? []).Select(m => ((object)m, m.AfterMinutes ?? 0)))
                     .Concat((lights ?? []).Select(l => ((object)l, l.AfterMinutes ?? 0)))
                     .Concat((scenes ?? []).Select(s => ((object)s, s.AfterMinutes ?? 0))).OrderBy(d => d.Item2))
        {
            if (at > elapsed) steps.Add(new ScenarioStep(null, null, null, Wait: at - elapsed));
            elapsed = Math.Max(elapsed, at);
            var (step, refused) = await StepAsync(demand, trigger, stop);
            if (step is null) return refused!;
            steps.Add(step);
        }
        ScenarioReturn? after = null;
        if (((object?)returnCommand ?? (object?)returnMessage ?? (object?)returnLights ?? returnScene) is { } back)
        {
            var (step, refused) = await StepAsync(back, trigger, stop);
            if (step is null) return refused!;
            after = new ScenarioReturn(returnThreshold, step);
        }

        var conditions = new List<ScenarioCondition>();
        foreach (var asked in onlyIf ?? [])
        {
            var (condition, refused) = await ConditionAsync(asked, stop);
            if (condition is null) return refused!;
            conditions.Add(condition);
        }

        signal = kind switch { AlertKind.Measure => signal, AlertKind.Event => signal?.Split('.', 2)[0], AlertKind.State => Given(signal), _ => null };
        var measured = kind == AlertKind.Measure;
        (days, from, to) = (Given(days), Given(from), Given(to));
        var scenario = new SaveScenario(
            null, trigger.Name, trigger.Id, kind, signal, measured ? comparison : null, measured ? threshold : null,
            kind == AlertKind.Event ? 0 : minutes ?? (kind == AlertKind.Offline ? 10 : 0),
            days is null && from is null && to is null && !night ? null : new ScenarioHours(days ?? "1234567", from, to, reading.Zone.Id, night),
            [.. steps], after, true,
            kind == AlertKind.State ? Given(state) : null, kind == AlertKind.State ? Given(element) : null, [.. conditions]);
        if ((await check.ReadAsync(scenario, stop)).Error is { } refusal) return ProposalDrafts.Refused(refusal.Message.ToString());

        var catalog = (await catalogs.GetAsync(stop)).For(trigger.Contract);
        var subject = kind switch
        {
            AlertKind.Offline => "Hors ligne",
            AlertKind.Online => "Retour en ligne",
            AlertKind.State => Elements.FindLasting(trigger.Contract!.In(Language.Current).Kinds!, signal)!.Name,
            _ => catalog.Find(signal!, measured ? SignalKind.Measure : SignalKind.Event)!.Name,
        };
        scenario = scenario with { Name = ProposalDrafts.TitleOf(subject, trigger.Name) };
        var watched = await cards.WatchedAsync(scenario.Watches(), true, stop);
        if (watched.Count == 0) return ProposalDrafts.Refused("Cet appareil n'envoie pas cela, pour autant que Kiwibi le sache.");
        drafts.Items.Add(new(Scenario: scenario));
        // Fermés à l'assistant, les états se commandent et se surveillent sans qu'il apprenne leur valeur du moment.
        var closed = kind == AlertKind.State && trigger.Ai.HidesElementStates;
        return new { shown = true, created = false, scenario = scenario.Name, alreadyTrue = closed ? (bool?)null : watched[0].Now, currentValue = watched[0].Value };
    }

    private async Task<(ScenarioCondition? Condition, object? Refused)> ConditionAsync(ConditionDemand asked, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == asked.Device && d.ForAssistant, stop) is not { } device) return (null, ReadingTools.Missing);
        var state = Given(asked.State);
        if (device.Ai.Hides(asked.Signal) || (state is not null && device.Ai.HidesElementNames)) return (null, ReadingTools.Confidential);
        return (state is null
            ? new ScenarioCondition(device.Id, AlertKind.Measure, Given(asked.Signal), asked.Comparison, asked.Threshold)
            : new ScenarioCondition(device.Id, AlertKind.State, Given(asked.Signal), State: state, Element: Given(asked.Element)), null);
    }

    private async Task<(ScenarioStep? Step, object? Refused)> StepAsync(object demand, Device trigger, CancellationToken stop)
    {
        if (demand is StepDemand order)
        {
            var (ready, refused) = await orders.ReadAsync(order.Device, order.Command, order.Values, order.Element, stop, later: true);
            return ready is null ? (null, refused) : (new ScenarioStep(ready.Device.Id, ready.Order.Code, ready.Data), null);
        }
        if (demand is LightsDemand room)
        {
            var (_, target, _, _, refused) = await NamedRooms.LightsAsync(db, await catalogs.GetAsync(stop), room.Place, room.Room, stop);
            return target is null ? (null, refused) : (new ScenarioStep(null, RoomLights.Order, RoomLights.Data(room.On), Room: target), null);
        }
        if (demand is SceneDemand named)
        {
            var (scene, refused) = await NamedScenes.FindAsync(db, named.Scene, named.Place, stop);
            return scene is null ? (null, refused) : (new ScenarioStep(null, SceneSteps.Order, [], Scene: scene.Id), null);
        }
        var message = (MessageDemand)demand;
        if (message.People is not { Length: > 0 } asked) return (new ScenarioStep(null, null, null, new ScenarioMessage(null, message.Text)), null);
        var readers = await cards.ReadersAsync(trigger.Id, stop);
        var people = new List<Guid>();
        foreach (var name in asked)
        {
            // Les pseudonymes sont déjà redevenus des noms ici : deux homonymes ne se distinguent plus.
            var known = name.Trim() == "me" ? readers.Where(r => r.Id == current.UserId).ToList()
                : readers.Where(r => string.Equals(r.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (known.Count == 0) return (null, ProposalDrafts.Refused("Une de ces personnes n'est pas membre du compte ou n'a pas accès au lieu de cet appareil : vois list_users, ou demande à la personne."));
            if (known.Count > 1) return (null, ProposalDrafts.Refused("Deux personnes portent ce nom : ce message se prépare à la main, avec le bouton « Créer » de la page « Automatismes »."));
            people.Add(known[0].Id);
        }
        return (new ScenarioStep(null, null, null, new ScenarioMessage([.. people.Distinct()], message.Text)), null);
    }

    private static string? Given(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal static class ProposedScenarios
{
    /// <summary>Sa condition, vue comme celle d'une règle d'alerte.</summary>
    internal static ProposedRule Watches(this SaveScenario scenario) => new(
        scenario.Name!, null, scenario.DeviceId, scenario.Kind, scenario.Signal, scenario.Comparison, scenario.Threshold, scenario.Minutes, scenario.State, scenario.Element);
}
