using Kiwibi.Core.Languages;
using System.Linq.Expressions;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Search;

namespace Kiwibi.Application.Devices;

public sealed record LatestView(string Metric, double Value, DateTimeOffset At);

/// <summary>La pièce choisie pour un objet derrière la carte ; sans elle, il n'en a pas, même si la carte en a une.</summary>
public sealed record ElementRoomView(string Element, Guid RoomId);

/// <param name="Replacing">Sa carte vient d'être remplacée, et personne n'a encore refermé le résultat.</param>
/// <param name="Bought">Un capteur du commerce : il ne reçoit rien, et se tait entre deux messages.</param>
/// <param name="Machine">Une machine Modbus, lue par un boîtier : sa clé ne se montre pas.</param>
/// <param name="Linked">Faux si aucune carte ne peut se connecter sous ce nom : il lui faut une nouvelle clé.</param>
public sealed record DeviceView(
    string Id, string Name, string? Category, DeviceKind Kind, Guid PlaceId, Position? Position, bool Online, DateTimeOffset? LastSeenAt, string? Version, string? Sdk,
    string[] Capabilities, Dictionary<string, string> State, IEnumerable<LatestView> Latest, bool Linked, DateTimeOffset? ContractAt,
    bool ForAssistant, string? AboutAccepted, string[] Closed, List<Element> Elements, Dictionary<string, WrittenAbout> Abouts,
    Guid? RoomId, IEnumerable<ElementRoomView> ElementRooms, bool Replacing, bool Bought, bool Machine)
{
    /// <summary>Dans la liste des appareils, l'objet que cette ligne montre à la place de sa carte : il n'est pas dans la même pièce qu'elle.</summary>
    public string? Row { get; init; }

    internal static readonly Expression<Func<Device, DeviceView>> Of = d => new DeviceView(
        d.Id, d.Name, d.Category,
        Categories.Of(d.Contract, d.Category, d.Latest.Select(l => l.Metric), d.Capabilities),
        d.PlaceId,
        d.Latitude != null && d.Longitude != null ? new Position(d.Latitude.Value, d.Longitude.Value) : null,
        d.Online, d.LastSeenAt, d.Version, d.Sdk, d.Capabilities, d.State,
        d.Latest.OrderBy(l => l.Metric).Select(l => new LatestView(l.Metric, l.Value, l.At)),
        d.ProtectedSecret != null || d.Bought, d.ContractAt, d.ForAssistant, d.AboutAccepted, d.Closed, d.Elements, d.Abouts,
        d.RoomId, d.ElementRooms.OrderBy(r => r.Element).Select(r => new ElementRoomView(r.Element, r.RoomId)), d.Swap != null, d.Bought, d.Machine != null);
}

/// <summary>Une personne à montrer : son nom, et sa photo si elle en a une.</summary>
public sealed record PersonView(Guid Id, string DisplayName, DateTimeOffset? AvatarAt);

/// <param name="Author">La personne qui a donné l'ordre ; null si elle a été retirée depuis.</param>
public sealed record DeviceCommandView(
    Guid Id, string Type, Dictionary<string, string> Data, CommandStatus Status, string? Error,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? RepliedAt, PersonView? Author, bool Scheduled,
    int? Minutes = null, bool Ending = false)
{
    internal static Expression<Func<DeviceCommand, DeviceCommandView>> Of(KiwibiDbContext db) => c => new DeviceCommandView(
        c.Id, c.Type, c.Data, c.Status, c.Error, c.CreatedAt, c.ExpiresAt, c.RepliedAt,
        db.Users.Where(u => u.Id == c.CreatedBy)
            .Select(u => new PersonView(u.Id, u.DisplayName,
                db.Avatars.Where(a => a.UserId == u.Id).Select(a => (DateTimeOffset?)a.At).FirstOrDefault()))
            .FirstOrDefault(), c.Scheduled, c.Minutes, c.Ending);
}

/// <summary>Une page d'appareils, et combien sont en ligne ou non parmi ceux du lieu et de la recherche.</summary>
/// <param name="Causes">Pour chaque appareil de la page qui n'est pas en ligne, la cause la plus probable en quelques mots.</param>
public sealed record DeviceListView(Page<DeviceView> Page, int Online, int Offline, Dictionary<string, Text> Causes);

