using System.ComponentModel;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <param name="Now">Ce que la règle surveille est déjà vrai : elle préviendra aussitôt, ou après son délai.</param>
/// <param name="Value">La valeur qui dépasse déjà le seuil.</param>
public sealed record WatchedDeviceView(string Id, string Name, bool Now, double? Value);

/// <param name="Current">Les valeurs en vigueur, pour un réglage que la carte annonce.</param>
/// <param name="Expired">Trop ancienne pour partir : voir <see cref="ProposalCards.CommandLifetime"/>.</param>
/// <param name="Sent">La commande envoyée, et ce qu'elle est devenue.</param>
/// <param name="When">Pour une commande à programmer ; <c>Upcoming</c> : ses trois prochaines fois.</param>
/// <param name="Automatic">Partie sans attendre l'accord de la personne, qui l'avait choisi.</param>
/// <param name="Minutes">Pour une durée, après laquelle Kiwibi remet la valeur d'avant.</param>
/// <param name="Room">Les lumières d'une pièce, au lieu d'un appareil (<paramref name="DeviceId"/> est alors vide) ; <paramref name="Lights"/> : celles d'aujourd'hui.</param>
/// <param name="Scene">Une ambiance à lancer, au lieu d'un appareil (<paramref name="DeviceId"/> est alors vide). À lancer tout de suite :
/// <paramref name="Changes"/>, ce qui changerait maintenant, et <paramref name="Missed"/>, ce qui ne répondrait pas.</param>
/// <param name="Run">Ce que le lancement vient de donner : seulement dans la réponse à l'accord.</param>
public sealed record ProposedCommandView(
    string DeviceId, string Type, string Title, Dictionary<string, string> Data, Dictionary<string, string> Current, bool Online, bool Expired,
    DeviceCommandView? Sent, ProposedTime? When, List<DateTimeOffset> Upcoming, bool Automatic = false, int? Minutes = null,
    RoomTarget? Room = null, List<string>? Lights = null, Guid? Scene = null, string[]? Changes = null, string[]? Missed = null, SceneRunView? Run = null);

/// <param name="Open">Ses alertes en cours, que le changement fermerait.</param>
/// <param name="Alerts">Toutes ses alertes, en cours et passées, qu'une suppression effacerait.</param>
/// <param name="Outdated">La règle a été changée ou supprimée depuis : la fiche ne peut plus servir.</param>
public sealed record ProposedChangeView(RuleGesture Gesture, ProposedRule Before, ProposedRule After, bool Enabled, int Open, int Alerts, bool Outdated);

/// <param name="Names">Le nom de ses appareils, par identifiant ; il manque ceux qui n'existent plus.</param>
/// <param name="Elements">Ce que portent ceux qui ont des éléments (des ampoules), pour les nommer.</param>
/// <param name="People">Les personnes à prévenir qui ont encore accès au lieu, par identifiant.</param>
public sealed record ProposedScenarioView(
    SaveScenario Settings, Dictionary<string, string> Names, Dictionary<string, List<Element>> Elements, Dictionary<Guid, string> People);

/// <param name="Rule">La règle à créer, ou null pour une autre sorte de fiche.</param>
/// <param name="Target">Le nom du lieu ou de l'appareil. Null s'il n'existe plus, ou n'est plus visible.</param>
/// <param name="Devices">Pour une fiche en attente : les appareils que la règle surveillerait aujourd'hui.</param>
/// <param name="Same">Le nom d'une règle déjà active qui surveille la même chose.</param>
public sealed record ProposalView(
    Guid Id, ProposalState State, ProposedRule? Rule, ProposedCommandView? Command, string? Target, List<WatchedDeviceView> Devices, string? Same,
    ProposedChangeView? Change = null, ProposedScenarioView? Scenario = null, ProposedMessageView? Message = null);

/// <summary>Ce qu'une fiche montre. Tout est relu dans la base : rien ne vient du modèle que la règle ou la commande elle-même.</summary>
public sealed class ProposalCards(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, SceneSender scenes, TimeProvider clock)
{
    /// <summary>Retrouvée le lendemain dans l'historique, une commande ne doit plus pouvoir partir.</summary>
    public static readonly TimeSpan CommandLifetime = TimeSpan.FromMinutes(10);

