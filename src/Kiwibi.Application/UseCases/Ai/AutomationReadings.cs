using System.ComponentModel;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Pauses;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Alertes passées et en cours, scénarios, leurs départs et commandes programmées : ce que montrent les pages
/// « Alertes » et « Automatismes », à tous les rôles, pour les lieux de la personne.
/// </summary>
public sealed partial class ReadingTools
{
    private const int MaxAlerts = 50, MaxAutomations = 40, MaxRuns = 30;

    public enum AlertState { Open, Closed, All }

    [Description("Les alertes ouvertes à un moment de la période, les plus récentes d'abord : règle, appareil, lieu, début, fin, durée, valeur. « total » compte tout, même au-delà de ce qui est montré. Pour ce qui est en cours maintenant, list_problems suffit.")]
    private async Task<object> ListAlertsAsync(
        NamedPeriod period,
        [Description("open : encore en cours ; closed : terminées ; all : toutes.")] AlertState state = AlertState.All,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = string.IsNullOrWhiteSpace(device) ? null : device;
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var page = await alerts.HandleAsync(new ListAlerts(
            state == AlertState.Open, 1, true, Cap(MaxAlerts), device, new Period(dates.From, dates.To), state == AlertState.Closed), stop);
        var rows = page.Items;
        var words = await WordsAsync(rows.Select(a => a.DeviceId), stop);
        Sources.Add(new AiSource(AiSourceKind.Alerts, "Alertes"));
        return new
        {
            period = Words(dates), page.Total, shown = rows.Count,
            alerts = rows.Select(a =>
            {
                var signal = Signal(words, a.DeviceId, a.Kind, a.Signal);
                return new
                {
                    // « Aucun signe » vaut pour un lieu : dire quel détecteur a parlé en dernier suivrait la personne de pièce en pièce.
                    rule = a.RuleName, a.Kind, device = a.Kind == AlertKind.Silence ? null : a.DeviceName, detectorsNotAnswering = a.Blind ? true : (bool?)null, place = a.PlaceName, signal = signal?.Name ?? a.Signal,
                    a.State, a.Comparison, a.Threshold, before = a.Before is { } b ? Round(b, signal) : (double?)null, value = a.Value is { } v ? Round(v, signal) : (double?)null, signal?.Unit, a.Urgent,
                    overMinutes = a.Kind is AlertKind.Change or AlertKind.Battery ? a.Minutes : (int?)null,
                    openedAt = Local(a.OpenedAt), closedAt = Local(a.ClosedAt), stillOpen = a.ClosedAt is null,
                    duration = Length(((a.ClosedAt ?? clock.GetUtcNow()) - a.OpenedAt).TotalMinutes),
                    repeated = a.Count > 1 ? a.Count : (int?)null,
                };
            }),
        };
    }

    [Description("Les scénarios « si… alors » : ce qui les déclenche, les heures où ils peuvent partir, les états d'autres appareils exigés (onlyIf), leurs commandes dans l'ordre et les attentes entre elles, « et après », s'ils sont actifs ou suspendus (et pourquoi), leur dernier départ.")]
    private async Task<object> ListScenariosAsync(CancellationToken stop = default)
    {
        var all = await automations.HandleAsync(new GetAutomations(), stop);
        var seen = await SeenAsync(all.Scenarios.SelectMany(s => s.Steps.Select(t => t.DeviceId).Append(s.DeviceId))
            .Concat(all.Scenarios.Select(s => s.After?.Step?.DeviceId))
            .Concat(all.Scenarios.SelectMany(s => (s.Conditions ?? []).Select(c => c.DeviceId)))
            .Concat(all.Scenarios.Select(s => s.Last?.Why?.Condition?.DeviceId)), stop);
        var rooms = await RoomNamesAsync(all.Scenarios.SelectMany(s => s.Steps.Append(s.After?.Step)).Select(s => s?.Room), stop);
        var scenes = await SceneNamesAsync(stop);
        var shown = await VisibleAsync(all.Scenarios, stop);
        var places = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        Sources.Add(new AiSource(AiSourceKind.Automations, "Automatismes"));
        return new
        {
            total = shown.Count, paused = await PausedAsync(stop),
            scenarios = shown.Take(Cap(MaxAutomations)).Select(s =>
            {
                return new
                {
                    s.Id, s.Name,
                    when = s.Kind == AlertKind.Mode ? new { houseModeBecomes = s.State, place = places.GetValueOrDefault(s.PlaceId!.Value) }
                        : Watched(new(s.DeviceId, s.Kind, s.Signal, s.Comparison, s.Threshold, s.State, s.Element), seen), s.Minutes,
                    onlyInHouseModes = s.Modes is { Length: > 0 } modes ? modes : null,
                    onlyIf = s.Conditions is { Length: > 0 } conditions ? conditions.Select(c => Watched(c, seen)) : null,
                    only = s.Only is { Days: not null } only ? new { days = Days(only.Days), only.From, only.To, onlyAtNight = only.Night ? true : (bool?)null } : null,
                    then = s.Steps.Select(step => Step(step, seen, rooms, scenes)),
                    after = s.After is { Step: { } back } ? new { s.After.Threshold, then = Step(back, seen, rooms, scenes) } : null,
                    active = s.Enabled, waitingToUndo = s.Engaged ? true : (bool?)null, suspendedBecause = s.Suspended,
                    lastRun = s.Last is { } last ? new { at = Local(last.LastAt ?? last.At), result = last.Result, wasAfter = last.Back ? true : (bool?)null, heldBy = Held(last.Why, seen) } : null,
                    waitingUntil = Local(all.Waiting.Find(w => w.ScenarioId == s.Id)?.NextAt),
                    author = s.Author?.DisplayName,
                };
            }),
            more = shown.Count > Cap(MaxAutomations) ? "D'autres scénarios ne sont pas montrés : la page « Automatismes » les a tous." : null,
        };
    }

