using Kiwibi.Application.Trash;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Modes;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modes;
using Kiwibi.Core.Scenarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Scenarios;

/// <summary>« Seulement si ».</summary>
/// <param name="From">« 08:00 ». Vide, comme <paramref name="To"/> : toute la journée.</param>
/// <param name="Night">Seulement quand il fait nuit, au lieu d'heures.</param>
public sealed record ScenarioHours(string? Days, string? From, string? To, string? TimeZone, bool Night = false);

/// <summary>« Et après » : une commande quand la mesure est revenue de l'autre côté de ce second seuil, ou quand l'état a cessé.</summary>
/// <param name="Threshold">Null pour un état.</param>
public sealed record ScenarioReturn(double? Threshold, ScenarioStep? Step);

/// <param name="Why">Pas parti : ce qui l'a retenu, <paramref name="Count"/> fois jusqu'à <paramref name="LastAt"/>.</param>
/// <param name="NextAt">La fin de l'attente en cours.</param>
public sealed record ScenarioRunView(
    DateTimeOffset At, bool Back, ScenarioResult Result, ScenarioRunStep[] Steps, ScenarioGate? Why = null, int Count = 1,
    DateTimeOffset? LastAt = null, DateTimeOffset? NextAt = null)
{
    internal static ScenarioRunView Of(ScenarioRun r) => new(r.At, r.Back, r.Result, r.Steps, r.Why, r.Count, r.LastAt, r.NextAt);

    /// <summary>Sans ce qui dirait où en était la maison : un scénario a pu suivre son mode autrefois.</summary>
    internal ScenarioRunView WithoutMode() => this with
    {
        Why = Why?.Kind == ScenarioGateKind.Mode ? null : Why, Steps = [.. Steps.Where(s => s.Mode is null)],
    };
}

/// <summary>Un départ qui attend de faire la suite, et ce qu'il fera alors.</summary>
/// <param name="Asking">Il attend une réponse, jusqu'à <paramref name="NextAt"/> au plus.</param>
public sealed record WaitingRunView(Guid Id, Guid ScenarioId, string Name, DateTimeOffset NextAt, ScenarioStep[] Next, bool Asking);

/// <param name="Engaged">Parti, il attend d'envoyer sa commande de retour.</param>
/// <param name="Suspended">Pourquoi Kiwibi l'a suspendu de lui-même. Null : c'est une personne, ou il est actif.</param>
/// <param name="Author">La personne au nom de qui les commandes partent ; null si elle a été retirée depuis.</param>
public sealed record ScenarioView(
    Guid Id, string Name, string? DeviceId, AlertKind Kind, string? Signal, Comparison? Comparison, double? Threshold, int Minutes,
    ScenarioHours? Only, ScenarioStep[] Steps, ScenarioReturn? After, bool Enabled, bool Engaged, string? Suspended,
    ScenarioRunView? Last, PersonView? Author, string? State = null, string? Element = null, ScenarioCondition[]? Conditions = null,
    Guid? PlaceId = null, HouseMode[]? Modes = null)
{
    internal bool UsesMode => ModeWords.Uses(Kind, Modes ?? [], Steps.Append(After?.Step));
}

/// <summary>Ce qu'il faut savoir d'un appareil pour le choisir dans un scénario.</summary>
/// <param name="Metrics">Les mesures qu'il a déjà envoyées.</param>
/// <param name="Elements">Ce qu'il porte derrière lui et qui se commande aussi : ses ampoules.</param>
/// <param name="Kind">Sa sorte : son icône et sa teinte dans le calendrier.</param>
public sealed record ScenarioDevice(
    string Id, string Name, Guid PlaceId, bool Online, string[] Capabilities, Dictionary<string, string> State,
    IEnumerable<string> Metrics, DateTimeOffset? ContractAt, List<Element> Elements, DeviceKind Kind, Guid? RoomId);

/// <summary>Une personne qu'un scénario peut prévenir, et ceux de ces lieux qu'elle voit aussi.</summary>
public sealed record ScenarioPerson(Guid Id, string DisplayName, Guid[] PlaceIds);

