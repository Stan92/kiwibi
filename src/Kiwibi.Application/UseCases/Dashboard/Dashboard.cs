using System.Globalization;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Faults;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Home;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Fleet;
using Kiwibi.Core.Home;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Dashboard;

public sealed record SilentDeviceView(string Id, string Name, Guid PlaceId, Guid? RoomId, DateTimeOffset LastSeenAt);

/// <param name="Name">L'appareil, ou l'objet derrière lui.</param>
/// <param name="Hours">Dans combien d'heures elle sera vide, si Kiwibi le sait.</param>
public sealed record LowBatteryView(string DeviceId, string Name, Guid PlaceId, double Percent, double? Hours = null);

/// <param name="Reason">Pourquoi Kiwibi l'a suspendu de lui-même.</param>
public sealed record StoppedScenarioView(Guid Id, string Name, string Reason);

/// <summary>« N choses à regarder ». Rien de tout cela : tout va bien.</summary>
/// <param name="Offline">Depuis plus d'une heure, sans ceux qu'une alerte cite déjà ni ceux éteints exprès.</param>
public sealed record WatchView(
    List<AlertView> Alerts, List<SilentDeviceView> Offline, List<LowBatteryView> Batteries, List<StoppedScenarioView> Scenarios);

/// <summary>Une grandeur d'une pièce : la valeur la plus récente, jamais une moyenne.</summary>
public sealed record ReadingView(string Metric, double Value, DateTimeOffset At);

/// <summary>La dernière chose qu'un détecteur ou une caméra a annoncée.</summary>
public sealed record LastReportView(string Signal, DateTimeOffset At);

/// <summary>Ce qui se commande ou se lit d'un coup d'œil : un appareil qui s'allume, un détecteur, une caméra, ou un objet derrière une carte.</summary>
/// <param name="Switches">L'appareil lui-même s'allume et s'éteint.</param>
/// <param name="On">Pour un appareil : allumé ou non. Null : la carte ne l'a pas dit.</param>
/// <param name="Element">L'objet derrière la carte ; null : l'appareil lui-même.</param>
public sealed record ThingInRoomView(
    string DeviceId, string Name, DeviceKind Kind, bool Online, DateTimeOffset? ContractAt, bool Switches, bool? On, Element? Element,
    LastReportView? Last = null);

/// <summary>Une pièce sur l'accueil.</summary>
/// <param name="RoomId">Null : ce qui n'a pas de pièce dans ce lieu.</param>
/// <param name="Lights">Combien de lumières s'y commandent, et combien pourraient être éteintes maintenant : <paramref name="Lit"/>.</param>
/// <param name="Things">Les premiers à montrer ; les autres sont comptés dans <paramref name="Others"/>.</param>
public sealed record RoomCardView(
    Guid PlaceId, Guid? RoomId, List<ReadingView> Readings, List<ThingInRoomView> Things, int Others, int Offline, int Lights = 0, int Lit = 0);

/// <summary>Un appareil dont un widget montre une mesure ou la dernière photo.</summary>
/// <param name="PhotoId">La dernière photo, si un widget la montre ; null s'il n'y en a pas.</param>
public sealed record HomeDeviceView(
    string Id, string Name, Guid PlaceId, bool Online, DateTimeOffset? ContractAt, List<LatestView> Latest, Guid? PhotoId = null, DateTimeOffset? PhotoAt = null);

/// <param name="Layout">L'accueil que la personne s'est composé ; null : celui d'origine.</param>
/// <param name="Devices">Ceux que ses widgets montrent, parmi ceux qu'elle voit encore.</param>
/// <param name="Expected">Les cartes reliées et déjà vues, sans celles éteintes exprès : celles qui devraient répondre.</param>
/// <param name="Answering">Parmi elles, celles qui répondent.</param>
/// <param name="Rooms">Rien pour une pièce vide.</param>
/// <param name="Problems">Les pannes en cours, et celles finies depuis 24 heures.</param>
/// <param name="Faults">Le matériel en défaut en ce moment.</param>
/// <param name="Unusual">Ce qui sort de l'habitude, trois lignes au plus : ce n'est pas « à regarder ».</param>
/// <param name="FirstSteps">Où en est le premier branchement, tant qu'aucune carte du compte n'a été vue ; sinon rien.</param>
public sealed record DashboardView(
    int Expected, int Answering, WatchView Watch, List<RoomCardView> Rooms, int Problems, List<UnusualView> Unusual,
    FaultSummary Faults, FirstStepsView? FirstSteps = null, HomeLayout? Layout = null, List<HomeDeviceView>? Devices = null);