    /// <remarks>Programmée, elle peut attendre : la fiche ne périme que si sa date est passée.</remarks>
    internal async Task<bool> IsExpiredAsync(AiProposal proposal, CancellationToken stop)
    {
        if (proposal.Command is not { } command) return false;
        if (command.When is not { } when) return clock.GetUtcNow() - proposal.CreatedAt > CommandLifetime;
        var place = when.Sun is null ? null : await PositionAsync(command, stop);
        // Le lieu n'a plus de position : ce n'est pas la date qui est passée. L'enregistrement le dira.
        return (when.Sun is null || place is not null) && when.Upcoming(clock.GetUtcNow(), 1, place).Count == 0;
    }

    internal async Task<(double Latitude, double Longitude)?> PositionAsync(ProposedCommand command, CancellationToken stop) => (command.Scene is { } scene
        ? await db.Places.AsNoTracking().SingleOrDefaultAsync(p => db.Scenes.Any(s => s.Id == scene && s.PlaceId == p.Id), stop)
        : command.Room is { } room ? await db.Places.AsNoTracking().SingleOrDefaultAsync(p => p.Id == room.PlaceId, stop)
        : await db.Devices.AsNoTracking().Where(d => d.Id == command.DeviceId).Select(d => d.Place).SingleOrDefaultAsync(stop))?.Position;

    /// <summary>Ceux qui ont déjà envoyé cette mesure ou cet événement, ou dont la carte ou le type l'annonce.</summary>
    internal async Task<List<WatchedDeviceView>> WatchedAsync(ProposedRule rule, bool forAssistant, CancellationToken stop)
    {
        var devices = await db.Devices.AsNoTracking().Include(d => d.Latest).Include(d => d.ElementRooms).AsSplitQuery()
            .Where(d => (rule.DeviceId != null ? d.Id == rule.DeviceId : d.PlaceId == rule.PlaceId
                    && (rule.RoomId == null || (rule.Kind == AlertKind.State ? d.ElementRooms.Any(e => e.RoomId == rule.RoomId) : d.RoomId == rule.RoomId)))
                && (!forAssistant || d.ForAssistant))
            .OrderBy(d => d.Name).ThenBy(d => d.Id).ToListAsync(stop);
        var numbers = rule.Kind.IsMeasured() || rule.Kind == AlertKind.Battery;
        if (rule.Kind == AlertKind.Event || numbers)
        {
            if (forAssistant) devices.RemoveAll(d => d.Ai.Hides(rule.Signal));
            var code = rule.Signal!.Split('.', 2)[0];
            var ids = devices.Select(d => d.Id).ToArray();
            var reported = numbers ? [] : await db.Events
                .Where(e => ids.Contains(e.DeviceId) && (e.Signal == code || e.Signal!.StartsWith(code + "."))).Select(e => e.DeviceId).Distinct().ToListAsync(stop);
            devices.RemoveAll(d => !(reported.Contains(d.Id)
                || d.Contract?.Signals.Any(s => s.Code == code) == true
                || (numbers && d.Latest.Any(l => Thresholds.Covers(rule.Signal, l.Metric)))));
        }
        if (rule.Kind == AlertKind.State)
        {
            var kind = Elements.Split(rule.Signal)?.Kind;
            devices.RemoveAll(d => !d.Elements.Any(e => e.Kind == kind && Concerns(rule, d, e)));
        }
        return [.. devices.Select(d => Look(d, rule))];
    }

    /// <summary>Même règle que AlertWatcher : un objet n'a que sa pièce à lui, jamais celle de sa carte.</summary>
    private static bool Concerns(ProposedRule rule, Device device, Element element) => (rule.Element is null || element.Id == rule.Element)
        && (rule.RoomId is null || device.ElementRooms.Any(r => r.Element == element.Id && r.RoomId == rule.RoomId));