/// <summary>
/// La liste des appareils, rangée par lieu puis par pièce, sans pièce à la fin ; par nom seulement tant qu'il n'y a pas
/// de pièce. La recherche porte sur le nom et l'identifiant, sans tenir compte des majuscules ni des accents.
/// </summary>
/// <param name="RoomId">Une seule pièce ; les objets derrière une carte qui y sont rangés en font partie.</param>
public sealed record ListDevices(Guid? PlaceId, string? Search, bool? Online, int Page, Guid? RoomId = null);

public sealed class ListDevicesHandler(KiwibiDbContext db, OfflineDiagnoser diagnoser) : IQueryHandler<ListDevices, DeviceListView>
{
    /// <summary>Une ligne : un appareil, ou un objet qui n'est pas dans la même pièce que sa carte. Les autres se lisent sous elle.</summary>
    private sealed record Row(string Device, string? Element, string Name, bool Online, Guid? Room, Guid Place);

    public async Task<DeviceListView> HandleAsync(ListDevices query, CancellationToken stop)
    {
        var devices = db.Devices.AsNoTracking();
        if (query.PlaceId is { } place) devices = devices.Where(d => d.PlaceId == place);

        var found = devices;
        if (Paging.Containing(query.Search) is { } text)
            found = found.Where(d => EF.Functions.ILike(d.Id, text, Paging.Escape)
                || EF.Functions.ILike(EF.Functions.Unaccent(d.Name), EF.Functions.Unaccent(text), Paging.Escape));
        // Dans l'ordre des noms de la base ; le tri par pièce, stable, le garde.
        var rows = await found.OrderBy(d => d.Name).ThenBy(d => d.Id)
            .Select(d => new Row(d.Id, null, d.Name, d.Online, d.RoomId, d.PlaceId)).ToListAsync(stop);
        rows.AddRange(await ElementRowsAsync(devices, query.Search, [.. rows.Select(r => r.Device)], stop));

        var rooms = await db.Rooms.OrderBy(r => r.Name).Select(r => r.Id).ToListAsync(stop);
        if (rooms.Count > 0)
        {
            var places = await db.Places.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => p.Id).ToListAsync(stop);
            rows = [.. rows.OrderBy(r => places.IndexOf(r.Place)).ThenBy(r => r.Room is { } room ? rooms.IndexOf(room) : int.MaxValue)];
        }
        if (query.RoomId is { } only) rows.RemoveAll(r => r.Room != only);