/// <summary>Tout ce que Kiwibi fait de lui-même, et de quoi le régler.</summary>
public sealed record AutomationsView(
    List<ScenarioView> Scenarios, List<ScheduleView> Schedules, List<ScenarioDevice> Devices, List<ScenarioPerson> People, List<WaitingRunView> Waiting);

public sealed record GetAutomations;

public sealed class GetAutomationsHandler(KiwibiDbContext db, CurrentAccount current, IQueryHandler<ListSchedules, List<ScheduleView>> schedules)
    : IQueryHandler<GetAutomations, AutomationsView>
{
    public async Task<AutomationsView> HandleAsync(GetAutomations query, CancellationToken stop)
    {
        var rows = await db.Scenarios.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).Select(s => new
        {
            Scenario = s,
            Last = db.ScenarioRuns.Where(r => r.ScenarioId == s.Id).OrderByDescending(r => r.LastAt ?? r.At).FirstOrDefault(),
            Author = db.Users.Where(u => u.Id == s.CreatedBy).Select(u => new PersonView(u.Id, u.DisplayName,
                db.Avatars.Where(a => a.UserId == u.Id).Select(a => (DateTimeOffset?)a.At).FirstOrDefault())).FirstOrDefault(),
        }).ToListAsync(stop);
        // En assistance, leurs réglages se lisent, pas leurs départs : ils diraient quand la maison est vide.
        bool Shown(Scenario s) => current.Assistance is null || !s.UsesMode;
        return new AutomationsView(
            [.. rows.Select(r => View(r.Scenario, Shown(r.Scenario) ? Seen(r.Last, current) : null, r.Author))],
            await schedules.HandleAsync(new ListSchedules(null), stop),
            await db.Devices.AsNoTracking().OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new ScenarioDevice(
                d.Id, d.Name, d.PlaceId, d.Online, d.Capabilities, d.State,
                d.Latest.OrderBy(l => l.Metric).Select(l => l.Metric), d.ContractAt, d.Elements,
                Categories.Of(d.Contract, d.Category, d.Latest.Select(l => l.Metric), d.Capabilities), d.RoomId)).ToListAsync(stop),
            await PeopleAsync(stop),
            [.. (await db.ScenarioRuns.AsNoTracking().Where(r => r.Result == ScenarioResult.Waiting && db.Scenarios.Any(s => s.Id == r.ScenarioId))
                    .OrderBy(r => r.NextAt).ToListAsync(stop))
                .Where(r => rows.Find(x => x.Scenario.Id == r.ScenarioId) is not { } row || Shown(row.Scenario))
                .Select(r => new WaitingRunView(r.Id, r.ScenarioId, rows.Find(x => x.Scenario.Id == r.ScenarioId)?.Scenario.Name ?? "", r.NextAt!.Value,
                    [.. r.Rest!.Steps.TakeWhile(x => !x.Holds)], r.Steps[^1].Ask is not null))]);
    }

    /// <summary>Seulement celles qui partagent un lieu avec la personne qui regarde.</summary>
    private async Task<List<ScenarioPerson>> PeopleAsync(CancellationToken stop)
    {
        var places = await db.Places.Select(p => p.Id).ToArrayAsync(stop);
        var members = await db.Memberships.AsNoTracking().Where(m => m.AccountId == current.Id).OrderBy(m => m.User!.DisplayName).ThenBy(m => m.UserId)
            .Select(m => new
            {
                m.UserId, m.User!.DisplayName, All = m.Role == MemberRole.SuperAdministrator,
                Places = db.PlaceAccess.Where(a => a.UserId == m.UserId && places.Contains(a.PlaceId)).Select(a => a.PlaceId).ToArray(),
            }).ToListAsync(stop);
        return [.. members.Select(m => new ScenarioPerson(m.UserId, m.DisplayName, m.All ? places : m.Places)).Where(p => p.PlaceIds.Length > 0)];
    }

    internal static ScenarioRunView? Seen(ScenarioRun? run, CurrentAccount current) =>
        run is null ? null : current.Assistance is null ? ScenarioRunView.Of(run) : ScenarioRunView.Of(run).WithoutMode();

    private static ScenarioView View(Scenario s, ScenarioRunView? last, PersonView? author)
    {
        var settings = SaveScenario.Of(s);
        return new(
            s.Id, s.Name, s.DeviceId, s.Kind, s.Signal, s.Comparison, s.Threshold, s.Minutes, settings.Only, s.Steps, settings.After,
            s.Enabled, s.Engaged, s.Enabled ? null : s.Suspended,
            last, author, s.State, s.Element, s.Conditions, s.PlaceId, s.Modes);
    }
}