    private static WatchedDeviceView Look(Device device, ProposedRule rule)
    {
        if (rule.Kind == AlertKind.Offline) return new(device.Id, device.Name, !device.Online && device.LastSeenAt is not null, null);
        if (rule.Kind == AlertKind.State && Elements.Split(rule.Signal) is var (_, code))
            return new(device.Id, device.Name, device.Online
                && device.Elements.Any(e => rule.Signal!.StartsWith(e.Kind + ".") && Concerns(rule, device, e) && Elements.IsIn(e, code, rule.State!) == true), null);
        // Hors ligne, la dernière valeur est ancienne : elle ne prouve plus rien. Même règle que AlertWatcher.
        if (rule.Kind != AlertKind.Measure || !device.Online) return new(device.Id, device.Name, false, null);
        var passed = device.Latest.Where(l => Thresholds.Covers(rule.Signal!, l.Metric) && rule.Comparison!.Value.Passed(l.Value, rule.Threshold!.Value))
            .Select(l => l.Value).ToList();
        return new(device.Id, device.Name, passed.Count > 0,
            passed.Count == 0 ? null : rule.Comparison == Comparison.Above ? passed.Max() : passed.Min());
    }

    public async Task<ILookup<Guid, ProposalView>> ByMessageAsync(Guid conversation, CancellationToken stop)
    {
        var cards = new List<(Guid Message, ProposalView View)>();
        foreach (var proposal in await db.AiProposals.AsNoTracking().Where(p => p.ConversationId == conversation)
                     .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(stop))
            cards.Add((proposal.MessageId, await ShowAsync(proposal, stop)));
        return cards.ToLookup(c => c.Message, c => c.View);
    }