        var online = rows.Count(r => r.Online);
        var offline = rows.Count - online;
        if (query.Online is { } state) rows.RemoveAll(r => r.Online != state);
        var page = rows.ToPage(query.Page);
        var ids = page.Items.Select(r => r.Device).Distinct().ToList();
        var views = await db.Devices.Where(d => ids.Contains(d.Id)).Select(DeviceView.Of).ToDictionaryAsync(d => d.Id, stop);
        // Supprimé entre les deux lectures : sa ligne n'est plus là.
        List<DeviceView> items = [.. page.Items.Where(r => views.ContainsKey(r.Device)).Select(r => views[r.Device] with { Row = r.Element })];
        var diagnoses = await diagnoser.ForAsync([.. views.Values.Where(d => !d.Online).Select(d => d.Id)], stop);
        return new DeviceListView(new Page<DeviceView>(items, page.Total, page.Number, page.Size), online, offline,
            diagnoses.ToDictionary(d => d.Key, d => d.Value.Name));
    }

    /// <param name="shown">Les cartes que la recherche garde : un objet dans la même pièce que la sienne est déjà sous elle.</param>
    private static async Task<List<Row>> ElementRowsAsync(IQueryable<Device> devices, string? search, HashSet<string> shown, CancellationToken stop)
    {
        // Sans pièce ni pour la carte ni pour ses objets, ils sont ensemble : rien à lire, sauf pour une recherche.
        if (string.IsNullOrWhiteSpace(search)) devices = devices.Where(d => d.RoomId != null || d.ElementRooms.Any());
        var holders = await devices.Select(d => new
        {
            d.Id, d.Online, d.PlaceId, d.RoomId, d.Elements, Chosen = d.ElementRooms.Select(r => new { r.Element, r.RoomId }).ToList(),
        }).ToListAsync(stop);
        return [.. holders.SelectMany(d => d.Elements
                .Select(e => (Element: e, Room: d.Chosen.FirstOrDefault(c => c.Element == e.Id)?.RoomId))
                .Where(e => (e.Room != d.RoomId || !shown.Contains(d.Id))
                    && (string.IsNullOrWhiteSpace(search) || SearchText.Matches(search, e.Element.Name, e.Element.Id)))
                .Select(e => new Row(d.Id, e.Element.Id, e.Element.Name, d.Online && e.Element.Reachable != false, e.Room, d.PlaceId)))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}

public sealed record GetDevice(string Id);

/// <summary>Pourquoi cet appareil n'est pas en ligne ; null s'il l'est, ou s'il n'existe pas.</summary>
public sealed record DiagnoseDevice(string Id);

public sealed class DiagnoseDeviceHandler(OfflineDiagnoser diagnoser) : IQueryHandler<DiagnoseDevice, OfflineView?>
{
    public async Task<OfflineView?> HandleAsync(DiagnoseDevice query, CancellationToken stop) =>
        (await diagnoser.ForAsync([query.Id], stop)).GetValueOrDefault(query.Id);
}

public sealed class GetDeviceHandler(KiwibiDbContext db) : IQueryHandler<GetDevice, DeviceView?>
{
    public Task<DeviceView?> HandleAsync(GetDevice query, CancellationToken stop) =>
        db.Devices.Where(d => d.Id == query.Id).Select(DeviceView.Of).SingleOrDefaultAsync(stop);
}

/// <summary>Les ordres donnés à un appareil, du plus récent au plus ancien.</summary>
public sealed record ListDeviceCommands(string DeviceId, int Page, string? Type = null, Period Period = default);

public sealed class ListDeviceCommandsHandler(KiwibiDbContext db)
    : IQueryHandler<ListDeviceCommands, Page<DeviceCommandView>>
{
    public async Task<Page<DeviceCommandView>> HandleAsync(ListDeviceCommands query, CancellationToken stop)
    {
        var commands = db.Commands.Where(c => c.DeviceId == query.DeviceId);
        if (query.Type is { Length: > 0 } type) commands = commands.Where(c => c.Type == type);
        if (query.Period.From is { } from) commands = commands.Where(c => c.CreatedAt >= from);
        if (query.Period.To is { } to) commands = commands.Where(c => c.CreatedAt < to);
        return await commands.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Select(DeviceCommandView.Of(db))
            .ToPageAsync(await commands.CountAsync(stop), query.Page, stop);
    }
}

public sealed record EventView(
    Guid Id, string DeviceId, string DeviceName, Guid PlaceId, EventType Type, string? Signal,
    Dictionary<string, string> Data, DateTimeOffset At);

/// <summary>Ce qui est arrivé, du plus récent au plus ancien, sur tous les appareils visibles ou sur un seul.</summary>
/// <param name="Kind">« connection », « online », « offline », « commands », ou le code d'un événement du catalogue.</param>
/// <param name="ForAssistant">Sans les appareils ni les événements fermés à l'assistant.</param>
public sealed record ListEvents(
    string? DeviceId, bool OnlyProblems, int Page, int Size, string? Kind = null, Period Period = default, bool ForAssistant = false)
{
    public const string Connection = "connection", Online = "online", Offline = "offline", Commands = "commands";
}

public sealed class ListEventsHandler(KiwibiDbContext db, Problems problems) : IQueryHandler<ListEvents, Page<EventView>>
{
    private const int MaxSize = 50;

    public async Task<Page<EventView>> HandleAsync(ListEvents query, CancellationToken stop)
    {
        var events = Filtered(db, query);
        if (query.OnlyProblems) events = await problems.AmongAsync(events, stop);
        return await events.OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new EventView(e.Id, e.DeviceId, e.Device!.Name, e.Device.PlaceId, e.Type, e.Signal, e.Data, e.At))
            .ToPageAsync(await events.CountAsync(stop), query.Page, stop, Math.Clamp(query.Size, 1, query.ForAssistant ? Kiwibi.Core.Ai.ExportTables.MaxRows : MaxSize));
    }

    /// <summary>Les événements que la demande désigne, hors « problèmes » : la même règle pour les lister et les compter.</summary>
    public static IQueryable<DeviceEvent> Filtered(KiwibiDbContext db, ListEvents query)
    {
        var events = db.Events.AsQueryable();
        if (query.DeviceId is { } device) events = events.Where(e => e.DeviceId == device);
        // Qui a regardé une caméra ne va à aucun service d'IA.
        if (query.ForAssistant) events = events.Where(e => e.Device!.ForAssistant && e.Type != EventType.LiveWatched
            && (e.Signal == null || !e.Device.Closed.Any(c => e.Signal == c || e.Signal.StartsWith(c + "."))));
        events = query.Kind switch
        {
            null or "" => events,
            ListEvents.Connection => events.Where(e => e.Type == EventType.Online || e.Type == EventType.Offline),
            ListEvents.Online => events.Where(e => e.Type == EventType.Online),
            ListEvents.Offline => events.Where(e => e.Type == EventType.Offline),
            ListEvents.Commands => events.Where(e =>
                e.Type == EventType.CommandDone || e.Type == EventType.CommandFailed || e.Type == EventType.CommandExpired),
            // « motion.garden » est un « motion ».
            var signal => events.Where(e =>
                e.Type == EventType.Reported && (e.Signal == signal || e.Signal!.StartsWith(signal + "."))),
        };
        if (query.Period.From is { } from) events = events.Where(e => e.At >= from);
        if (query.Period.To is { } to) events = events.Where(e => e.At < to);
        return events;
    }
}