/// <summary>Les départs d'un scénario, du plus récent au plus ancien.</summary>
public sealed record ListScenarioRuns(Guid Id, int Page);

public sealed class ListScenarioRunsHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListScenarioRuns, Page<ScenarioRunView>>
{
    public async Task<Page<ScenarioRunView>> HandleAsync(ListScenarioRuns query, CancellationToken stop)
    {
        // Par le scénario : lui seul sait si la personne a accès à son lieu.
        var runs = db.ScenarioRuns.AsNoTracking().Where(r => r.ScenarioId == query.Id && db.Scenarios.Any(s => s.Id == r.ScenarioId));
        if (current.Assistance is not null && await db.Scenarios.AsNoTracking().SingleOrDefaultAsync(s => s.Id == query.Id, stop) is { UsesMode: true })
            runs = runs.Where(r => false);
        var page = await runs.OrderByDescending(r => r.LastAt ?? r.At).ThenBy(r => r.Id).ToPageAsync(await runs.CountAsync(stop), query.Page, stop);
        return new([.. page.Items.Select(r => GetAutomationsHandler.Seen(r, current)!)], page.Total, page.Number, page.Size);
    }
}

/// <summary>Crée un scénario, ou en modifie un. Ses commandes partiront au nom de la personne qui l'enregistre.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SaveScenario(
    Guid? Id, string? Name, string? DeviceId, AlertKind Kind, string? Signal, Comparison? Comparison, double? Threshold, int Minutes,
    ScenarioHours? Only, ScenarioStep[]? Steps, ScenarioReturn? After, bool Enabled, string? State = null, string? Element = null,
    ScenarioCondition[]? Conditions = null, Guid? PlaceId = null, HouseMode[]? Modes = null)
{
    internal static SaveScenario Of(Scenario s) => new(
        s.Id, s.Name, s.DeviceId, s.Kind, s.Signal, s.Comparison, s.Threshold, s.Minutes,
        s.Days is null ? null : new ScenarioHours(s.Days, s.From?.ToString("HH:mm"), s.To?.ToString("HH:mm"), s.TimeZone, s.Night),
        s.Steps, s.ReturnStep is null ? null : new ScenarioReturn(s.ReturnThreshold, s.ReturnStep), true, s.State, s.Element, s.Conditions, s.PlaceId, s.Modes);
}

/// <summary>Un scénario relu : il peut être enregistré.</summary>
/// <param name="Device">Null : il suit le mode de ce lieu, <paramref name="Site"/>.</param>
public sealed record CheckedScenario(
    string Name, Device? Device, Place Site, TimeWindow? Window, ScenarioCondition[] Conditions, ScenarioStep[] Steps, ScenarioStep? ReturnStep, HouseMode[] Modes)
{
    /// <summary>Écrit ces réglages dans le scénario, qu'il soit à garder ou seulement à essayer.</summary>
    internal void Fill(Scenario scenario, SaveScenario command)
    {
        var measured = command.Kind == AlertKind.Measure;
        (scenario.Name, scenario.DeviceId, scenario.Kind) = (Name, Device?.Id, command.Kind);
        scenario.PlaceId = Device is null ? Site.Id : null;
        scenario.Signal = command.Kind is AlertKind.Offline or AlertKind.Online or AlertKind.Mode ? null : command.Signal;
        (scenario.Comparison, scenario.Threshold) = measured ? (command.Comparison, command.Threshold) : (null, null);
        (scenario.State, scenario.Element) = command.Kind == AlertKind.State ? (command.State, command.Element)
            : command.Kind == AlertKind.Mode ? (ModeWords.Write(ModeWords.Read(command.State)!.Value), null) : (null, null);
        scenario.Minutes = command.Kind is AlertKind.Event or AlertKind.Mode ? 0 : command.Minutes;
        (scenario.Days, scenario.From, scenario.To) = (Window?.Days, Window?.From, Window?.To);
        scenario.Night = Window?.Night ?? false;
        scenario.TimeZone = Window is null ? null : command.Only!.TimeZone;
        (scenario.Conditions, scenario.Modes) = (Conditions, Modes);
        (scenario.Steps, scenario.ReturnStep) = (Steps, ReturnStep);
        scenario.ReturnThreshold = ReturnStep is null || !measured ? null : command.After!.Threshold;
        scenario.Enabled = command.Enabled;
    }
}