    public async Task<ProposalView?> FindAsync(Guid id, CancellationToken stop) =>
        await db.AiProposals.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, stop) is { } proposal ? await ShowAsync(proposal, stop) : null;

    private Task<ProposalView> ShowAsync(AiProposal proposal, CancellationToken stop) =>
        proposal.Command is { } command ? ShowAsync(proposal, command, stop)
        : proposal.Change is { } change ? ShowAsync(proposal, change, stop)
        : proposal.Message is { } message ? ShowAsync(proposal, message, stop)
        : proposal.Scenario is { } scenario ? ShowAsync(proposal, scenario, stop) : ShowAsync(proposal, proposal.Rule!, stop);

    private async Task<ProposalView> ShowAsync(AiProposal proposal, SaveScenario scenario, CancellationToken stop)
    {
        var ids = scenario.Steps!.Append(scenario.After?.Step).OfType<ScenarioStep>().Select(s => s.DeviceId)
            .Concat((scenario.Conditions ?? []).Select(c => c.DeviceId)).Append(scenario.DeviceId).ToArray();
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Name, d.Elements }).ToListAsync(stop);
        var names = devices.ToDictionary(d => d.Id, d => d.Name);
        var elements = devices.Where(d => d.Elements.Count > 0).ToDictionary(d => d.Id, d => d.Elements);
        var told = scenario.Steps!.Append(scenario.After?.Step).SelectMany(s => s?.Message?.People ?? []).Distinct().ToArray();
        var people = told.Length == 0 ? [] : (await ReadersAsync(scenario.DeviceId!, stop)).Where(p => told.Contains(p.Id)).ToDictionary(p => p.Id, p => p.Name);
        return new(proposal.Id, proposal.State, null, null, names.GetValueOrDefault(scenario.DeviceId!),
            proposal.State == ProposalState.Pending ? await WatchedAsync(scenario.Watches(), false, stop) : [], null, null, new(scenario, names, elements, people));
    }

    /// <summary>Le message, avec ce que Kiwibi y ajoutera : la personne le lit avant de l'envoyer.</summary>
    private async Task<ProposalView> ShowAsync(AiProposal proposal, ProposedMessage message, CancellationToken stop)
    {
        var author = await db.Users.AsNoTracking().Where(u => u.Id == current.UserId).Select(u => new { u.DisplayName, u.Email }).SingleAsync(stop);
        return new(proposal.Id, proposal.State, null, null, Creator.Name, [], null, Message: new(message.Subject, message.Text, author.DisplayName, author.Email ?? ""));
    }

    internal sealed record Reader(Guid Id, string Name);

    /// <summary>Les personnes qui ont accès au lieu de cet appareil : celles qu'il peut prévenir.</summary>
    internal async Task<List<Reader>> ReadersAsync(string device, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().Where(d => d.Id == device).Select(d => new { d.AccountId, d.PlaceId }).SingleOrDefaultAsync(stop) is not { } at) return [];
        var ids = await db.PlaceReadersAsync(at.AccountId, at.PlaceId, stop);
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new Reader(u.Id, u.DisplayName)).ToListAsync(stop);
    }

    private async Task<ProposalView> ShowAsync(AiProposal proposal, ProposedRuleChange change, CancellationToken stop)
    {
        var alerts = db.Alerts.Where(a => a.RuleId == change.RuleId && a.OpenedAt != null);
        return new(proposal.Id, proposal.State, null, null, await TargetAsync(change.Before, stop), [], null, new(
            change.Gesture, change.Before, change.After, change.Enabled, await alerts.CountAsync(a => a.ClosedAt == null, stop),
            await alerts.CountAsync(stop), proposal.State == ProposalState.Pending && !await IsCurrentAsync(change, stop)));
    }

    /// <summary>La règle est-elle encore telle que la fiche la décrit ?</summary>
    internal async Task<bool> IsCurrentAsync(ProposedRuleChange change, CancellationToken stop) =>
        await db.AlertRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == change.RuleId, stop) is { } rule
        && rule.Enabled == change.Enabled && ProposedRule.Of(rule) == change.Before;

    private async Task<ProposalView> ShowAsync(AiProposal proposal, ProposedCommand command, CancellationToken stop)
    {
        if (command.Scene is { } id)
        {
            var scene = await db.Scenes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, stop);
            var expired = await IsExpiredAsync(proposal, stop);
            // À lancer tout de suite : ce qui changerait à cet instant. Programmée, elle sera ce qu'elle sera à l'heure dite.
            var (changes, missed) = scene is not null && proposal.State == ProposalState.Pending && command.When is null && !expired
                ? await scenes.PreviewAsync(scene, stop) : (null, null);
            return new(proposal.Id, proposal.State, null, new("", command.Type, command.Title, command.Data, [], true, expired, null, command.When,
                await UpcomingAsync(command, stop), Scene: id, Changes: changes, Missed: missed), scene?.Name, [], null);
        }
        if (command.Room is { } room)
        {
            var gone = await RoomLights.MissingAsync(db, room, stop) is not null;
            var name = gone ? null : room.RoomId is { } within
                ? await db.Rooms.Where(r => r.Id == within).Select(r => r.Name).SingleAsync(stop) : await db.Places.Where(p => p.Id == room.PlaceId).Select(p => p.Name).SingleAsync(stop);
            var lights = gone ? [] : await RoomLights.OfTargetAsync(db, await catalogs.GetAsync(Language.Current, stop), room, stop);
            return new(proposal.Id, proposal.State, null, new("", command.Type, command.Title, command.Data, [], true, await IsExpiredAsync(proposal, stop), null, command.When,
                await UpcomingAsync(command, stop), Room: room, Lights: [.. lights.Select(l => l.Name)]), name, [], null);
        }
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop);
        var order = device is null ? null : (await catalogs.GetAsync(stop)).For(device.Contract).FindOrder(command.Type);
        var sent = proposal.CommandId is { } known
            ? await db.Commands.Where(c => c.Id == known).Select(DeviceCommandView.Of(db)).SingleOrDefaultAsync(stop) : null;
        return new(proposal.Id, proposal.State, null, new(command.DeviceId!, command.Type, command.Title, command.Data,
            order?.Current(device!.State) ?? [], device?.Online == true, await IsExpiredAsync(proposal, stop), sent, command.When,
            await UpcomingAsync(command, stop), proposal.Automatic, command.Minutes), device?.Name, [], null);
    }

    /// <summary>Les trois prochaines fois d'une commande à programmer.</summary>
    internal async Task<List<DateTimeOffset>> UpcomingAsync(ProposedCommand command, CancellationToken stop) =>
        command.When?.Upcoming(clock.GetUtcNow(), 3, command.When.Sun is null ? null : await PositionAsync(command, stop)) ?? [];

    private async Task<ProposalView> ShowAsync(AiProposal proposal, ProposedRule rule, CancellationToken stop)
    {
        var target = await TargetAsync(rule, stop);
        if (proposal.State != ProposalState.Pending || target is null) return new(proposal.Id, proposal.State, rule, null, target, [], null);
        var same = await db.AlertRules.Where(r => r.Enabled && r.Kind == rule.Kind && r.PlaceId == rule.PlaceId && r.RoomId == rule.RoomId && r.DeviceId == rule.DeviceId
                && r.Signal == rule.Signal && r.Comparison == rule.Comparison && r.Threshold == rule.Threshold && r.Minutes == rule.Minutes)
            .OrderBy(r => r.Name).Select(r => r.Name).FirstOrDefaultAsync(stop);
        return new(proposal.Id, proposal.State, rule, null, target, await WatchedAsync(rule, false, stop), same);
    }

    private Task<string?> TargetAsync(ProposedRule rule, CancellationToken stop) => rule.DeviceId is { } device
        ? db.Devices.Where(d => d.Id == device).Select(d => (string?)d.Name).SingleOrDefaultAsync(stop)
        : rule.RoomId is { } room ? db.Rooms.Where(r => r.Id == room).Select(r => (string?)r.Name).SingleOrDefaultAsync(stop)
        : db.Places.Where(p => p.Id == rule.PlaceId).Select(p => (string?)p.Name).SingleOrDefaultAsync(stop);
}

