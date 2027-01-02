using System.ComponentModel;
using System.Text.Json;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Schedules;
using Kiwibi.Core.Sky;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Les commandes qu'une IA peut préparer, pour un seul appareil à la fois. Rien ne part d'ici : la commande est
/// vérifiée, puis montrée sur une fiche que seule la personne peut envoyer.
/// </summary>
public sealed class CommandTools(
    KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, ReadingTools reading, ProposalCards cards, ProposalDrafts drafts, TimeProvider clock)
{
    private const int MaxChoices = 40, MaxDevices = 50;
    internal const string Target = "Pour une commande d'élément seulement (forElement) : l'identifiant de l'élément visé, une ampoule par exemple, tel que list_commands le donne. Dans une programmation ou un scénario, « * » les vise tous.";
    internal const string Values = "Les valeurs, par code : {\"value\":\"40\"}. switch : on ou off ; choice : le code du choix ; time : 07:30 ; days : 12345 du lundi au vendredi. Ce qui n'est pas donné garde sa valeur actuelle.";

    private const string AtTime = "L'heure d'envoi : 22:00. Vide si l'envoi suit le soleil.";
    private const string OnDate = "Pour une seule fois : le jour, 2026-12-24. Vide si elle se répète.";
    private const string OnDays = "Pour qu'elle se répète : les jours, de 1 (lundi) à 7 (dimanche) ; tous les jours : 1234567. Vide pour une seule fois.";
    private const string WithSun = "À la place de l'heure : rise, au lever du soleil ; set, au coucher (« quand la nuit tombe » : set). Kiwibi suit la saison.";
    private const string SunShift = "Avec sun : minutes après, ou avant si c'est négatif ; de -120 à 120. « Une demi-heure avant le coucher » : -30.";
    internal const string LightsPlace = "Nom exact du lieu, tel que list_devices le donne.";
    internal const string LightsRoom = "Nom exact de la pièce, telle que list_devices la donne. Vide : toutes les lumières du lieu, « toute la maison ».";
    internal const string SceneName = "Nom exact de l'ambiance, tel que list_scenes le donne.";
    internal const string ScenePlace = "Nom exact de son lieu, si plusieurs ambiances portent ce nom. Vide sinon.";
    internal const string LightsOn = "Vrai pour allumer, faux pour éteindre.";

    public AIFunction[] All() =>
    [
        ReadingTools.Tool(ListCommandsAsync, "list_commands"), ReadingTools.Tool(ProposeCommandAsync, "propose_command"),
        ReadingTools.Tool(ProposeScheduleAsync, "propose_schedule"), ReadingTools.Tool(ProposeRoomScheduleAsync, "propose_room_schedule"),
        ReadingTools.Tool(ProposeSceneAsync, "propose_scene"),
    ];

    [Description("Les commandes et les réglages que tu peux proposer. Sans appareil : ce que chaque appareil sait faire, pour trouver lequel convient. Avec un appareil : ses codes, valeurs possibles, valeurs actuelles, et ce qui est déjà programmé pour lui.")]
    private async Task<object> ListCommandsAsync([Description("Identifiant de l'appareil. Vide pour les voir tous.")] string? device = null, CancellationToken stop = default)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        if (string.IsNullOrWhiteSpace(device))
        {
            var all = await db.Devices.AsNoTracking().Where(d => d.ForAssistant).OrderBy(d => d.Name).Take(MaxDevices + 1).ToListAsync(stop);
            return new
            {
                devices = all.Take(MaxDevices).Select(d => new { d.Id, d.Name, d.Online, commands = ProposableOf(d, catalog).Select(o => o.Name) }),
                more = all.Count > MaxDevices ? "D'autres appareils ne sont pas montrés : demande à la personne de nommer le sien." : null,
            };
        }
        if (await FindAsync(device, stop) is not { } found) return ReadingTools.Missing;
        var planned = await db.Schedules.AsNoTracking().Where(s => s.DeviceId == found.Id && (s.NextAt != null || !s.Enabled))
            .OrderBy(s => s.NextAt).Take(MaxDevices).ToListAsync(stop);
        return new
        {
            found.Name, found.Online,
            // Pour une commande d'élément (une ampoule), son identifiant se donne dans « element ».
            elements = ReadingTools.ElementsOf(found.Elements, found.Contract, found.Ai)?.Select(e => new { e.Id, e.Name, e.Kind, e.Reachable }),
            // Ce qui peut déclencher un scénario de la sorte « state » : « door.contact », et ses valeurs. Pas l'état du moment.
            states = found.Ai.HidesElementNames ? null : found.Contract?.In(Language.Current).Kinds?
                .Where(k => found.Elements.Any(e => e.Kind == k.Kind))
                .SelectMany(k => Elements.Lasting(k).Select(s => new
                {
                    code = Elements.OrderCode(k.Kind, s.Code), s.Name, of = k.Name,
                    values = s.Kind == ParameterKind.Switch ? [new ParameterChoice("on", "oui"), new ParameterChoice("off", "non")] : s.Choices,
                })),
            scheduled = planned.Select(s => new
            {
                command = s.Type, values = ShortOf(s, catalog.For(found.Contract), found.Ai), days = s.Days.Length == 0 ? null : s.Days,
                date = ListSchedulesHandler.Write(s.Date), time = s.Sun is null ? ListSchedulesHandler.Write(s.Time) : null,
                sun = s.Sun is { } sun ? new { at = sun, minutesAfter = s.SunOffset } : null, suspended = !s.Enabled,
                // La fin d'une commande donnée pour une durée : la valeur d'avant reviendra à cette heure.
                endOfDuration = s.Undoes is not null ? true : (bool?)null,
            }),
            commands = ProposableOf(found, catalog).Select(o => o.WithChoices(found.State)).Select(o =>
            {
                var current = o.Current(found.State);
                return new
                {
                    o.Code, o.Name, o.Group, o.Warning, about = found.Ai.About(o), forElement = Elements.Split(o.Code) is not null ? true : (bool?)null,
                    forDuration = Timed.Fits(o) ? true : (bool?)null, nowOnly = o.Manual ? true : (bool?)null,
                    values = o.Parameters.Select(p => new
                    {
                        p.Code, p.Name, p.Kind, p.Required, p.Min, p.Max, p.Unit,
                        // Des choix annoncés par la carte sont une de ses données ; ceux du contrat, non.
                        choices = p.Choices.Length == 0 || (p.ChoicesFrom is not null && found.Ai.Hides(o, p)) ? null : p.Choices.Take(MaxChoices),
                        // Jamais un texte affiché par la carte : il a pu être écrit par quelqu'un d'autre.
                        current = ReadingTools.IsShort(p) && !found.Ai.Hides(o, p) ? current.GetValueOrDefault(p.Code) : null,
                        // Fermée exprès : l'assistant le dit, au lieu de croire la valeur inconnue.
                        confidential = found.Ai.Hides(o, p) ? true : (bool?)null,
                    }),
                };
            }),
        };
    }

    [Description("Prépare une commande pour un appareil et la montre à la personne sur une fiche, avec un bouton pour l'envoyer. N'envoie rien.")]
    private async Task<object> ProposeCommandAsync(
        [Description("Identifiant de l'appareil.")] string device,
        [Description("Code de la commande, tel que list_commands le donne.")] string command,
        [Description(Values)] Dictionary<string, JsonElement>? values = null,
        [Description(Target)] string? element = null,
        [Description("Pour une durée seulement (« pendant une heure » : 60), si la commande est forDuration : Kiwibi remettra ensuite la valeur d'avant. Vide sinon.")] int? minutes = null,
        CancellationToken stop = default) => await PrepareAsync(device, command, values, element, null, stop, minutes);

    [Description("Prépare une commande qui partira plus tard, une fois ou chaque semaine, et la montre à la personne sur une fiche. Ne programme rien. Kiwibi l'enverra à l'heure dite si la carte est en ligne.")]
    private async Task<object> ProposeScheduleAsync(
        [Description("Identifiant de l'appareil.")] string device,
        [Description("Code de la commande, tel que list_commands le donne.")] string command,
        [Description(AtTime)] string? time = null,
        [Description(OnDate)] string? date = null,
        [Description(OnDays)] string? days = null,
        [Description(Values)] Dictionary<string, JsonElement>? values = null,
        [Description(Target)] string? element = null,
        [Description(WithSun)] SunEvent? sun = null,
        [Description(SunShift)] int sunOffset = 0,
        CancellationToken stop = default)
    {
        if (await db.Devices.AsNoTracking().Where(d => d.Id == device && d.ForAssistant).Select(d => d.Place).SingleOrDefaultAsync(stop) is not { } place)
            return ReadingTools.Missing;
        var (when, refused) = ReadTime(time, date, days, sun, sunOffset, place);
        return when is null ? refused! : await PrepareAsync(device, command, values, element, when, stop);
    }

    [Description("Prépare une programmation qui allume ou éteint les lumières d'une pièce, ou de tout un lieu, et la montre à la personne sur une fiche. Ne programme rien. Seulement les lampes et ampoules rangées là à l'heure dite, jamais les prises ni le chauffage.")]
    private async Task<object> ProposeRoomScheduleAsync(
        [Description(LightsPlace)] string place,
        [Description(LightsOn)] bool on,
        [Description(LightsRoom)] string? room = null,
        [Description(AtTime)] string? time = null,
        [Description(OnDate)] string? date = null,
        [Description(OnDays)] string? days = null,
        [Description(WithSun)] SunEvent? sun = null,
        [Description(SunShift)] int sunOffset = 0,
        CancellationToken stop = default)
    {
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        var (at, target, name, lights, refused) = await NamedRooms.LightsAsync(db, await catalogs.GetAsync(stop), place, room, stop);
        if (at is null) return refused!;
        (var when, refused) = ReadTime(time, date, days, sun, sunOffset, at);
        if (when is null) return refused!;
        var proposed = new ProposedCommand(
            null, RoomLights.Order, ProposalDrafts.TitleOf((on ? T("Allumer les lumières") : T("Éteindre les lumières")).ToString(), name!), RoomLights.Data(on), when, Room: target);
        if (!drafts.Items.Any(i => i.Command is { } other && other.Room == target && other.When == when && RoomLights.Read(other.Type, other.Data) == on))
            drafts.Items.Add(new(Command: proposed));
        return new { shown = true, scheduled = false, target = name, on, lights, next = await NextAsync(proposed, stop) };
    }

    [Description("Prépare le lancement d'une ambiance qui existe, tout de suite ou à une heure donnée, et le montre à la personne sur une fiche. Ne lance ni ne programme rien. Sans time, date, days ni sun : tout de suite.")]
    private async Task<object> ProposeSceneAsync(
        [Description(SceneName)] string scene,
        [Description(ScenePlace)] string? place = null,
        [Description(AtTime)] string? time = null,
        [Description(OnDate)] string? date = null,
        [Description(OnDays)] string? days = null,
        [Description(WithSun)] SunEvent? sun = null,
        [Description(SunShift)] int sunOffset = 0,
        CancellationToken stop = default)
    {
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        var (found, refused) = await NamedScenes.FindAsync(db, scene, place, stop);
        if (found is null) return refused!;
        ProposedTime? when = null;
        // Un jour sans heure est une demande incomplète, pas un lancement immédiat.
        if (sun is not null || new[] { time, date, days }.Any(t => !string.IsNullOrWhiteSpace(t)))
        {
            (when, refused) = ReadTime(time, date, days, sun, sunOffset, await db.Places.AsNoTracking().SingleAsync(p => p.Id == found.PlaceId, stop));
            if (when is null) return refused!;
        }
        var proposed = new ProposedCommand(null, SceneSteps.Order, ProposalDrafts.TitleOf(T("Ambiance").ToString(), found.Name), [], when, Scene: found.Id);
        if (!drafts.Items.Any(i => i.Command is { } other && other.Scene == found.Id && other.When == when)) drafts.Items.Add(new(Command: proposed));
        return when is null ? new { shown = true, launched = false, scene = found.Name }
            : new { shown = true, scheduled = false, scene = found.Name, next = await NextAsync(proposed, stop) };
    }

    private (ProposedTime? When, object? Refused) ReadTime(string? time, string? date, string? days, SunEvent? sun, int sunOffset, Place place)
    {
        if (string.IsNullOrWhiteSpace(time) == sun is null) return (null, ProposalDrafts.Refused("Donne une heure (time) ou le soleil (sun), pas les deux."));
        SunTime? follows = null;
        if (sun is { } what)
        {
            if (place.Position is not var (latitude, longitude)) return (null, ProposalDrafts.Refused(SunSchedules.NoPosition(place.Name).ToString()));
            follows = new SunTime(what, sunOffset, latitude, longitude);
        }
        var (timetable, wrong) = Timetable.Read(date, days, time, follows);
        if (timetable is null) return (null, ProposalDrafts.Refused(wrong!.ToString()));
        if (SaveScheduleHandler.NextOf(timetable, reading.Zone, clock.GetUtcNow()).Error is { } never) return (null, ProposalDrafts.Refused(never.Message.ToString()));
        return (new ProposedTime(
            ListSchedulesHandler.Write(timetable.Date), timetable.Days, ListSchedulesHandler.Write(timetable.Time), reading.Zone.Id, sun, sun is null ? 0 : sunOffset), null);
    }

    /// <summary>Ses prochaines fois, dites à l'heure de la personne.</summary>
    private async Task<IEnumerable<string>> NextAsync(ProposedCommand command, CancellationToken stop) =>
        (await cards.UpcomingAsync(command, stop)).Select(at => LocalTimes.Say(at, reading.Zone).ToString(null, Language.Culture(Language.French)));

    private async Task<object> PrepareAsync(
        string device, string command, Dictionary<string, JsonElement>? values, string? element, ProposedTime? when, CancellationToken stop,
        int? minutes = null)
    {
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        var (ready, refused) = await ReadAsync(device, command, values, element, stop, later: when is not null);
        if (ready is null) return refused!;
        var (found, known, data) = ready;
        if (when is not null && (known.Manual || !Elements.CanPlan(known.Code))) return ProposalDrafts.Refused("Cette commande ne se programme pas.");
        if (minutes is { } length && TimedRefusal(found, known, data, length) is { } untimed) return ProposalDrafts.Refused(untimed);
        var target = ReadingTools.ElementsOf(found.Elements, found.Contract, found.Ai)?.FirstOrDefault(e => e.Id == data.GetValueOrDefault(Elements.DataKey));
        var all = data.GetValueOrDefault(Elements.DataKey) == Elements.All ? DeviceOrders.ElementName(found, known.Code, Elements.All) : null;
        // Le titre est lu par la personne (fiche, lecteur d'écran, message bref) : dans sa langue, pas dans celle du catalogue de référence.
        var named = (await catalogs.GetAsync(Language.Current, stop)).For(found.Contract).FindOrder(known.Code)?.Name ?? known.Name;
        var proposed = new ProposedCommand(found.Id, known.Code,
            ProposalDrafts.TitleOf(named, all is null && target is null ? found.Name : $"{all ?? target!.Name}, {found.Name}"), data, when,
            minutes, minutes is null ? null : reading.Zone.Id);
        // Sans accord seulement si la personne l'a choisi : tout de suite, carte en ligne, et sans avertissement.
        var automatic = when is null && found.Online && known.Warning is null && await AutoSendAsync(stop);
        if (!drafts.Items.Any(i => i.Command is { } other && other.DeviceId == proposed.DeviceId && other.Type == proposed.Type && other.When == when
                && other.Minutes == minutes
                && other.Data.Count == proposed.Data.Count && !other.Data.Except(proposed.Data).Any()))
            drafts.Items.Add(new(Command: proposed, Automatic: automatic));
        if (when is not null)
            return new
            {
                shown = true, scheduled = false, command = known.Name, device = found.Name, element = all ?? target?.Name, known.Warning,
                next = await NextAsync(proposed, stop),
            };
        return new { shown = true, sent = false, automatic, command = known.Name, device = found.Name, element = target?.Name, minutes, found.Online, known.Warning };
    }

    /// <summary>La raison pour laquelle cette commande ne se donne pas pour une durée, ou null.</summary>
    private static string? TimedRefusal(Device device, Order order, Dictionary<string, string> data, int minutes)
    {
        if (Timed.Check(minutes) is { } wrong) return wrong.ToString();
        if (!Timed.Fits(order)) return SendDeviceCommandHandler.Untimed.Message.ToString();
        var current = DeviceOrders.CurrentOf(device, order, data);
        if (Timed.Before(order, current) is null) return SendDeviceCommandHandler.Unknown.Message.ToString();
        return Timed.Same(order, current, data) ? "Ce réglage a déjà cette valeur : rien ne changerait pendant cette durée." : null;
    }

    /// <summary>La personne laisse partir ses commandes sans accord, et le super administrateur le permet.</summary>
    private async Task<bool> AutoSendAsync(CancellationToken stop) =>
        await db.Users.AnyAsync(u => u.Id == current.UserId && u.AutoSend, stop)
        && await db.Accounts.AnyAsync(a => a.Id == current.Id && a.AutoSendAllowed, stop);

    internal sealed record Ready(Device Device, Order Order, Dictionary<string, string> Data);

    /// <summary>Vérifie une commande et complète ses valeurs, ou rend à l'IA la raison du refus.</summary>
    internal async Task<(Ready? Ready, object? Refused)> ReadAsync(
        string device, string command, Dictionary<string, JsonElement>? values, string? element, CancellationToken stop, bool later = false)
    {
        if (await FindAsync(device, stop) is not { } found) return (null, ReadingTools.Missing);
        var catalog = await catalogs.GetAsync(stop);
        if (catalog.For(found.Contract).FindOrder(command) is not { } known || AvailableOf(found, catalog).All(o => o.Code != known.Code))
            return (null, ProposalDrafts.Refused("Cet appareil n'a pas cette commande : lis-les avec list_commands."));
        if (!DeviceOrders.CanPrepare(known) || known.Unassisted) return (null, ProposalDrafts.Refused("Cette commande ne se propose pas ici : elle se fait sur la page de l'appareil."));

        var order = known.WithChoices(found.State);
        var data = order.Current(found.State);   // « le réveil à 7 h » garde ses jours
        foreach (var (code, value) in values ?? [])
        {
            if (order.Parameters.FirstOrDefault(p => p.Code == code) is not { } parameter)
                return (null, ProposalDrafts.Refused($"Cette commande n'a pas de valeur « {code} »."));
            var text = Text(value);
            // Le nom d'un choix vaut son code.
            data[code] = parameter.Choices.FirstOrDefault(c => c.Code == text)?.Code
                ?? parameter.Choices.FirstOrDefault(c => string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase))?.Code ?? text;
        }
        // Les choix annoncés par la carte d'abord, puis la vérification habituelle.
        if (order.Read(data).Error is { } wrong) return (null, ProposalDrafts.Refused(wrong.ToString()));
        if (!string.IsNullOrWhiteSpace(element)) data[Elements.DataKey] = element.Trim();
        var read = DeviceOrders.Read(found, catalog, known.Code, data, later);
        return read.Error is { } refusal ? (null, ProposalDrafts.Refused(refusal.Message.ToString())) : (new(found, known, read.Value.Data), null);
    }

    private Task<Device?> FindAsync(string id, CancellationToken stop) =>
        db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.ForAssistant, stop);

    /// <summary>
    /// Ce que la carte annonce savoir faire, et les ordres de ses éléments (ses ampoules) si elle en a et que leurs noms
    /// ne sont pas fermés : sans eux, l'IA ne saurait pas lequel viser.
    /// </summary>
    private static IEnumerable<Order> AvailableOf(Device device, Catalog catalog)
    {
        var own = catalog.For(device.Contract);
        var kinds = device.Ai.HidesElementNames ? [] : device.Elements.Select(e => e.Kind).ToHashSet();
        return device.Capabilities.Select(own.FindOrder).OfType<Order>()
            .Concat(own.Orders.Where(o => Elements.Split(o.Code) is var (kind, _) && kinds.Contains(kind)));
    }

    private static IEnumerable<Order> ProposableOf(Device device, Catalog catalog) => AvailableOf(device, catalog).Where(o => DeviceOrders.CanPrepare(o) && !o.Unassisted);

    /// <summary>Ses valeurs, sans les textes : ils ont pu être écrits par quelqu'un d'autre.</summary>
    private static Dictionary<string, string> ShortOf(Schedule schedule, Catalog catalog, AiView ai) =>
        catalog.FindOrder(schedule.Type) is not { } order ? [] : order.Parameters.Where(p => ReadingTools.IsShort(p) && !ai.Hides(order, p) && schedule.Data.ContainsKey(p.Code))
            .ToDictionary(p => p.Code, p => schedule.Data[p.Code]);

    /// <summary>Un modèle écrit volontiers 40 ou true là où la carte attend « 40 » ou « on ».</summary>
    private static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.True => "on",
        JsonValueKind.False => "off",
        JsonValueKind.Null => "",
        _ => value.GetRawText(),
    };
}