/// <summary>Vérifie un scénario, avec les droits de la personne qui le donne.</summary>
public sealed class ScenarioCheck(KiwibiDbContext db, AlertRuleCheck rules, CatalogCache catalogs)
{
    public const int MaxSteps = 8;
    public const int MaxConditions = 3;
    public const int MaxWaits = 3;
    /// <summary>Le temps laissé pour répondre à une question.</summary>
    public static readonly int[] AskMinutes = [5, 15, 60];
    /// <summary>Un jour, toutes attentes comprises : au-delà, c'est une commande programmée.</summary>
    public const int MaxWaitMinutes = 24 * 60;

    public async Task<Result<CheckedScenario>> ReadAsync(SaveScenario command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        Device? device = null;
        Place? site;
        if (command.Kind == AlertKind.Mode)
        {
            site = await db.Places.AsNoTracking().SingleOrDefaultAsync(p => p.Id == command.PlaceId, stop);
            if (site is null || !await UsesModesAsync(site.Id, stop)) return Error.Invalid(T("Choisissez un lieu qui se sert des modes de la maison."));
            if (ModeWords.Read(command.State) is null) return Error.Invalid(T("Choisissez le mode qui déclenche le scénario."));
        }
        else
        {
            device = await db.Devices.AsNoTracking().Include(d => d.Place).SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop);
            if (device is null) return Error.Invalid(T("Choisissez l'appareil qui déclenche le scénario."));
            site = device.Place!;
        }
        // Les mêmes conditions qu'une règle d'alerte, sauf une mesure qui change vite : elle ne sert qu'à prévenir.
        if (command.Kind == AlertKind.Silence) return Error.Invalid(T("« Aucun signe » ne déclenche pas de scénario : créez une règle d'alerte."));
        if (command.Kind == AlertKind.Battery) return Error.Invalid(T("La fin d'une batterie ne déclenche pas de scénario : créez une règle d'alerte."));
        if (command.Kind == AlertKind.Change) return Error.Invalid(T("Une mesure qui change vite ne déclenche pas de scénario : créez une règle d'alerte."));
        if (device is not null && await rules.RefuseAsync(new SaveAlertRule(null, name, null, device.Id, command.Kind, command.Signal, command.Comparison,
                command.Threshold, command.Minutes, true, command.State, command.Element), stop) is { } refusal) return refusal;

        HouseMode[] modes = [.. (command.Modes ?? []).Distinct().Order()];
        if (modes.Any(m => !Enum.IsDefined(m))) return Error.Invalid(T("Ce mode n'existe pas."));
        if (modes.Length > 0 && !await UsesModesAsync(site.Id, stop)) return Error.Invalid(T("Ce lieu ne se sert pas des modes de la maison."));
        // « Quand on passe en Absent, seulement si présent » ne partirait jamais.
        if (modes.Length > 0 && command.Kind == AlertKind.Mode) return Error.Invalid(T("Le mode déclenche déjà ce scénario : retirez-le de « Seulement si »."));

