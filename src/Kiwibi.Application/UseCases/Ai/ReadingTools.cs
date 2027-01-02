using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Pauses;
using Kiwibi.Application.Photos;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Application.Users;
using Kiwibi.Application.Walls;
using Kiwibi.Application.Weather;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

public enum Side { Above, Below }

/// <summary>
/// Ce qu'une IA peut lire dans Kiwibi, avec les droits de la personne qui l'interroge : elle ne voit que ses lieux.
/// Rien ici ne modifie quoi que ce soit. Les nombres et les dates sont calculés par Kiwibi, le modèle ne fait que les
/// dire. N'en sortent jamais : images des photos, positions, textes envoyés aux cartes, clés.
/// </summary>
public sealed partial class ReadingTools(
    KiwibiDbContext db, CatalogCache catalogs, TimeProvider clock, CurrentAccount current,
    IQueryHandler<SummarizeMeasure, MeasureSummary?> summaries,
    IQueryHandler<ListEvents, Page<EventView>> events,
    IQueryHandler<ListAlerts, Page<AlertView>> alerts,
    IQueryHandler<ListSignIns, Page<SignInView>?> signIns,
    IQueryHandler<GetAutomations, AutomationsView> automations,
    IQueryHandler<ListScenarioRuns, Page<ScenarioRunView>> runs, IQueryHandler<ListPauses, List<PauseView>> pauses,
    IQueryHandler<ListSchedules, List<ScheduleView>> schedules,
    IQueryHandler<ListScenes, List<SceneView>> scenes,
    IQueryHandler<GetScheduleCalendar, Result<ScheduleCalendar>> calendar,
    IQueryHandler<ListPhotos, Page<PhotoView>> photos,
    IQueryHandler<ListSessions, List<SessionView>> sessions,
    IQueryHandler<GetAiUsage, AiUsageView?> usage,
    IQueryHandler<Kiwibi.Application.Notifications.GetNotificationChoices, Kiwibi.Application.Notifications.NotificationChoicesView> notificationChoices,
    IQueryHandler<Kiwibi.Application.Alerts.GetAlertPreference, Kiwibi.Application.Alerts.AlertPreferenceView> quietHours,
    IQueryHandler<Kiwibi.Application.Bulletins.GetBulletin, Kiwibi.Application.Bulletins.BulletinView> bulletin,
    AiCalls aiCalls,
    FleetReader fleet, BatteryReader batteries, Kiwibi.Application.Faults.FaultReader faults,
    IQueryHandler<ListWalls, List<WallScreenView>?> walls,
    IQueryHandler<DataAccess.ListDataKeys, List<DataAccess.DataKeyView>?> dataKeys,
    IQueryHandler<Kiwibi.Application.History.ListSettingChanges, Page<Kiwibi.Application.History.SettingChangeView>?> settingChanges,
    OfflineDiagnoser offlineDiagnoser,
    IQueryHandler<Kiwibi.Application.Places.ListRooms, List<Kiwibi.Application.Places.RoomView>> placeRooms,
    UnusualSettings unusualSettings, IQueryHandler<ListUnusual, List<UnusualView>> unusual,
    IWeather? weather = null) : IExportMode
{
    private const int MaxDevices = 60, MaxEvents = 50, MaxValue = 100;

    private static readonly int[] Ranges = [1, 24, 168, 720];   // les durées de la courbe : voir GetMeasurements

    public static readonly JsonSerializerOptions Json = CreateJson();

    private static JsonSerializerOptions CreateJson()
    {
        var json = new JsonSerializerOptions(AIJsonUtilities.DefaultOptions)
        {
            // Un accent coûte six caractères s'il est échappé ; ce texte ne va dans aucune page.
            WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        // En tête : le premier qui convient l'emporte, et ces réglages en ont déjà un, qui garde les majuscules.
        json.Converters.Insert(0, new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        return json;
    }

    /// <inheritdoc />
    public bool Exporting { get; set; }

    /// <summary>Une limite de lignes faite pour la lecture de l'IA ; un fichier les veut toutes.</summary>
    private int Cap(int shown) => Exporting ? Kiwibi.Core.Ai.ExportTables.MaxRows : shown;

    /// <summary>De même pour les pages de dix lignes lues une à une.</summary>
    private int Pages(int read) => Exporting ? IExportMode.MaxPages : read;

    /// <summary>Le fuseau de la personne : les dates données et rendues sont à son heure.</summary>
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;

    /// <summary>Ce qui a été lu, dans l'ordre : de quoi vérifier la réponse.</summary>
    public List<AiSource> Sources { get; } = [];

    public List<AIFunction> All() =>
    [
        Tool(ListDevicesAsync, "list_devices"), Tool(GetDeviceAsync, "get_device"), Tool(SummarizeAsync, "summarize_measure"),
        Tool(TimeBeyondAsync, "time_beyond"), Tool(ListEventsAsync, "list_events"), Tool(ListProblemsAsync, "list_problems"), Tool(ListFaultsAsync, "list_faults"), Tool(CountFaultsAsync, "count_faults"),
        Tool(ListPlacesAsync, "list_places"), Tool(CountDevicesAsync, "count_devices"), Tool(LatestByPlaceAsync, "latest_by_place"),
        Tool(GetAccountAsync, "get_account"), Tool(ListUsersAsync, "list_users"), Tool(ListSignInsAsync, "list_sign_ins"),
        Tool(GetWeatherAsync, "get_weather"), Tool(ListAlertsAsync, "list_alerts"), Tool(ListScenariosAsync, "list_scenarios"),
        Tool(ListScenarioRunsAsync, "list_scenario_runs"), Tool(ListSchedulesAsync, "list_schedules"), Tool(ListPhotosAsync, "list_photos"),
        Tool(ListSessionsAsync, "list_sessions"), Tool(GetAiUsageAsync, "get_ai_usage"), Tool(GetNotificationChoicesAsync, "get_notification_choices"), Tool(CountEventsAsync, "count_events"),
        Tool(CountAlertsAsync, "count_alerts"), Tool(CountSignInsAsync, "count_sign_ins"), Tool(CountCommandsAsync, "count_commands"),
        Tool(ListFleetHealthAsync, "list_fleet_health"), Tool(ListWallScreensAsync, "list_wall_screens"), Tool(ListDataAccessesAsync, "list_data_accesses"), Tool(ListScenesAsync, "list_scenes"), Tool(ListHouseModesAsync, "list_house_modes"), Tool(ListSettingChangesAsync, "list_setting_changes"), Tool(NoteUnansweredAsync, "note_unanswered"),
        GuideTool(),
        // À blanc, il répondrait « rien » : ce serait faux.
        .. unusualSettings.Shown ? [Tool(ListUnusualAsync, "list_unusual")] : Array.Empty<AIFunction>(),
    ];

    public static AIFunction Tool(Delegate method, string name) =>
        AIFunctionFactory.Create(method, new AIFunctionFactoryOptions { Name = name, SerializerOptions = Json });

    /// <summary>Le résultat d'un outil, ou pourquoi il n'y en a pas : le modèle peut alors corriger sa demande.</summary>
    public static async Task<string> RunAsync(IReadOnlyList<AIFunction> tools, FunctionCallContent call, CancellationToken stop)
    {
        if (tools.FirstOrDefault(t => t.Name == call.Name) is not { } tool) return Failure("Cet outil n'existe pas.");
        try
        {
            return JsonSerializer.Serialize(await tool.InvokeAsync(new AIFunctionArguments(call.Arguments), stop), Json);
        }
        catch (Exception e) when (e is ArgumentException or JsonException)
        {
            return Failure("Paramètres incorrects.");
        }
    }

    private static string Failure(string reason) => JsonSerializer.Serialize(new { error = reason }, Json);

    [Description("Liste les appareils que la personne peut voir, avec leur lieu, leur pièce s'ils en ont une, leur état et leurs dernières valeurs. « elementRooms » : la pièce de chaque objet qui en a une ; un objet absent de cette liste n'a pas de pièce, même si sa carte en a une. À appeler d'abord pour connaître l'identifiant d'un appareil ou le code d'une mesure. « about » est une explication écrite par l'auteur de la carte. « confidential » nomme ce qui existe mais n'est pas donné aux IA : un administrateur peut l'ouvrir dans l'onglet « Description » de l'appareil.")]
    private async Task<object> ListDevicesAsync(
        [Description("Ne garder que ceux dont le nom, le lieu ou la pièce contient ce texte.")] string? search = null,
        [Description("Vrai : seulement ceux en ligne ; faux : seulement ceux hors ligne. Absent : tous.")] bool? online = null,
        CancellationToken stop = default)
    {
        var devices = Devices;
        if (online is { } state) devices = devices.Where(d => d.Online == state);
        if (Paging.Containing(search) is { } text)
            devices = devices.Where(d => EF.Functions.ILike(EF.Functions.Unaccent(d.Name), EF.Functions.Unaccent(text), Paging.Escape)
                || db.Places.Any(p => p.Id == d.PlaceId && EF.Functions.ILike(EF.Functions.Unaccent(p.Name), EF.Functions.Unaccent(text), Paging.Escape))
                || db.Rooms.Any(r => (r.Id == d.RoomId || d.ElementRooms.Any(e => e.RoomId == r.Id))
                    && EF.Functions.ILike(EF.Functions.Unaccent(r.Name), EF.Functions.Unaccent(text), Paging.Escape)));
        var total = await devices.CountAsync(stop);
        var rows = await devices.OrderBy(d => d.Name).ThenBy(d => d.Id).Take(Cap(MaxDevices)).Select(d => new
        {
            d.Id, d.Name, Place = db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).First(),
            d.Online, d.LastSeenAt, d.Contract, d.AboutAccepted, d.Closed, d.Abouts, Latest = d.Latest.OrderBy(l => l.Metric).ToList(), d.Elements,
            d.Category, d.Capabilities, d.RoomId, d.ElementRooms,
        }).ToListAsync(stop);
        var rooms = await RoomsAsync(stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        return new
        {
            total, shown = rows.Count,
            devices = rows.Select(d =>
            {
                var (words, ai) = (catalog.For(d.Contract), new AiView(d.Contract, d.AboutAccepted, d.Closed, d.Abouts));
                var elements = ElementsOf(d.Elements, d.Contract, ai);
                return new
                {
                    d.Id, d.Name, d.Place, room = RoomOf(d.RoomId, rooms), category = CategoryOf(d.Contract, d.Category, d.Latest, d.Capabilities), d.Online, lastSeen = Local(d.LastSeenAt),
                    measures = Values(d.Latest, words, ai), confidential = Hidden(words, ai),
                    elements = elements?.Select(e => e.Name), elementRooms = ElementRoomsOf(elements, d.ElementRooms, rooms),
                };
            }),
        };
    }

    [Description("L'état détaillé d'un appareil : dernières valeurs, réglages en vigueur, version, événements qu'il peut signaler. S'il n'est pas en ligne, « offline » dit la cause la plus probable et les conseils à suivre, dans l'ordre : à donner tels quels, sans en inventer.")]
    private async Task<object> GetDeviceAsync([Description("Identifiant de l'appareil.")] string device, CancellationToken stop = default)
    {
        if (await FindAsync(device, stop) is not { } found) return Missing;
        var catalog = (await catalogs.GetAsync(Language.Current, stop)).For(found.Contract);
        var reported = await db.Events.Where(e => e.DeviceId == device && e.Signal != null).Select(e => e.Signal!).Distinct().ToListAsync(stop);
        // Pas en ligne : pourquoi, d'après ce que Kiwibi sait, et quoi faire (les conseils suivent le rôle de la personne).
        var offline = found.Online ? null : (await offlineDiagnoser.ForAsync([found.Id], stop)).GetValueOrDefault(found.Id);
        var (elements, rooms) = (ElementsOf(found.Elements, found.Contract, found.Ai), await RoomsAsync(stop));
        Sources.Add(new AiSource(AiSourceKind.Device, found.Name, found.Id));
        return new
        {
            found.Id, found.Name, room = RoomOf(found.RoomId, rooms), found.Online, lastSeen = Local(found.LastSeenAt), found.Version, found.Sdk,
            model = found.Contract?.Name,
            category = CategoryOf(found.Contract, found.Category, found.Latest, found.Capabilities),
            measures = Values(found.Latest, catalog, found.Ai),
            settings = Settings(found, catalog),
            elements, elementRooms = ElementRoomsOf(elements, found.ElementRooms, rooms),
            events = reported.Where(code => !found.Ai.Hides(code))
                .Select(code => new { code, name = catalog.Find(code, SignalKind.Event)?.Name ?? code, about = found.Ai.About(code) }),
            confidential = Hidden(catalog, found.Ai),
            offline = offline is null ? null : new
            {
                cause = offline.Name.ToString(), explanation = offline.Explanation.ToString(),
                alsoSeen = offline.Others.Length > 0 ? offline.Others.Select(o => o.ToString()) : null,
                steps = offline.Steps.Select(s => s.ToString()),
                refusedConnections = offline.Refused > 0 ? offline.Refused : (int?)null, lastRefused = Local(offline.LastRefusedAt),
            },
        };
    }

    [Description("Résume une mesure d'un appareil sur une période : minimum, maximum, moyenne, et moments où la carte n'a rien envoyé.")]
    private async Task<object> SummarizeAsync(
        [Description("Identifiant de l'appareil.")] string device,
        [Description("Code de la mesure, tel que list_devices le donne.")] string measure,
        NamedPeriod period,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (read, problem) = await MeasureAsync(device, measure, period, from, to, null, Side.Above, stop);
        if (read is not var (span, summary, signal, name)) return problem!;
        return new
        {
            device = name, measure = signal?.Name ?? measure, signal?.Unit, period = Words(span),
            min = Round(summary.Min, signal), minAt = Local(summary.MinAt), max = Round(summary.Max, signal), maxAt = Local(summary.MaxAt),
            average = Round(summary.Average, signal), firstAt = Local(summary.FirstAt), lastAt = Local(summary.LastAt),
            measuredTime = Length(summary.CoveredMinutes), longestSilence = summary.LongestGapMinutes is { } gap ? Length(gap) : null,
        };
    }

    [Description("Combien de temps une mesure est restée au-dessus ou au-dessous d'un seuil, sur une période.")]
    private async Task<object> TimeBeyondAsync(
        [Description("Identifiant de l'appareil.")] string device,
        [Description("Code de la mesure, tel que list_devices le donne.")] string measure,
        Side side, double threshold, NamedPeriod period,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        if (!double.IsFinite(threshold)) return new { error = "Donnez un seuil." };
        var (read, problem) = await MeasureAsync(device, measure, period, from, to, threshold, side, stop);
        if (read is not var (span, summary, signal, name)) return problem!;
        return new
        {
            device = name, measure = signal?.Name ?? measure, signal?.Unit, period = Words(span), side, threshold,
            duration = Length(summary.BeyondMinutes!.Value), measuredTime = Length(summary.CoveredMinutes),
            longestSilence = summary.LongestGapMinutes is { } gap ? Length(gap) : null,
        };
    }

    [Description("Ce qui est arrivé sur une période, du plus récent au plus ancien : passages en ligne et hors ligne, fin des commandes, événements signalés par les cartes (mouvement, personne…). « total » compte tout, même ce qui n'est pas listé.")]
    private async Task<object> ListEventsAsync(
        NamedPeriod period,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("« connection », « commands », ou le code d'un événement (voir get_device). Absent : tous.")] string? kind = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = string.IsNullOrWhiteSpace(device) ? null : device;
        string? name = null;
        if (device is not null)
        {
            if (await FindAsync(device, stop) is not { } found) return Missing;
            if (found.Ai.Hides(kind)) return Confidential;
            name = found.Name;
        }
        var page = await events.HandleAsync(new ListEvents(device, false, 1, Cap(MaxEvents), kind, new Period(dates.From, dates.To), true), stop);
        Sources.Add(new AiSource(AiSourceKind.Events, name ?? "Tous les appareils", device));
        return new { period = Words(dates), page.Total, events = await EventsAsync(page.Items, stop) };
    }

    [Description("Ce qui demande de l'attention maintenant : alertes en cours, appareils hors ligne, et problèmes des dernières 24 heures.")]
    private async Task<object> ListProblemsAsync(CancellationToken stop = default)
    {
        var open = await alerts.HandleAsync(new ListAlerts(true, 1, true), stop);
        var recent = await events.HandleAsync(new ListEvents(null, true, 1, MaxEvents, ForAssistant: true), stop);
        var silent = await Devices.Where(d => !d.Online).OrderBy(d => d.Name).Take(Cap(MaxDevices))
            .Select(d => new { d.Id, d.Name, d.LastSeenAt }).ToListAsync(stop);
        Sources.Add(new AiSource(AiSourceKind.Alerts, "Alertes"));
        return new
        {
            openAlerts = new
            {
                open.Total,
                shown = open.Items.Select(a => new { rule = a.RuleName, device = a.DeviceName, place = a.PlaceName, since = Local(a.Since), a.Value, a.Threshold }),
            },
            offline = silent.Select(d => new { d.Id, d.Name, lastSeen = Local(d.LastSeenAt) }),
            last24Hours = new { recent.Total, events = await EventsAsync(recent.Items, stop) },
        };
    }

    // --- Ce que ces lectures ont en commun

    /// <summary>Un administrateur peut fermer un appareil à l'assistant : c'est comme s'il n'existait pas.</summary>
    private IQueryable<Device> Devices => db.Devices.AsNoTracking().Where(d => d.ForAssistant);

    internal static readonly object Missing = new { error = "Cet appareil n'existe pas, ou cette personne n'y a pas accès." };

    internal static readonly object Confidential = new
    {
        error = "Cette donnée est confidentielle : elle n'est pas donnée aux IA. La personne la voit dans Kiwibi, et un administrateur peut l'ouvrir à l'assistant dans l'onglet « Description » de l'appareil.",
    };

    /// <summary>Ce qui lui est fermé, par son nom seulement : il peut ainsi dire que cela existe. Null s'il n'y a rien.</summary>
    private static string[]? Hidden(Catalog catalog, AiView ai)
    {
        string[] names = [.. ai.Closed.Select(key => key switch
        {
            AiView.ElementNames => "Noms des éléments",
            AiView.ElementStates => "États des éléments",
            _ when key.Split(':', 2) is [var order, _] => catalog.FindOrder(order)?.Name ?? order,
            _ => (catalog.Find(key, SignalKind.Measure) ?? catalog.Find(key, SignalKind.Event))?.Name ?? key,
        }).Distinct()];
        return names.Length == 0 ? null : names;
    }

    private Task<Device?> FindAsync(string id, CancellationToken stop) =>
        Devices.Include(d => d.Latest).Include(d => d.ElementRooms).SingleOrDefaultAsync(d => d.Id == id, stop);

    private Task<Dictionary<Guid, string>> RoomsAsync(CancellationToken stop) =>
        db.Rooms.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name, stop);

    private static string? RoomOf(Guid? id, Dictionary<Guid, string> rooms) => id is { } room ? rooms.GetValueOrDefault(room) : null;

    /// <summary>La pièce des objets qui en ont une. Rien si leurs noms sont confidentiels.</summary>
    private static object[]? ElementRoomsOf(List<ElementView>? elements, List<ElementRoom> chosen, Dictionary<Guid, string> rooms)
    {
        object[] placed = [.. (elements ?? []).Join(chosen, e => e.Id, c => c.Element, (e, c) => new { e.Name, room = RoomOf(c.RoomId, rooms) })];
        return placed.Length == 0 ? null : placed;
    }

    private async Task<((Span Span, MeasureSummary Summary, Signal? Signal, string Name)? Read, object? Problem)> MeasureAsync(
        string device, string measure, NamedPeriod period, string? from, string? to, double? threshold, Side side, CancellationToken stop)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return (null, new { error });
        if (await FindAsync(device, stop) is not { } found) return (null, Missing);
        if (found.Ai.Hides(measure)) return (null, Confidential);
        var catalog = (await catalogs.GetAsync(Language.Current, stop)).For(found.Contract);
        var signal = catalog.Find(measure, SignalKind.Measure);
        if (await summaries.HandleAsync(new SummarizeMeasure(device, measure, dates.From, dates.To, threshold, side == Side.Above), stop) is not { } summary)
            return (null, new
            {
                error = "Aucune mesure sur cette période.", period = Words(dates), knownMeasures = found.Latest.Select(l => l.Metric).Where(m => !found.Ai.Hides(m)),
            });
        // À six minutes près : les « 24 dernières heures » ont déjà un peu vieilli quand on arrive ici.
        var age = (clock.GetUtcNow() - dates.From).TotalHours - 0.1;
        Sources.Add(new AiSource(AiSourceKind.Measure, $"{signal?.Name ?? measure}, {found.Name}", device, measure,
            Ranges.FirstOrDefault(h => h >= age, Ranges[^1])));
        return ((dates, summary, signal, found.Name), null);
    }

    private IEnumerable<object> Values(List<LatestValue> latest, Catalog catalog, AiView ai) => latest.Where(l => !ai.Hides(l.Metric)).Select(l =>
    {
        var signal = catalog.Find(l.Metric, SignalKind.Measure);
        return new { code = l.Metric, name = signal?.Name ?? l.Metric, value = Round(l.Value, signal), signal?.Unit, at = Local(l.At), about = ai.About(l.Metric) };
    });

    /// <summary>Les réglages courts seulement, comme dans le journal : jamais un texte, un dessin ou une liste.</summary>
    private static Dictionary<string, string> Settings(Device device, Catalog catalog)
    {
        var settings = new Dictionary<string, string>();
        foreach (var order in catalog.Orders.Where(o => !o.Internal))
            foreach (var parameter in order.Parameters.Where(p => IsShort(p) && !device.Ai.Hides(order, p)))
                if (device.State.TryGetValue(order.StateKey(parameter), out var value)
                    && value.Length <= MaxValue)
                    settings[order.Parameters.Length == 1 ? order.Name : $"{order.Name}, {parameter.Name}"] = Word(parameter, value);
        return settings;
    }

    internal static bool IsShort(OrderParameter parameter) =>
        parameter.Kind is ParameterKind.Switch or ParameterKind.Choice or ParameterKind.Number or ParameterKind.Time or ParameterKind.Days
            or ParameterKind.Color;

    /// <param name="Confidential">Vrai si son état est fermé à l'assistant : il le dit, au lieu de le croire inconnu.</param>
    internal sealed record ElementView(string Id, string Name, string Kind, bool? Reachable, Dictionary<string, string>? State, bool? Confidential);

    /// <summary>
    /// Les éléments d'une carte (ses ampoules) : rien si leurs noms sont fermés, leur état seulement s'il a été ouvert.
    /// Null s'il n'y a rien à montrer.
    /// </summary>
    internal static List<ElementView>? ElementsOf(List<Element> elements, DeviceContract? contract, AiView ai)
    {
        if (ai.HidesElementNames) return null;
        var shown = new List<ElementView>();
        foreach (var element in elements)
        {
            if (contract?.Kinds?.FirstOrDefault(k => k.Kind == element.Kind) is not { } kind) continue;
            var state = ai.HidesElementStates || element.State is null ? null : StateOf(kind, element.State);
            shown.Add(new(element.Id, Elements.Label(element, kind.Name), kind.Name, element.Reachable, state, ai.HidesElementStates ? true : null));
        }
        return shown.Count == 0 ? null : shown;
    }

    /// <summary>Ses réglages en vigueur, puis les états que la carte décrit. Deux peuvent porter le même nom : le premier reste.</summary>
    private static Dictionary<string, string> StateOf(ElementKind kind, Dictionary<string, string> values)
    {
        var state = new Dictionary<string, string>();
        foreach (var order in kind.Orders.Where(o => o.Parameters is [var p] && IsShort(p) && values.ContainsKey(o.Code)))
            state.TryAdd(order.Name, Word(order.Parameters[0], values[order.Code]));
        foreach (var known in (kind.States ?? []).Where(s => values.ContainsKey(s.Code)))
            state.TryAdd(known.Name, Word(known.Choices, known.Unit, values[known.Code]));
        return state;
    }

    private static string Word(OrderParameter parameter, string value) => Word(parameter.Choices, parameter.Unit, value);

    private static string Word(ParameterChoice[] choices, string? unit, string value) =>
        choices.FirstOrDefault(c => c.Code == value)?.Name ?? (unit is null ? value : $"{value} {unit}");

    private async Task<List<object>> EventsAsync(List<EventView> rows, CancellationToken stop)
    {
        var ids = rows.Select(e => e.DeviceId).Distinct().ToArray();
        var contracts = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Contract }).ToDictionaryAsync(d => d.Id, d => d.Contract, stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var own = contracts.ToDictionary(c => c.Key, c => catalog.For(c.Value));
        return [.. rows.Select(e => (object)new { at = Local(e.At), device = e.DeviceName, what = What(e, own.GetValueOrDefault(e.DeviceId) ?? catalog) })];
    }

    private static string What(EventView e, Catalog catalog)
    {
        var order = catalog.FindOrder(e.Data.GetValueOrDefault("command"))?.Name ?? e.Data.GetValueOrDefault("command");
        return e.Type switch
        {
            // La carte dit pourquoi elle ne pouvait pas se connecter avant de revenir (SDK 0.10.0).
            EventType.Online when e.Data.GetValueOrDefault("last_error") is { } code
                && Kiwibi.Core.Diagnosis.CardErrors.Causes.TryGetValue(code, out var cause) =>
                $"En ligne ; avant de revenir, la carte n'arrivait pas à se connecter : {Kiwibi.Core.Diagnosis.Offline.Name(cause)}, {e.Data.GetValueOrDefault("count") ?? "1"} fois",
            EventType.Online => "En ligne",
            EventType.Offline => "Hors ligne",
            EventType.CardReplaced => "Carte remplacée par une autre",
            EventType.WatchPaused => "Surveillance de la caméra en pause : ni mouvement ni personne gardés",
            EventType.WatchResumed => "Surveillance de la caméra reprise",
            EventType.CommandDone => $"Commande faite : {order}",
            EventType.CommandFailed => $"Commande échouée : {order}",
            EventType.CommandExpired => $"Commande sans réponse : {order}",
            _ => catalog.Find(e.Signal!, SignalKind.Event)?.Name ?? e.Signal!,
        };
    }

    /// <summary>Son nom dans la langue de la personne, comme sur sa fiche.</summary>
    private static string CategoryOf(DeviceContract? contract, string? chosen, List<LatestValue> latest, string[] capabilities) =>
        Categories.Find(Categories.Of(contract, chosen, latest.Select(l => l.Metric), capabilities).Category)!.Name.ToString();

    private static double Round(double value, Signal? signal) => Math.Round(value, signal?.Decimals ?? 2);

    private string? Local(DateTimeOffset? at) =>
        at is { } date ? TimeZoneInfo.ConvertTime(date, Zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;

    private string Words(Span span) => $"{Local(span.From)} - {Local(span.To)}";

    /// <summary>« 2 h 05 min » : le modèle n'a pas à convertir des minutes.</summary>
    internal static string Length(double minutes)
    {
        var whole = (long)Math.Round(minutes);
        return whole < 1 ? (minutes > 0 ? "moins d'une minute" : "0 min")
            : whole < 60 ? $"{whole} min"
            : whole < 48 * 60 ? $"{whole / 60} h {whole % 60:00} min"
            : $"{whole / 1440} j {whole % 1440 / 60} h";
    }
}