/// <summary>Une fiche préparée : une seule de ces choses.</summary>
/// <param name="Automatic">Une commande à envoyer sans attendre l'accord de la personne : voir <see cref="CommandTools"/>.</param>
public sealed record ProposalDraft(
    ProposedRule? Rule = null, ProposedCommand? Command = null, ProposedRuleChange? Change = null, SaveScenario? Scenario = null,
    bool Automatic = false, ProposedMessage? Message = null);

/// <summary>Les fiches préparées pendant une réponse, dans l'ordre. Elles ne sont gardées qu'avec elle.</summary>
public sealed class ProposalDrafts
{
    public const int Max = 3;
    public List<ProposalDraft> Items { get; } = [];

    /// <summary>Faux s'il y en a déjà trop : la personne doit pouvoir toutes les lire.</summary>
    internal bool HasRoom => Items.Count < Max;
    internal static readonly object Full = Refused($"{Max} fiches au plus par réponse.");

    internal static object Refused(string reason) => new { error = reason };

    /// <summary>« Température, Serre », dans la limite d'un nom.</summary>
    internal static string TitleOf(string subject, string target)
    {
        var title = $"{subject}, {target}";
        return title.Length <= Names.MaxLength ? title : title[..(Names.MaxLength - 1)].TrimEnd() + "…";
    }
}

/// <summary>
/// Ce qu'une IA peut préparer pour la personne. Rien n'est créé ici : la règle est vérifiée, puis montrée sur une fiche
/// que seule la personne peut accepter.
/// </summary>
public sealed class RuleTools(KiwibiDbContext db, CatalogCache catalogs, AlertRuleCheck check, ProposalCards cards, ProposalDrafts drafts)
{
    private const int DefaultSilence = 10, DefaultSpan = 60;

    public AIFunction[] All() => [ReadingTools.Tool(ProposeRuleAsync, "propose_alert_rule")];