        TimeWindow? window = null;
        if (command.Only is { } only)
        {
            (window, var wrong) = TimeWindow.Read(only.Days, only.From, only.To, only.Night);
            if (window is null) return Error.Invalid(wrong!);
            if (window.Night && site.Position is null) return Error.Invalid(NoNight(site.Name));
            if (only.TimeZone is not { Length: > 0 and <= 64 } zone || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
                return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        }

        var conditions = command.Conditions ?? [];
        if (conditions.Length > MaxConditions) return Error.Invalid(T($"« Seulement si » suit {MaxConditions} appareils au plus."));
        foreach (var condition in conditions)
            if (await RefuseAsync(condition, command, name, stop) is { } reason) return Error.Invalid(T($"Seulement si : {reason}"));

        var asked = command.Steps ?? [];
        var waits = asked.Where(x => x?.Wait is not null).ToList();
        if (asked.Length - waits.Count is 0 or > MaxSteps) return Error.Invalid(T($"Un scénario a de 1 à {MaxSteps} étapes, sans compter les attentes."));
        if (waits.Count > MaxWaits) return Error.Invalid(T($"Un scénario attend {MaxWaits} fois au plus."));
        if (waits.Any(x => x.Wait is < 1 or > MaxWaitMinutes) || waits.Sum(x => x.Wait!.Value) > MaxWaitMinutes)
            return Error.Invalid(T("Une attente dure au moins une minute, et toutes ensemble 24 heures au plus."));
        if (asked[^1]?.Wait is not null) return Error.Invalid(T("Après une attente, il faut une étape : que faire ensuite ?"));
        // Une seule : deux questions de suite, c'est déjà un formulaire.
        if (asked.Count(x => x?.Ask is not null) > 1) return Error.Invalid(T("Un scénario pose une question au plus."));
        if (asked[^1]?.Ask is not null) return Error.Invalid(T("Après une question, il faut une étape : que faire si la réponse est Oui ?"));
        var steps = new List<ScenarioStep>();
        foreach (var step in asked)
        {
            if (step?.Wait is { } minutes)
            {
                steps.Add(new ScenarioStep(null, null, null, Wait: minutes));
                continue;
            }
            var read = await ReadAsync(step, T($"Étape {steps.Count + 1}"), command, device, site, stop);
            if (read.Value is null) return read.Error!;
            if (command.Kind == AlertKind.Offline && read.Value.DeviceId == device!.Id) return Error.Invalid(NotHeard(device));
            steps.Add(read.Value);
        }

        ScenarioStep? back = null;
        if (command.After is { } after)
        {
            if (command.Kind is not (AlertKind.Measure or AlertKind.State)) return Error.Invalid(T("« Et après » ne vaut que pour une mesure ou un état."));
            var above = command.Comparison == Comparison.Above;
            // Un état n'a pas de second seuil : il cesse.
            if (command.Kind == AlertKind.Measure && (after.Threshold is not { } limit || !double.IsFinite(limit) || (above ? limit >= command.Threshold : limit <= command.Threshold)))
                return Error.Invalid(above ? T("Le seuil de « Et après » doit être plus bas que le premier.") : T("Le seuil de « Et après » doit être plus haut que le premier."));
            var read = await ReadAsync(after.Step, T("Et après"), command, device, site, stop);
            if (read.Value is null) return read.Error!;
            if (read.Value.Ask is not null) return Error.Invalid(T("« Et après » ne pose pas de question."));
            back = read.Value;
        }
        return new CheckedScenario(name, device, site, window, conditions, [.. steps], back, modes);
    }

    private Task<bool> UsesModesAsync(Guid place, CancellationToken stop) => db.PlaceModes.AnyAsync(m => m.PlaceId == place && m.Enabled, stop);