    /// <summary>
    /// Déclenché par un appareil fermé à l'assistant, un scénario n'existe pas pour lui ; ni s'il suit ou change le mode
    /// d'un lieu qui ne le lui montre pas : ses départs diraient quand la maison est vide.
    /// </summary>
    private async Task<List<ScenarioView>> VisibleAsync(List<ScenarioView> all, CancellationToken stop)
    {
        var open = await Devices.Select(d => new { d.Id, d.PlaceId }).ToDictionaryAsync(d => d.Id, d => d.PlaceId, stop);
        var modes = await db.PlaceModes.Where(m => m.Enabled && m.ForAssistant).Select(m => m.PlaceId).ToHashSetAsync(stop);
        return [.. all.Where(s => (s.DeviceId is null || open.ContainsKey(s.DeviceId)) && (!s.UsesMode
            || (modes.Contains(s.PlaceId ?? open[s.DeviceId!]) && s.Steps.Append(s.After?.Step).All(x => x?.Mode is not { } mode || modes.Contains(mode.PlaceId)))))];
    }

    [Description("Les départs d'un scénario, du plus récent au plus ancien : quand, et ce que chaque commande a donné. Comprend les fois où il aurait dû partir mais a été retenu (result « held ») : heldBy dit par quoi, et la valeur trouvée. « waiting » : la suite partira à waitingUntil ; « stopped » : une personne l'a arrêtée.")]
    private async Task<object> ListScenarioRunsAsync(
        [Description("Identifiant du scénario, tel que list_scenarios le donne.")] Guid scenario,
        CancellationToken stop = default)
    {
        var all = await automations.HandleAsync(new GetAutomations(), stop);
        if ((await VisibleAsync(all.Scenarios, stop)).Find(s => s.Id == scenario) is not { } known)
            return new { error = "Ce scénario n'existe pas, ou cette personne n'y a pas accès : lis-les avec list_scenarios." };
        var page = await runs.HandleAsync(new ListScenarioRuns(scenario, 1), stop);
        // Pour un fichier : toutes les pages, et non la première seulement.
        for (var number = 2; Exporting && page.Items.Count < Math.Min(page.Total, Cap(MaxRuns)) && number <= Pages(MaxRuns); number++)
        {
            var next = await runs.HandleAsync(new ListScenarioRuns(scenario, number), stop);
            if (next.Number != number) break;
            page = page with { Items = [.. page.Items, .. next.Items] };
        }
        // Il a pu suivre le mode d'un lieu autrefois : ses anciens départs le diraient.
        if (!known.UsesMode) page = page with { Items = [.. page.Items.Select(r => r.WithoutMode())] };
        var steps = page.Items.SelectMany(r => r.Steps.Select(s => s.DeviceId).Append(r.Why?.Condition?.DeviceId)).ToList();
        var seen = await SeenAsync(steps, stop);
        var rooms = await RoomNamesAsync(page.Items.SelectMany(r => r.Steps).Select(s => s.Room), stop);
        var scenes = await SceneNamesAsync(stop);
        Sources.Add(new AiSource(AiSourceKind.Automations, known.Name));
        return new
        {
            scenario = known.Name, page.Total, shown = page.Items.Count,
            runs = page.Items.Take(Cap(MaxRuns)).Select(r => new
            {
                at = Local(r.At), r.Result, wasAfter = r.Back ? true : (bool?)null,
                heldBy = Held(r.Why, seen), times = r.Count > 1 ? r.Count : (int?)null, until = r.Count > 1 ? Local(r.LastAt) : null, waitingUntil = Local(r.NextAt),
                waits = r.Steps.Where(s => s.Wait is not null).Select(s => new { minutes = s.Wait, restarted = s.Again > 0 ? s.Again : (int?)null, lateMinutes = s.Late }),
                messages = r.Steps.Where(s => s.Told is not null && s.Ask is null).Select(s => new { peopleTold = s.Told!.Length, failed = s.Error is null ? (bool?)null : true }),
                questions = r.Steps.Where(s => s.Ask is not null).Select(s => new
                {
                    peopleAsked = s.Told?.Length ?? 0, minutesToAnswer = s.Ask!.Minutes, answer = s.Ask.Yes switch { true => "oui", false => "non", null => "aucune réponse" },
                }),
                rooms = r.Steps.Where(s => s.Room is not null && s.DeviceId is null).Select(s => new
                {
                    lightsOf = rooms.GetValueOrDefault(s.Room!), s.Data, alreadyDone = s.Already?.Length, failed = s.Error is null ? (bool?)null : true,
                }),
                scenes = r.Steps.Where(s => s.Scene is not null && s.DeviceId is null).Select(s => new
                {
                    launched = scenes.GetValueOrDefault(s.Scene!.Value) ?? GoneScene, alreadyDone = s.Already?.Length, failed = s.Error is null ? (bool?)null : true,
                }),
                houseModes = r.Steps.Where(s => s.Mode is not null).Select(s => new { changedTo = s.Mode!.Mode, failed = s.Error is null ? (bool?)null : true }),
                commands = r.Steps.Where(s => s.Told is null && s.Wait is null && (s is { Room: null, Scene: null, Mode: null } || s.DeviceId is not null)).Select(s => new
                {
                    device = DeviceName(s.DeviceId, seen), element = ElementOf(s.DeviceId, s.Type, s.Element, seen),
                    command = s.DeviceId is { } id && seen.TryGetValue(id, out var d) ? d.Catalog.FindOrder(s.Type)?.Name ?? s.Type : s.Type,
                    failed = s.Error is null ? (bool?)null : true, reason = Reason(s),
                }),
            }),
            more = page.Total > page.Items.Count ? "Les départs plus anciens sont sur la page « Automatismes »." : null,
        };
    }