    [Description("Prépare une règle d'alerte et la montre à la personne sur une fiche, avec un bouton pour la créer. Ne crée rien. Donner soit un appareil, soit un lieu, avec une pièce si la règle ne vaut que pour elle.")]
    private async Task<object> ProposeRuleAsync(
        [Description("offline : plus de nouvelles ; online : retour en ligne ; measure : une mesure passe un seuil ; change : une mesure monte ou descend vite (« prend 3 °C en une heure ») ; event : un événement est signalé ; battery : la batterie sera vide dans moins de « minutes » (Kiwibi le prévoit d'après la dernière décharge complète, et se tait tant qu'il n'en a pas vu).")] AlertKind kind,
        [Description("Identifiant de l'appareil à surveiller, si la règle vaut pour lui seul.")] string? device = null,
        [Description("Nom exact du lieu, tel que list_devices le donne, si la règle vaut pour tous ses appareils, ou pour ceux d'une de ses pièces.")] string? place = null,
        [Description("Nom exact d'une pièce de ce lieu, si la règle vaut pour ce qui y est rangé seulement.")] string? room = null,
        [Description("Code de la mesure ou de l'événement. Absent pour offline, online et battery.")] string? signal = null,
        [Description("Pour measure ; pour change, above : elle monte, below : elle descend.")] Comparison? comparison = null,
        [Description("Pour measure : le seuil. Pour change : de combien elle doit bouger, toujours positif. Dans l'unité de la mesure.")] double? threshold = null,
        [Description("Durée en minutes avant de prévenir ; pour online, absence minimale ; pour change, durée pendant laquelle le mouvement se mesure, de 15 à 1440 ; pour battery, combien de temps avant la fin, de 60 à 1440. Absent : 10 pour offline, 60 pour change, 120 pour battery, 0 sinon.")] int? minutes = null,
        [Description("Vrai seulement si la personne demande à être prévenue même la nuit, ou pendant ses heures calmes.")] bool urgent = false,
        CancellationToken stop = default)
    {
        (device, place, room, signal) = (Given(device), Given(place), Given(room), Given(signal));
        if (device is null == place is null || (device is not null && room is not null)) return ProposalDrafts.Refused("Donne un appareil ou un lieu, pas les deux. Une pièce va avec son lieu.");
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        if (kind == AlertKind.State) return ProposalDrafts.Refused("Une règle sur un état qui dure se crée dans la page « Alertes ».");
        // L'accord de la personne surveillée se donne à l'écran, jamais par un assistant.
        if (kind == AlertKind.Silence)
            return ProposalDrafts.Refused("Une règle « aucun signe » (veiller sur un proche) demande l'accord de la personne qui vit là : elle se crée à l'écran, page « Automatismes », bouton « Créer », puis « Veiller sur un proche ».");

        Device? one = null;
        Place? whole = null;
        Room? within = null;
        if (device is not null)
        {
            one = await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == device && d.ForAssistant, stop);
            if (one is null) return ReadingTools.Missing;
            if (one.Ai.Hides(kind == AlertKind.Battery ? BatteryReader.Metric : signal)) return ReadingTools.Confidential;
        }
        else
        {
            (whole, within, var refused) = await NamedRooms.FindAsync(db, place!, room, stop);
            if (whole is null) return refused!;
        }

        // Une règle d'événement vaut pour « motion », jamais pour « motion.garden ».
        signal = kind switch { AlertKind.Measure or AlertKind.Change => signal, AlertKind.Event => signal?.Split('.', 2)[0], AlertKind.Battery => BatteryReader.Metric, _ => null };
        var measured = kind.IsMeasured();
        var delay = kind == AlertKind.Event ? 0 : minutes ?? kind switch { AlertKind.Offline => DefaultSilence, AlertKind.Change => DefaultSpan, AlertKind.Battery => BatteryNotice.Usual, _ => 0 };
        var target = one?.Name ?? within?.Name ?? whole!.Name;
        var rule = new ProposedRule(target, whole?.Id, one?.Id, kind, signal, measured ? comparison : null, measured ? threshold : null, delay, RoomId: within?.Id, Urgent: urgent);
        if (await check.RefuseAsync(rule.ToCommand(), stop) is { } refusal) return ProposalDrafts.Refused(refusal.Message.ToString());

        var catalog = await catalogs.GetAsync(stop);
        foreach (var contract in await db.Devices.Where(d => d.Contract != null && (one != null ? d.Id == one.Id : d.PlaceId == whole!.Id))
                     .Select(d => d.Contract).ToListAsync(stop)) catalog = catalog.For(contract);
        var subject = kind switch
        {
            AlertKind.Offline => "Hors ligne",
            AlertKind.Online => "Retour en ligne",
            AlertKind.Battery => "Batterie bientôt vide",
            _ => catalog.Find(signal!, measured ? SignalKind.Measure : SignalKind.Event)!.Name,
        };
        rule = rule with { Name = ProposalDrafts.TitleOf(subject, target) };