/// <summary>
/// Les événements que cet appareil a déjà annoncés, par leur code au catalogue : de quoi ne proposer, pour filtrer son
/// historique, que ce qui peut s'y trouver.
/// </summary>
public sealed record ListEventSignals(string DeviceId);

public sealed class ListEventSignalsHandler(KiwibiDbContext db) : IQueryHandler<ListEventSignals, List<string>>
{
    public async Task<List<string>> HandleAsync(ListEventSignals query, CancellationToken stop)
    {
        var signals = await db.Events
            .Where(e => e.DeviceId == query.DeviceId && e.Type == EventType.Reported && e.Signal != null)
            .Select(e => e.Signal!).Distinct().ToListAsync(stop);
        // « motion.garden » est un « motion ».
        return [.. signals.Select(s => s.Split('.', 2)[0]).Distinct().Order(StringComparer.Ordinal)];
    }
}

public sealed record MeasurePoint(DateTimeOffset At, double Average, double Min, double Max);

/// <summary>L'historique d'une grandeur sur les dernières heures : 1, 24, 168 (une semaine) ou 720 (un mois).</summary>
public sealed record GetMeasurements(string DeviceId, string Metric, int Hours)
{
    /// <summary>Largeur d'un point selon la durée : environ 300 points, quelle qu'elle soit.</summary>
    private static readonly Dictionary<int, TimeSpan> Steps = new()
    {
        [1] = TimeSpan.FromSeconds(15),
        [24] = TimeSpan.FromMinutes(5),
        [168] = TimeSpan.FromMinutes(30),
        [720] = TimeSpan.FromHours(2),
    };

    public TimeSpan? Step => Steps.TryGetValue(Hours, out var step) ? step : null;
}

/// <summary>Rend null si la durée n'est pas prévue.</summary>
public sealed class GetMeasurementsHandler(KiwibiDbContext db, CurrentAccount account)
    : IQueryHandler<GetMeasurements, List<MeasurePoint>?>
{
    public async Task<List<MeasurePoint>?> HandleAsync(GetMeasurements query, CancellationToken stop)
    {
        if (query.Step is not { } step) return null;
        // SQL écrit à la main : le filtre automatique ne s'y applique pas. Le compte est donc dans la requête, et
        // cette vérification assure que l'appareil est dans un lieu de ce membre.
        if (!await db.Devices.AnyAsync(d => d.Id == query.DeviceId, stop)) return [];
        var from = DateTimeOffset.UtcNow.AddHours(-query.Hours);
        return await db.Database.SqlQuery<MeasurePoint>($"""
            SELECT date_bin({step}, "At", TIMESTAMPTZ '2025-01-01 00:00:00Z') AS "At",
                   avg("Value") AS "Average", min(coalesce("Low", "Value")) AS "Min", max(coalesce("High", "Value")) AS "Max"
            FROM "Measurements"
            WHERE "AccountId" = {account.Id} AND "DeviceId" = {query.DeviceId}
              AND "Metric" = {query.Metric} AND "At" >= {from}
            GROUP BY 1
            ORDER BY 1
            """).ToListAsync(stop);
    }
}