    /// <summary>Pourquoi cette condition est impossible, ou null.</summary>
    private async Task<Text?> RefuseAsync(ScenarioCondition? condition, SaveScenario command, string name, CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(condition?.DeviceId)) return T("choisissez un appareil.");
        if (condition.Kind is not (AlertKind.Measure or AlertKind.State)) return T("choisissez une mesure ou un état.");
        // « N'importe quelle fenêtre fermée » ne dirait pas que toutes le sont.
        if (condition is { Kind: AlertKind.State, Element: null }) return T("choisissez ce qui doit être dans cet état.");
        if (command.Kind == AlertKind.Offline && condition.DeviceId == command.DeviceId)
            return T("l'appareil surveillé sera hors ligne, Kiwibi n'en saura rien : choisissez-en un autre.");
        var refusal = await rules.RefuseAsync(new SaveAlertRule(null, name, null, condition.DeviceId, condition.Kind, condition.Signal,
            condition.Comparison, condition.Threshold, 0, true, condition.State, condition.Element), stop);
        return refusal is null ? null : refusal.Kind == ErrorKind.NotFound ? T("choisissez un appareil.") : refusal.Message;
    }

    internal static readonly Text Suspended = T("Ce scénario est suspendu, jusqu'à ce que vous le repreniez.");

    private static Text NotHeard(Device device) =>
        T($"« {device.Name} » ne recevra rien puisqu'il sera hors ligne : choisissez un autre appareil à commander.");

    internal static Text NoNight(string place) => T($"Le lieu « {place} » n'a pas de position : Kiwibi en a besoin pour savoir quand il y fait nuit.");

    private async Task<Result<ScenarioStep>> ReadAsync(ScenarioStep? step, Text which, SaveScenario command, Device? trigger, Place site, CancellationToken stop)
    {
        if (step?.Ask is not null || step?.Message is not null)
        {
            var (chosen, words) = step.Ask is { } ask ? (ask.People, ask.Text) : (step.Message!.People, step.Message.Text);
            if (step.Ask is { } question && !AskMinutes.Contains(question.Minutes))
                return Error.Invalid(T($"{which} : laissez 5 minutes, 15 minutes ou 1 heure pour répondre."));
            var (text, wrong) = MessageText.Read(words, command.Kind == AlertKind.Measure);
            if (text is null) return Error.Invalid(T($"{which} : {wrong!}"));
            var people = chosen?.Distinct().ToArray();
            if (people is { Length: 0 }) return Error.Invalid(T($"{which} : choisissez au moins une personne."));
            if (people is not null && people.Except(await db.PlaceReadersAsync(site.AccountId, site.Id, stop)).Any())
                return Error.Invalid(T($"{which} : une des personnes choisies n'a pas accès au lieu « {site.Name} »."));
            return step.Ask is { Minutes: var minutes } ? new ScenarioStep(null, null, null, Ask: new(people, text, minutes))
                : new ScenarioStep(null, null, null, new ScenarioMessage(people, text));
        }
        if (step?.Scene is { } scene)
        {
            if (await db.Scenes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == scene, stop) is not { } found)
                return Error.Invalid(T($"{which} : choisissez une ambiance."));
            return command.Kind == AlertKind.Offline && found.Steps.All(s => s.DeviceId == trigger!.Id) ? Error.Invalid(NotHeard(trigger!))
                : new ScenarioStep(null, SceneSteps.Order, [], Scene: found.Id);
        }
        if (step?.Mode is { } mode)
            return !Enum.IsDefined(mode.Mode) || !await UsesModesAsync(mode.PlaceId, stop)
                ? Error.Invalid(T($"{which} : choisissez un mode, et un lieu qui se sert des modes de la maison."))
                : new ScenarioStep(null, null, null, Mode: mode);
        if (step?.Room is { } room)
        {
            if (RoomLights.Read(step.Type, step.Data) is not { } on) return Error.Invalid(T($"{which} : choisissez d'allumer ou d'éteindre."));
            return await RoomLights.RefuseAsync(db, await catalogs.GetAsync(Language.Current, stop), room, stop) is { } reason
                ? Error.Invalid(Join(" : ", which, reason)) : new ScenarioStep(null, RoomLights.Order, RoomLights.Data(on), Room: room);
        }
        var id = step?.DeviceId;
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, stop) is not { } device)
            return Error.Invalid(T($"{which} : choisissez un appareil."));
        var read = DeviceOrders.ReadLater(device, await catalogs.GetAsync(Language.Current, stop), step!.Type, step.Data);
        return read.Error is { } refusal ? Error.Invalid(T($"{which} : {refusal.Message}"))
            : new ScenarioStep(device.Id, read.Value.Order.Code, read.Value.Data);
    }
}