        var watched = await cards.WatchedAsync(rule, true, stop);
        if (watched.Count == 0)
            return ProposalDrafts.Refused(kind is AlertKind.Offline or AlertKind.Online ? "Aucun appareil n'est rangé là." : "Aucun appareil visé n'envoie cela, pour autant que Kiwibi le sache.");
        if (!drafts.Items.Contains(new(rule))) drafts.Items.Add(new(rule));
        return new
        {
            shown = true, created = false, rule = rule.Name, target, devices = watched.Select(d => d.Name),
            alreadyTrue = watched.Where(d => d.Now).Select(d => new { d.Name, d.Value }),
        };
    }

    private static string? Given(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal static class ProposedRules
{
    /// <param name="id">La règle à changer. Null : une nouvelle.</param>
    internal static SaveAlertRule ToCommand(this ProposedRule rule, Guid? id = null, bool enabled = true) =>
        new(id, rule.Name, rule.PlaceId, rule.DeviceId, rule.Kind, rule.Signal, rule.Comparison, rule.Threshold, rule.Minutes, enabled, rule.State, rule.Element, rule.RoomId, rule.Urgent, Modes: rule.Modes);
}

public sealed record GetProposal(Guid Id);

public sealed class GetProposalHandler(ProposalCards cards) : IQueryHandler<GetProposal, ProposalView?>
{
    public Task<ProposalView?> HandleAsync(GetProposal query, CancellationToken stop) => cards.FindAsync(query.Id, stop);
}

/// <summary>Crée ou change la règle d'une fiche, envoie sa commande ou la programme. Rend la fiche telle qu'elle est devenue.</summary>
/// <param name="Rule">La règle telle que la personne l'a modifiée. Null : telle que proposée. Seulement pour une règle à créer.</param>
[AllowedFor(MemberRole.Administrator)]
/// <param name="Automatic">Envoyée par l'assistant lui-même, la personne l'ayant choisi : ce n'est pas un appui sur la fiche.</param>
public sealed record AcceptProposal(Guid Id, ProposedRule? Rule, bool Automatic = false);

public sealed class AcceptProposalHandler(
    KiwibiDbContext db, ProposalCards cards, ICommandHandler<SaveAlertRule, Done> save, ICommandHandler<DeleteAlertRule, Done> delete,
    ICommandHandler<SendDeviceCommand, DeviceCommandView> send, ICommandHandler<SaveSchedule, Done> plan, ICommandHandler<SaveScenario, Done> automate,
    ICommandHandler<RunScene, SceneRunView> launch,
    CurrentAccount current)
    : ICommandHandler<AcceptProposal, ProposalView>
{
    internal static readonly Error Decided = new(ErrorKind.Conflict, T("Cette fiche a déjà servi."));
    private static readonly Error Expired = new(ErrorKind.Conflict, T("Cette fiche est trop ancienne : refaites votre demande."));
    private static readonly Error Outdated = new(ErrorKind.Conflict, T("Cette règle a été modifiée ou supprimée depuis : refaites votre demande."));

    public async Task<Result<ProposalView>> HandleAsync(AcceptProposal command, CancellationToken stop)
    {
        if (await db.AiProposals.AsNoTracking().SingleOrDefaultAsync(p => p.Id == command.Id, stop) is not { Message: null } proposal) return Error.NotFound;   // un message s'envoie autrement : SendProposedMessage
        // L'historique des réglages dira « via Kiwa ».
        current.ViaAssistant = true;
        try { return await AcceptAsync(command, proposal, stop); }
        finally { current.ViaAssistant = false; }
    }

    private async Task<Result<ProposalView>> AcceptAsync(AcceptProposal command, AiProposal proposal, CancellationToken stop)
    {
        SceneRunView? run = null;
        // Le chemin habituel dans tous les cas : les droits, l'appareil et les valeurs y sont vérifiés de nouveau.
        var refusal = proposal.Command is { } order
            ? await cards.IsExpiredAsync(proposal, stop) ? Expired
                : order.When is { } when ? await OnceAsync(proposal.Id, () => plan.HandleAsync(
                    new SaveSchedule(null, order.DeviceId, order.Type, order.Data, when.Date, when.Days, when.Time, when.TimeZone, when.Sun, when.SunOffset, order.Room, order.Scene), stop), stop)
                : order.Scene is { } scene ? await LaunchAsync(scene)
                : await SendAsync(proposal.Id, order, command.Automatic, stop)
            : proposal.Change is { } change ? await ChangeAsync(proposal.Id, change, stop)
            : proposal.Scenario is { } scenario ? await OnceAsync(proposal.Id, () => automate.HandleAsync(scenario, stop), stop)
            : await CreateAsync(proposal.Id, command.Rule ?? proposal.Rule!, stop);
        if (refusal is { } error) return error;
        var card = (await cards.FindAsync(proposal.Id, stop))!;
        return run is null ? card : card with { Command = card.Command! with { Run = run } };

        // Sans transaction, comme une commande : les cartes peuvent répondre avant qu'elle ne se termine.
        async Task<Error?> LaunchAsync(Guid scene)
        {
            if (await Mine(proposal.Id, ProposalState.Pending).ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Accepted), stop) == 0) return Decided;
            var launched = await launch.HandleAsync(new RunScene(scene), stop);
            run = launched.Value;
            if (launched.Error is not null)
                await Mine(proposal.Id, ProposalState.Accepted).ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Pending), stop);
            return launched.Error;
        }
    }

    private async Task<Error?> CreateAsync(Guid id, ProposedRule rule, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // L'état d'abord : un double appui attend ici le premier, puis ne trouve plus de fiche en attente.
        if (await Mine(id, ProposalState.Pending).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.State, ProposalState.Accepted).SetProperty(p => p.Rule, rule), stop) == 0) return Decided;
        var saved = await save.HandleAsync(rule.ToCommand(), stop);
        if (saved.Error is null) await transaction.CommitAsync(stop);
        return saved.Error;
    }

    /// <summary>Accepte la fiche et fait ce qu'elle propose, ou ni l'un ni l'autre.</summary>
    private async Task<Error?> OnceAsync(Guid id, Func<Task<Result<Done>>> make, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await Mine(id, ProposalState.Pending).ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Accepted), stop) == 0) return Decided;
        var made = await make();
        if (made.Error is null) await transaction.CommitAsync(stop);
        return made.Error;
    }

    private async Task<Error?> ChangeAsync(Guid id, ProposedRuleChange change, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await Mine(id, ProposalState.Pending).ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Accepted), stop) == 0) return Decided;
        // La personne a lu « 15 °C, puis 12 °C » : si ce n'est plus 15, elle a donné son accord à autre chose.
        if (!await cards.IsCurrentAsync(change, stop)) return Outdated;
        var made = change.Gesture == RuleGesture.Delete
            ? await delete.HandleAsync(new DeleteAlertRule(change.RuleId), stop)
            : await save.HandleAsync(change.After.ToCommand(change.RuleId, change.Gesture switch
            {
                RuleGesture.Suspend => false, RuleGesture.Resume => true, _ => change.Enabled,
            }), stop);
        if (made.Error is null) await transaction.CommitAsync(stop);
        return made.Error;
    }

    /// <summary>
    /// Sans transaction : la carte peut répondre avant qu'elle ne se termine. Si l'envoi s'interrompt, la fiche reste
    /// acceptée : mieux vaut une commande perdue qu'une commande envoyée deux fois.
    /// </summary>
    private async Task<Error?> SendAsync(Guid id, ProposedCommand order, bool automatic, CancellationToken stop)
    {
        if (await Mine(id, ProposalState.Pending).ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Accepted), stop) == 0) return Decided;
        var sent = await send.HandleAsync(new SendDeviceCommand(order.DeviceId!, order.Type, order.Data, Minutes: order.Minutes, TimeZone: order.TimeZone), stop);
        // Refusée avant tout envoi : la carte était hors ligne, par exemple. La fiche peut encore servir.
        if (sent.Error is not null)
            await Mine(id, ProposalState.Accepted).ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Pending), stop);
        else
            await Mine(id, ProposalState.Accepted).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.CommandId, sent.Value!.Id).SetProperty(p => p.Automatic, automatic), stop);
        return sent.Error;
    }

    private IQueryable<AiProposal> Mine(Guid id, ProposalState state) => db.AiProposals.Where(p => p.Id == id && p.State == state);
}

[AllowedFor(MemberRole.User)]
public sealed record DismissProposal(Guid Id);

public sealed class DismissProposalHandler(KiwibiDbContext db) : ICommandHandler<DismissProposal, Done>
{
    public async Task<Result<Done>> HandleAsync(DismissProposal command, CancellationToken stop)
    {
        if (await db.AiProposals.Where(p => p.Id == command.Id && p.State == ProposalState.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.State, ProposalState.Dismissed), stop) > 0) return new Done();
        return await db.AiProposals.AnyAsync(p => p.Id == command.Id, stop) ? AcceptProposalHandler.Decided : Error.NotFound;
    }
}