/// <summary>
/// Les trois étapes du premier branchement : un lieu, un appareil, une carte connectée.
/// Seulement pour ceux qui peuvent les faire : le super administrateur et les administrateurs.
/// </summary>
/// <param name="Place">Un lieu est visible par la personne.</param>
/// <param name="Waiting">L'appareil visible le plus récent, qui attend sa carte ; rien s'il n'y en a pas encore.</param>
public sealed record FirstStepsView(bool Place, WaitingDeviceView? Waiting);

public sealed record WaitingDeviceView(string Id, string Name);

/// <summary>L'accueil : ce qui demande de l'attention, et les pièces en ce moment.</summary>
public sealed record GetDashboard;

public sealed class GetDashboardHandler(
    KiwibiDbContext db, FaultReader faults, CurrentAccount current, FleetCache fleet, CatalogCache catalogs, TimeProvider clock,
    IQueryHandler<ListAlerts, Page<AlertView>> alerts, IQueryHandler<ListUnusual, List<UnusualView>> unusual, BatteryReader batteries) : IQueryHandler<GetDashboard, DashboardView>
{
    /// <summary>L'accueil montre l'essentiel : au-delà, chaque sujet a sa page.</summary>
    public const int MaxWatched = 50;
    public const int ThingsPerRoom = 3;
    public const int MaxUnusual = 3;
    private const string Battery = BatteryReader.Metric;
    /// <summary>Ce qui se comprend par la dernière chose annoncée : « Porte fermée, il y a 3 h ».</summary>
    private static readonly string[] Watchers = ["contact", Categories.Motion, Categories.Camera];
    /// <summary>Plus vieux, un événement ne dit plus rien du présent, et le journal n'a pas à être relu en entier.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromDays(30);
    /// <summary>Une coupure plus courte ne mérite pas qu'on s'inquiète : la carte redémarre, ou la box.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromHours(1);
    private static readonly string[] Climate = ["temperature", "humidity"];

    /// <summary>Un appareil visible, réduit à ce que l'accueil en dit.</summary>
    private sealed record Seen(
        string Id, string Name, Guid PlaceId, Guid? RoomId, bool Online, bool Linked, bool OffExpected, DateTimeOffset? LastSeenAt,
        DateTimeOffset? ContractAt, DeviceContract? Contract, bool Switches, Dictionary<string, string> State, List<Element> Elements,
        DeviceKind Kind, List<LatestView> Latest, List<ElementRoomView> Chosen);

    public async Task<DashboardView> HandleAsync(GetDashboard query, CancellationToken stop)
    {
        var devices = await db.Devices.AsNoTracking().OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new Seen(
            d.Id, d.Name, d.PlaceId, d.RoomId, d.Online, d.ProtectedSecret != null || d.Bought, d.OffExpected, d.LastSeenAt, d.ContractAt, d.Contract,
            d.Capabilities.Contains("switch"), d.State, d.Elements,
            Categories.Of(d.Contract, d.Category, d.Latest.Select(l => l.Metric), d.Capabilities),
            d.Latest.Select(l => new LatestView(l.Metric, l.Value, l.At)).ToList(),
            d.ElementRooms.Select(r => new ElementRoomView(r.Element, r.RoomId)).ToList())).ToListAsync(stop);
        // Une carte déliée, ou jamais branchée, n'a pas à répondre.
        var expected = devices.Where(d => d.Linked && d.LastSeenAt is not null && (d.Online || !d.OffExpected)).ToList();
        var language = (await catalogs.GetAsync(Language.Current, stop)).Language;
        var layout = await db.HomeAsync(current, stop);
        var defects = await faults.SummaryAsync(null, stop);
        return new DashboardView(
            expected.Count, expected.Count(d => d.Online),
            await WatchAsync(devices, expected, language, stop),
            Rooms(devices, await ReportsAsync(devices, stop), language),
            await faults.RecentAsync(defects.Count, stop),
            [.. (await unusual.HandleAsync(new ListUnusual(), stop)).Take(MaxUnusual)],
            defects, await FirstStepsAsync(stop), layout, await ShownAsync(devices, layout, stop));
    }

    private async Task<List<HomeDeviceView>> ShownAsync(List<Seen> devices, HomeLayout? layout, CancellationToken stop)
    {
        var shown = new List<HomeDeviceView>();
        foreach (var asked in (layout?.Widgets ?? []).Where(w => w.DeviceId is not null).GroupBy(w => w.DeviceId))
        {
            if (devices.Find(d => d.Id == asked.Key) is not { } device) continue;
            var photo = asked.Any(w => w.Kind == HomeKind.Photo)
                ? await db.Photos.Where(p => p.DeviceId == device.Id).OrderByDescending(p => p.At).ThenByDescending(p => p.EventId)
                    .Select(p => new { p.EventId, p.At }).FirstOrDefaultAsync(stop)
                : null;
            shown.Add(new HomeDeviceView(device.Id, device.Name, device.PlaceId, device.Online, device.ContractAt, device.Latest, photo?.EventId, photo?.At));
        }
        return shown;
    }

    private async Task<WatchView> WatchAsync(List<Seen> devices, List<Seen> expected, string language, CancellationToken stop)
    {
        var open = (await alerts.HandleAsync(new ListAlerts(OnlyOpen: true, 1, Size: MaxWatched, Grouped: true), stop)).Items;
        var since = clock.GetUtcNow() - Silence;
        var limit = (await fleet.GetAsync(stop)).BatteryPercent;
        string[] powered = [.. devices.Where(d => d.Online && d.Latest.Any(l => l.Metric == Battery)).Select(d => d.Id)];
        var ends = powered.Length == 0 ? [] : await batteries.ReadAsync(powered, clock.GetUtcNow(), stop);
        bool Cited(string device, string signal) => open.Any(a => a.DeviceId == device && a.Signal?.Split('.')[^1] == signal);

        return new WatchView(
            [.. open],
            [.. expected.Where(d => !d.Online && d.LastSeenAt < since && open.All(a => a.DeviceId != d.Id && a.Outage?.Devices.Any(o => o.Id == d.Id) != true))
                .OrderByDescending(d => d.LastSeenAt).Take(MaxWatched)
                .Select(d => new SilentDeviceView(d.Id, d.Name, d.PlaceId, d.RoomId, d.LastSeenAt!.Value))],
            [.. devices.Where(d => !Cited(d.Id, Battery)).SelectMany(d => Batteries(d, ends.GetValueOrDefault(d.Id), language)).Where(b => b.Percent < limit || b.Hours is not null)
                .OrderBy(b => b.Percent).Take(MaxWatched)],
            // Seuls ceux qui peuvent le reprendre en sont prévenus.
            current.Role == MemberRole.User ? [] : await db.Scenarios.Where(s => !s.Enabled && s.Suspended != null)
                .OrderBy(s => s.Name).ThenBy(s => s.Id).Take(MaxWatched)
                .Select(s => new StoppedScenarioView(s.Id, s.Name, s.Suspended!)).ToListAsync(stop));
    }

    private async Task<Dictionary<string, LastReportView>> ReportsAsync(List<Seen> devices, CancellationToken stop)
    {
        string[] watchers = [.. devices.Where(d => Watchers.Contains(d.Kind.Category)).Select(d => d.Id)];
        if (watchers.Length == 0) return [];
        var since = clock.GetUtcNow() - Recent;
        var reports = await db.Devices.Where(d => watchers.Contains(d.Id)).Select(d => new
        {
            d.Id,
            Last = db.Events.Where(e => e.DeviceId == d.Id && e.At > since && e.Signal != null && e.Signal != Restarts.Event)
                .OrderByDescending(e => e.At).Select(e => new LastReportView(e.Signal!, e.At)).FirstOrDefault(),
        }).ToListAsync(stop);
        return reports.Where(r => r.Last is not null).ToDictionary(r => r.Id, r => r.Last!);
    }

    private static IEnumerable<LowBatteryView> Batteries(Seen device, BatteryForecast? end, string language)
    {
        foreach (var latest in device.Latest.Where(l => l.Metric == Battery))
            yield return new LowBatteryView(device.Id, device.Name, device.PlaceId, latest.Value, end is { IsSoon: true } ? end.Left!.Value.TotalHours : null);
        foreach (var element in device.Elements)
            if (Number(element, Battery) is { } percent)
                yield return new LowBatteryView(device.Id, NameOf(device, element, language), device.PlaceId, percent);
    }

    /// <summary>Une carte par pièce qui contient quelque chose, puis ce qui n'est pas rangé, lieu par lieu.</summary>
    private static List<RoomCardView> Rooms(List<Seen> devices, Dictionary<string, LastReportView> reports, string language) =>
        [.. devices.SelectMany(d => d.Elements
                .Select(e => (Device: d, Element: (Element?)e, Room: d.Chosen.FirstOrDefault(c => c.Element == e.Id)?.RoomId))
                .Prepend((Device: d, Element: null, Room: d.RoomId)))
            .GroupBy(x => (x.Device.PlaceId, x.Room))
            .Select(g =>
            {
                var things = g.Where(x => x.Element is not null || x.Device.Switches || Watchers.Contains(x.Device.Kind.Category))
                    .Select(x => (Lamp: x.Element is null ? x.Device.Switches : x.Element.State?.ContainsKey("on") == true,
                        View: ThingOf(x.Device, x.Element, reports, language)))
                    // Ce qui se commande d'abord, puis ce qui se lit.
                    .OrderByDescending(x => x.Lamp).ThenBy(x => x.View.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(ThingsPerRoom).Select(x => x.View).ToList();
                var lights = g.Select(x => RoomLights.Of(x.Device.Contract, x.Device.Kind, x.Device.Switches, x.Device.State, x.Element) is { } light
                    ? light with { Reachable = light.Reachable && x.Device.Online } : null).OfType<RoomLight>().ToList();
                return new RoomCardView(g.Key.PlaceId, g.Key.Room,
                    [.. Climate.Select(metric => Newest(g, metric)).OfType<ReadingView>()], things, g.Count() - things.Count,
                    g.Count(x => x.Element is null && x.Device is { Linked: true, Online: false, OffExpected: false, LastSeenAt: not null }),
                    lights.Count, lights.Count(l => l.CanGoOut));
            })];

    private static ThingInRoomView ThingOf(Seen device, Element? element, Dictionary<string, LastReportView> reports, string language) => new(
        device.Id, element is null ? device.Name : NameOf(device, element, language), device.Kind, device.Online, device.ContractAt,
        element is null && device.Switches,
        element is null && device.State.TryGetValue("switch", out var value) ? value == "on" : null, element,
        element is null ? reports.GetValueOrDefault(device.Id) : null);

    /// <summary>« temperature » compte aussi « temperature.outside ». À la même heure, le nom le plus court l'emporte.</summary>
    private static ReadingView? Newest(IEnumerable<(Seen Device, Element? Element, Guid? Room)> things, string metric) =>
        things.SelectMany(x => x.Element is null
                ? x.Device.Latest.Where(l => l.Metric.Split('.', 2)[0] == metric).Select(l => new ReadingView(l.Metric, l.Value, l.At))
                : Number(x.Element, metric) is { } value && x.Device.LastSeenAt is { } at ? [new ReadingView(metric, value, at)] : [])
            .OrderByDescending(r => r.At).ThenBy(r => r.Metric.Length).FirstOrDefault();

    private static double? Number(Element element, string state) =>
        element.State?.TryGetValue(state, out var text) == true
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string NameOf(Seen device, Element element, string language) =>
        Elements.Label(element, device.Contract?.In(language).Kinds?.FirstOrDefault(k => k.Kind == element.Kind)?.Name ?? "").Trim();

    private async Task<FirstStepsView?> FirstStepsAsync(CancellationToken stop)
    {
        if (current.Role == MemberRole.User) return null;
        // Tout le compte, corbeille comprise : une carte déjà vue ailleurs, ou mise de côté, veut dire que c'est fait.
        if (await db.Devices.IgnoreQueryFilters().AnyAsync(d => d.AccountId == current.Id && d.FirstSeenAt != null, stop)) return null;
        var waiting = await db.Devices.OrderByDescending(d => d.CreatedAt)
            .Select(d => new WaitingDeviceView(d.Id, d.Name)).FirstOrDefaultAsync(stop);
        return new FirstStepsView(await db.Places.AnyAsync(stop), waiting);
    }
}

/// <summary>« C'est voulu » : cet appareil est éteint exprès, l'accueil n'en parle plus jusqu'à son retour. Les alertes continuent.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record ExpectOffline(string DeviceId);

public sealed class ExpectOfflineHandler(KiwibiDbContext db) : ICommandHandler<ExpectOffline, Done>
{
    public async Task<Result<Done>> HandleAsync(ExpectOffline command, CancellationToken stop)
    {
        // En une écriture : s'il revient au même moment, il n'est pas marqué éteint pour autant.
        if (await db.Devices.Where(d => d.Id == command.DeviceId && !d.Online)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.OffExpected, true), stop) > 0) return new Done();
        return await db.Devices.AnyAsync(d => d.Id == command.DeviceId, stop) ? new Done() : Error.NotFound;
    }
}