public sealed class SaveScenarioHandler(
    KiwibiDbContext db, CurrentAccount current, ScenarioCheck check, TimeProvider clock, IConfiguration configuration, IAccountNotifier notifier)
    : ICommandHandler<SaveScenario, Done>
{
    public async Task<Result<Done>> HandleAsync(SaveScenario command, CancellationToken stop)
    {
        var known = command.Id is { } id ? await db.Scenarios.SingleOrDefaultAsync(s => s.Id == id, stop) : null;
        if (command.Id is not null && known is null) return Error.NotFound;
        var answer = await check.ReadAsync(command, stop);
        if (answer.Value is not { } read) return answer.Error!;

        if (known is null)
        {
            var max = configuration.GetValue("Kiwibi:MaxScenarios", 30);
            if (await db.Scenarios.IgnoreQueryFilters().CountAsync(s => s.AccountId == current.Id, stop) >= max)
                return new Error(ErrorKind.Conflict, T($"Un compte a {max} scénarios au plus : supprimez-en un."));
            db.Scenarios.Add(known = new Scenario { Name = read.Name, DeviceId = read.Device?.Id, Steps = read.Steps, CreatedAt = clock.GetUtcNow() });
        }
        read.Fill(known, command);
        known.Restart(current.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(read.Site.AccountId, read.Site.Id, "scenario", read.Device?.Id ?? "");
        return new Done();
    }
}

/// <summary>Suspend un scénario, ou le reprend. Repris, il part au nom de la personne qui le reprend.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record EnableScenario(Guid Id, bool Enabled);

public sealed class EnableScenarioHandler(
    KiwibiDbContext db, CurrentAccount current, ScenarioCheck check, TimeProvider clock, IAccountNotifier notifier)
    : ICommandHandler<EnableScenario, Done>
{
    public async Task<Result<Done>> HandleAsync(EnableScenario command, CancellationToken stop)
    {
        if (await db.Scenarios.Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place).SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } scenario) return Error.NotFound;
        if (scenario.Enabled == command.Enabled) return new Done();
        // Une carte a pu changer depuis : mieux vaut le dire maintenant.
        if (command.Enabled && (await check.ReadAsync(SaveScenario.Of(scenario), stop)).Error is { } refusal) return refusal;
        scenario.Enabled = command.Enabled;
        scenario.Restart(command.Enabled ? current.UserId : scenario.CreatedBy, clock.GetUtcNow());
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(scenario.AccountId, scenario.Site.Id, "scenario", scenario.DeviceId ?? "");
        return new Done();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteScenario(Guid Id);

public sealed class DeleteScenarioHandler(KiwibiDbContext db, TrashBin bin) : ICommandHandler<DeleteScenario, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteScenario command, CancellationToken stop) =>
        await bin.PutAsync(db.Scenarios.Where(s => s.Id == command.Id), stop) ? new Done() : Error.NotFound;
}

/// <summary>Arrête l'attente d'un départ : ce qui devait suivre ne partira pas.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record StopScenarioRun(Guid Id);

public sealed class StopScenarioRunHandler(KiwibiDbContext db, IAccountNotifier notifier) : ICommandHandler<StopScenarioRun, Done>
{
    public async Task<Result<Done>> HandleAsync(StopScenarioRun command, CancellationToken stop)
    {
        // Par le scénario : lui seul sait si la personne a accès à son lieu.
        var scenario = await db.ScenarioRuns.Where(r => r.Id == command.Id)
            .Join(db.Scenarios, r => r.ScenarioId, s => s.Id, (r, s) => new { s.AccountId, s.DeviceId, Place = s.PlaceId ?? s.Device!.PlaceId }).FirstOrDefaultAsync(stop);
        if (scenario is null) return Error.NotFound;
        if (await db.ScenarioRuns.Where(r => r.Id == command.Id && r.Result == ScenarioResult.Waiting).ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Result, ScenarioResult.Stopped).SetProperty(r => r.NextAt, (DateTimeOffset?)null), stop) == 0)
            return new Error(ErrorKind.Conflict, T("L'attente est déjà terminée."));
        var run = await db.ScenarioRuns.SingleAsync(r => r.Id == command.Id, stop);
        if (run.Steps[^1].Ask is not null) run.Steps = [.. run.Steps[..^1], run.Steps[^1] with { Error = "Arrêté avant la réponse." }];
        await db.SaveChangesAsync(stop);
        await db.ReleaseAsync(run, stop);
        await notifier.NotifyAsync(scenario.AccountId, scenario.Place, "scenario", scenario.DeviceId ?? "");
        return new Done();
    }
}