    [Description("Les commandes programmées, la prochaine d'abord : appareil, commande, jour ou jours de la semaine, heure, prochaine fois, dernier résultat. Comprend les fins prévues des commandes à durée limitée. Avec une période (« qu'est-ce qui part ce week-end ? », « qu'est-ce qui s'est passé cette nuit ? »), donne aussi chaque fois de la période : heure, à venir, sautée, faite ou non, six semaines au plus.")]
    private async Task<object> ListSchedulesAsync(
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("Une période pour lire le calendrier. Absente : seulement la liste.")] NamedPeriod? period = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        device = string.IsNullOrWhiteSpace(device) ? null : device;
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        object? times = null;
        if (period is { } named)
        {
            var (span, error) = Periods.Resolve(named, from, to, clock.GetUtcNow(), Zone);
            if (span is not { } dates) return new { error };
            var read = await calendar.HandleAsync(new GetScheduleCalendar(dates.From, dates.To, device), stop);
            if (read.Error is { } refused) return new { error = refused.Message.ToString() };
            var known = await SeenAsync(read.Value!.Schedules.Select(s => s.DeviceId), stop);
            var mine = read.Value.Schedules.Where(s => s.DeviceId is null || known.ContainsKey(s.DeviceId)).ToDictionary(s => s.Id);
            times = read.Value.Times.Where(t => mine.ContainsKey(t.ScheduleId)).Take(Cap(MaxAutomations)).Select(t => new
            {
                schedule = t.ScheduleId, device = mine[t.ScheduleId].DeviceId is { } card ? known[card].Device.Name : null, at = Local(t.At), state = t.State,
                error = t.Error, sameMinuteAs = t.ConflictWith,
            }).ToList();
        }
        var all = await schedules.HandleAsync(new ListSchedules(device), stop);
        var seen = await SeenAsync(all.Select(s => s.DeviceId), stop);
        var shown = all.Where(s => s.DeviceId is null || seen.ContainsKey(s.DeviceId)).ToList();
        var rooms = await RoomNamesAsync(shown.Select(s => s.Room), stop);
        var scenes = await SceneNamesAsync(stop);
        Sources.Add(new AiSource(AiSourceKind.Automations, "Automatismes"));
        return new
        {
            total = shown.Count, paused = await PausedAsync(stop),
            schedules = shown.Take(Cap(MaxAutomations)).Select(s => new
            {
                s.Id, device = s.DeviceId is { } id ? seen[id].Device.Name : null,
                command = Step(new ScenarioStep(s.DeviceId, s.Type, s.Data, Room: s.Room, Scene: s.Scene), seen, rooms, scenes),
                endOfTimedCommand = s.Undoes is null ? (bool?)null : true,
                date = s.Date, days = s.Date is null ? Days(s.Days) : null, time = s.Sun is null ? s.Time : null,
                sun = s.Sun is { } sun ? new { at = sun, minutesAfter = s.SunOffset } : null, timeZone = s.TimeZone,
                active = s.Enabled, next = Local(s.NextAt), waitingForDevice = s.Waiting ? true : (bool?)null,
                last = s.LastAt is { } at ? new { at = Local(at), result = s.LastResult } : null,
                author = s.Author?.DisplayName,
            }),
            times,
            more = shown.Count > Cap(MaxAutomations) ? "D'autres programmations ne sont pas montrées : la page « Automatismes » les a toutes." : null,
        };
    }

    // --- Ce que ces lectures ont en commun

    /// <summary>Les lieux où rien ne part en ce moment ; null s'il n'y en a pas.</summary>
    private async Task<object?> PausedAsync(CancellationToken stop) =>
        await pauses.HandleAsync(new ListPauses(), stop) is { Count: > 0 } all ? all.Select(p => new { place = p.PlaceName, until = Local(p.Until) }) : null;

    /// <summary>Ce qu'un scénario surveille, ou vérifie avant de partir. Fermé à l'assistant : confidentiel.</summary>
    private static object Watched(ScenarioCondition c, Dictionary<string, Seen> seen)
    {
        if (c.DeviceId is null || !seen.TryGetValue(c.DeviceId, out var target)) return new { device = DeviceName(c.DeviceId, seen) };
        var (device, catalog) = target;
        // L'état d'un élément suit ce qui est ouvert de tous : son nom, et ses états.
        var hidden = device.Ai.Hides(c.Signal) || (c.Kind == AlertKind.State && device.Ai.HidesElementStates);
        var state = c.Kind == AlertKind.State && !hidden ? Elements.FindLasting(device.Contract?.In(Language.Current).Kinds ?? [], c.Signal) : null;
        var signal = hidden ? null : Signal(catalog, c.Kind, c.Signal);
        return new
        {
            device = device.Name, c.Kind, signal = hidden ? "confidentiel" : state?.Name ?? signal?.Name ?? c.Signal,
            element = ElementOf(c.DeviceId, c.Signal, c.Element, seen), state = hidden ? null : StateName(state, c.State),
            c.Comparison, c.Threshold, signal?.Unit,
        };
    }

    /// <summary>Ce qui a retenu un scénario, et la valeur trouvée. Fermée à l'assistant, elle reste confidentielle dans le journal aussi.</summary>
    private static object? Held(ScenarioGate? gate, Dictionary<string, Seen> seen)
    {
        if (gate is null) return null;
        if (gate.Condition is not { } c) return new { reason = gate.Kind };
        if (c.DeviceId is null || !seen.TryGetValue(c.DeviceId, out var target)) return new { reason = gate.Kind, asked = Watched(c, seen) };
        var hidden = target.Device.Ai.Hides(c.Signal) || (c.Kind == AlertKind.State && target.Device.Ai.HidesElementStates);
        var state = c.Kind == AlertKind.State && !hidden ? Elements.FindLasting(target.Device.Contract?.In(Language.Current).Kinds ?? [], c.Signal) : null;
        return new { reason = gate.Kind, asked = Watched(c, seen), found = hidden ? "confidentiel" : gate.Value is null ? "inconnu : appareil hors ligne, ou muet depuis une heure" : StateName(state, gate.Value) };
    }

    /// <summary>Pourquoi une commande a échoué. Les mots d'une carte n'en sont pas : elle peut écrire ce qu'elle veut.</summary>
    private static string? Reason(ScenarioRunStep step) =>
        step.Error is null || step.CommandId is null ? step.Error : step.Error == ScenarioRunner.NoAnswer ? step.Error : "La carte a refusé la commande.";

    private sealed record Seen(Device Device, Catalog Catalog);

    /// <summary>Les appareils nommés que l'assistant peut voir, chacun avec les mots de sa carte.</summary>
    private async Task<Dictionary<string, Seen>> SeenAsync(IEnumerable<string?> ids, CancellationToken stop)
    {
        var wanted = ids.OfType<string>().Distinct().ToArray();
        var found = await Devices.Where(d => wanted.Contains(d.Id)).ToListAsync(stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        return found.ToDictionary(d => d.Id, d => new Seen(d, catalog.For(d.Contract)));
    }

    private async Task<Dictionary<string, Catalog>> WordsAsync(IEnumerable<string> ids, CancellationToken stop) =>
        (await SeenAsync(ids, stop)).ToDictionary(s => s.Key, s => s.Value.Catalog);

    private static Signal? Signal(Dictionary<string, Catalog> words, string device, AlertKind kind, string? code) =>
        words.TryGetValue(device, out var catalog) ? Signal(catalog, kind, code) : null;

    private static Signal? Signal(Catalog catalog, AlertKind kind, string? code) =>
        code is null ? null : catalog.Find(code, kind.IsMeasured() ? SignalKind.Measure : SignalKind.Event);

    private static string DeviceName(string? id, Dictionary<string, Seen> seen) =>
        id is not null && seen.TryGetValue(id, out var d) ? d.Device.Name : "un appareil fermé à l'assistant";

    /// <summary>
    /// Une commande en mots : son nom, et ses réglages courts. Jamais un texte, un dessin ou une liste, ni ce qui est
    /// fermé à l'assistant.
    /// </summary>
    private static object Step(ScenarioStep step, Dictionary<string, Seen> seen, Dictionary<RoomTarget, string> rooms, Dictionary<Guid, string> scenes)
    {
        if (step.Mode is { } mode) return new { command = "Changer le mode de la maison", houseMode = mode.Mode };
        if (step.Scene is { } scene) return new { command = "Lancer une ambiance", scene = scenes.GetValueOrDefault(scene) ?? GoneScene };
        if (step.Room is { } room)
            return new { command = RoomLights.Read(step.Type, step.Data) == true ? "Allumer les lumières" : "Éteindre les lumières", lightsOf = rooms.GetValueOrDefault(room) ?? "une pièce supprimée" };
        // Le texte reste ici : une personne l'a écrit pour d'autres personnes.
        if (step.Wait is { } minutes) return new { waitMinutes = minutes };
        if (step.Ask is { } ask)
            return new { question = "demande d'abord : la suite ne part que si la réponse est Oui", people = ask.People?.Length.ToString() ?? "toutes celles qui voient le lieu", minutesToAnswer = ask.Minutes };
        if (step.Message is { } message) return new { message = "prévient des personnes", people = message.People?.Length.ToString() ?? "toutes celles qui voient le lieu" };
        if (step.DeviceId is null || !seen.TryGetValue(step.DeviceId, out var target))
            return new { device = DeviceName(step.DeviceId, seen), command = step.Type };
        var element = ElementOf(step.DeviceId, step.Type, step.Data?.GetValueOrDefault(Elements.DataKey), seen);
        if (target.Catalog.FindOrder(step.Type) is not { } order) return new { device = target.Device.Name, element, command = step.Type };
        var values = order.Parameters
            .Where(p => IsShort(p) && step.Data?.TryGetValue(p.Code, out var v) == true && v.Length <= MaxValue)
            .ToDictionary(p => p.Name, p => target.Device.Ai.Hides(order, p) ? "confidentiel" : Word(p, step.Data![p.Code]));
        return new { device = target.Device.Name, element, command = order.Name, values = values.Count == 0 ? null : values };
    }

    /// <summary>Le nom de chaque pièce visée, ou celui du lieu quand il l'est en entier.</summary>
    private async Task<Dictionary<RoomTarget, string>> RoomNamesAsync(IEnumerable<RoomTarget?> targets, CancellationToken stop)
    {
        var wanted = targets.OfType<RoomTarget>().Distinct().ToList();
        if (wanted.Count == 0) return [];
        var places = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var rooms = await db.Rooms.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name, stop);
        return wanted.Where(t => places.ContainsKey(t.PlaceId) && (t.RoomId is not { } id || rooms.ContainsKey(id)))
            .ToDictionary(t => t, t => t.RoomId is { } id ? $"{rooms[id]} ({places[t.PlaceId]})" : $"tout le lieu {places[t.PlaceId]}");
    }

    [Description("Les ambiances : plusieurs réglages d'un lieu lancés d'un seul geste (« Soirée film », « Bonne nuit »). Nom, lieu, ce que chacune règle (pour un administrateur seulement), et jusqu'à quand « Remettre comme avant » est proposé après un lancement (undoUntil). Rien ne dit qu'une ambiance est en cours : une lampe a pu changer depuis.")]
    private async Task<object> ListScenesAsync(CancellationToken stop = default)
    {
        var all = await scenes.HandleAsync(new ListScenes(), stop);
        var places = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var seen = await SeenAsync(all.SelectMany(s => s.Steps).Select(s => s.DeviceId!), stop);
        Sources.Add(new AiSource(AiSourceKind.Scenes, T("Ambiances").ToString()));
        return new
        {
            total = all.Count,
            scenes = all.Take(Cap(MaxAutomations)).Select(s => new
            {
                s.Name, place = places.GetValueOrDefault(s.PlaceId), undoUntil = Local(s.BackUntil),
                sets = s.Steps.Length == 0 ? null : s.Steps.Select(step => Step(step, seen, [], [])),
            }),
        };
    }

    [Description("Le mode de la maison de chaque lieu qui s'en sert : present, away (absent), night ou vacation ; depuis quand, et jusqu'à quand s'il a une fin. Un lieu qui ne le montre pas à l'assistant est marqué confidentiel : dis-le sans chercher à le deviner.")]
    private async Task<object> ListHouseModesAsync(CancellationToken stop = default)
    {
        var all = await (from m in db.PlaceModes.AsNoTracking()
                         where m.Enabled
                         join p in db.Places on m.PlaceId equals p.Id
                         orderby p.Name
                         select new { p.Name, Mode = m }).ToListAsync(stop);
        Sources.Add(new AiSource(AiSourceKind.Automations, T("Mode de la maison").ToString()));
        return new
        {
            places = all.Select(x => x.Mode.ForAssistant
                ? new { place = x.Name, mode = (object)x.Mode.Mode, since = Local(x.Mode.Since), until = Local(x.Mode.Until) }
                : (object)new { place = x.Name, mode = "confidentiel : un administrateur peut l'ouvrir à l'assistant dans les réglages du mode" }),
        };
    }

    private const string GoneScene = "une ambiance supprimée";

    private Task<Dictionary<Guid, string>> SceneNamesAsync(CancellationToken stop) => db.Scenes.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, stop);

    /// <summary>L'ampoule visée, par son nom ; null pour une commande de la carte.</summary>
    private static string? ElementOf(string? device, string? type, string? element, Dictionary<string, Seen> seen) =>
        element is null || device is null || !seen.TryGetValue(device, out var target) ? null
        : target.Device.Ai.HidesElementNames && element != Elements.All ? "confidentiel" : DeviceOrders.ElementName(target.Device, type, element);

    private static string? StateName(ElementState? state, string? value) =>
        value is null || state is null ? value : state.Kind == ParameterKind.Switch ? value == "on" ? "oui" : "non"
            : state.Choices.FirstOrDefault(c => c.Code == value)?.Name ?? value;

    private static readonly string[] DayNames = ["lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche"];

    /// <summary>« 12345 » devient « lundi, mardi… » : le modèle n'a pas à savoir que 1 est lundi.</summary>
    internal static string? Days(string? days) =>
        string.IsNullOrEmpty(days) ? null
        : days.Length == 7 ? "tous les jours"
        : string.Join(", ", days.Where(c => c is >= '1' and <= '7').Select(c => DayNames[c - '1']));
}
