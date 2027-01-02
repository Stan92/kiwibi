using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Modes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Moments;

/// <summary>
/// Une journée d'un lieu, ou d'une seule de ses pièces, pour la revoir heure par heure. Tout est lu d'un coup : l'heure
/// se choisit ensuite à l'écran, sans rien redemander.
/// </summary>
/// <param name="DeviceId">À défaut du lieu : celui de cet appareil.</param>
/// <param name="From">Le début du jour, à l'heure de la personne.</param>
public sealed record GetMoments(Guid? PlaceId, string? DeviceId, Guid? RoomId, DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>Un jour, dont celui de 25 heures.</summary>
    public bool IsDay => To > From && To - From <= TimeSpan.FromHours(25);
}

/// <param name="Elements">Sans leur état : celui d'aujourd'hui ne dit rien de ce jour-là. Seulement de quoi les nommer.</param>
public sealed record MomentDevice(string Id, string Name, DateTimeOffset? ContractAt, List<Element> Elements);

public sealed record MomentMeasure(string DeviceId, string Metric, List<MeasurePoint> Points);

/// <summary>Une porte, un détecteur : ses changements du jour.</summary>
/// <param name="Before">Sa valeur au début du jour ; null si Kiwibi ne la connaît pas.</param>
public sealed record MomentState(string DeviceId, string Element, string Name, string Signal, string? Before, List<MomentChange> Changes);

public sealed record MomentChange(DateTimeOffset At, string Value);

/// <param name="Before">Le mode au début du jour ; null si Kiwibi ne le connaît pas.</param>
public sealed record MomentMode(HouseMode? Before, List<ModeChangeView> Changes);

/// <param name="Id">Celui de son événement.</param>
public sealed record MomentPhoto(Guid Id, string DeviceId, DateTimeOffset At);

/// <summary>Une commande, au moment où elle a été donnée, avec ce qu'elle est devenue.</summary>
/// <param name="By">Null pour une personne qui n'existe plus.</param>
public sealed record MomentCommand(EventView Event, string? By, bool Scheduled);

public sealed record MomentRun(Guid ScenarioId, string Name, DateTimeOffset At, bool Back, ScenarioResult Result);

/// <param name="Mode">Null : ce lieu ne s'en sert pas, ou il ne regarde pas qui demande.</param>
/// <param name="Partial">Trop de choses ce jour-là : les plus anciennes manquent.</param>
public sealed record MomentsView(
    Guid PlaceId, List<MomentDevice> Devices, List<MomentMeasure> Measures, List<MomentState> States, MomentMode? Mode,
    List<EventView> Events, List<MomentCommand> Commands, List<AlertView> Alerts, List<MomentRun> Runs, List<MomentPhoto> Photos, bool Partial);

/// <summary>Null : ce lieu n'est pas visible.</summary>
public sealed class GetMomentsHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs) : IQueryHandler<GetMoments, MomentsView?>
{
    private const int Most = 1000;
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(10);
    /// <summary>La fin d'une commande a déjà sa ligne : la commande elle-même.</summary>
    private static readonly EventType[] Ends = [EventType.CommandDone, EventType.CommandFailed, EventType.CommandExpired];

    private sealed record Row(string DeviceId, string Metric, DateTimeOffset At, double Average, double Min, double Max);

    public async Task<MomentsView?> HandleAsync(GetMoments query, CancellationToken stop)
    {
        var asked = query.PlaceId ?? await db.Devices.Where(d => d.Id == query.DeviceId).Select(d => (Guid?)d.PlaceId).SingleOrDefaultAsync(stop);
        if (!query.IsDay || asked is not { } place || !await db.Places.AnyAsync(p => p.Id == place, stop)) return null;
        var (from, to) = (query.From.ToUniversalTime(), query.To.ToUniversalTime());

        var devices = await db.Devices.AsNoTracking().Include(d => d.ElementRooms).Where(d => d.PlaceId == place).OrderBy(d => d.Name).ToListAsync(stop);
        // Chaque objet a sa propre pièce, jamais celle de sa carte.
        var own = devices.Where(d => query.RoomId is null || d.RoomId == query.RoomId).Select(d => d.Id).ToArray();
        var elements = devices.SelectMany(d => d.Elements.Select(e => (Device: d, Element: e)))
            .Where(x => query.RoomId is null || x.Device.ElementRooms.Any(r => r.Element == x.Element.Id && r.RoomId == query.RoomId)).ToList();
        var placed = elements.Select(x => (x.Device.Id, x.Element.Id)).ToHashSet();
        var involved = own.Union(elements.Select(x => x.Device.Id)).ToArray();
        // « Toutes les ampoules » concerne chacune.
        bool Here(string device, string? element) => query.RoomId is null || (element is null ? own.Contains(device)
            : element == Elements.All ? placed.Any(p => p.Item1 == device) : placed.Contains((device, element)));

        var events = await db.Events.Where(e => involved.Contains(e.DeviceId) && e.At >= from && e.At < to && !Ends.Contains(e.Type))
            .OrderByDescending(e => e.At).Take(Most)
            .Select(e => new EventView(e.Id, e.DeviceId, e.Device!.Name, place, e.Type, e.Signal, e.Data, e.At)).ToListAsync(stop);
        var commands = await CommandsAsync(place, devices, involved, from, to, stop);
        return new MomentsView(place, [.. devices.Where(d => involved.Contains(d.Id)).Select(d => new MomentDevice(d.Id, d.Name, d.ContractAt,
                [.. d.Elements.Select(e => e with { State = null, Orders = null })]))],
            await MeasuresAsync(own, from, to, stop), await StatesAsync(elements, from, to, stop), await ModeAsync(place, from, to, stop),
            events.FindAll(e => Here(e.DeviceId, e.Data.GetValueOrDefault(Elements.DataKey))),
            commands.FindAll(c => Here(c.Event.DeviceId, c.Event.Data.GetValueOrDefault(Elements.DataKey))),
            await AlertsAsync(involved, Here, from, to, stop), await RunsAsync(place, query.RoomId, Here, from, to, stop),
            await PhotosAsync(own, from, to, stop), events.Count == Most || commands.Count == Most);
    }

    private async Task<List<MomentMeasure>> MeasuresAsync(string[] devices, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        if (devices.Length == 0) return [];
        // Le filtre automatique ne s'applique pas à du SQL écrit à la main : seuls les appareils visibles sont nommés.
        var rows = await db.Database.SqlQuery<Row>($"""
            SELECT "DeviceId", "Metric", date_bin({Step}, "At", {from}) AS "At", avg("Value") AS "Average", min(coalesce("Low", "Value")) AS "Min", max(coalesce("High", "Value")) AS "Max"
            FROM "Measurements"
            WHERE "AccountId" = {current.Id} AND "DeviceId" = ANY({devices}) AND "At" >= {from} AND "At" < {to}
            GROUP BY 1, 2, 3
            ORDER BY 1, 2, 3
            """).ToListAsync(stop);
        return [.. rows.GroupBy(r => (r.DeviceId, r.Metric)).Select(g => new MomentMeasure(g.Key.DeviceId, g.Key.Metric,
            [.. g.Select(r => new MeasurePoint(r.At, r.Average, r.Min, r.Max))]))];
    }

    private async Task<List<MomentState>> StatesAsync(List<(Device Device, Element Element)> elements, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var devices = elements.Select(x => x.Device.Id).Distinct().ToArray();
        if (devices.Length == 0) return [];
        var changes = await db.ElementChanges.AsNoTracking().Where(c => devices.Contains(c.DeviceId) && c.At >= from && c.At < to)
            .OrderByDescending(c => c.At).Take(Most).ToListAsync(stop);
        var earlier = await db.ElementChanges.AsNoTracking().Where(c => devices.Contains(c.DeviceId) && c.At < from)
            .GroupBy(c => new { c.DeviceId, c.Element, c.Signal }).Select(g => g.OrderByDescending(c => c.At).First()).ToListAsync(stop);
        return
        [
            .. from x in elements
               let kind = x.Device.Contract?.Kinds?.FirstOrDefault(k => k.Kind == x.Element.Kind)
               where kind is not null
               let state = Signs.Of(kind)
               where state is not null
               let signal = Elements.OrderCode(kind.Kind, state.Code)
               let view = new MomentState(x.Device.Id, x.Element.Id, x.Element.Name, signal,
                   earlier.Find(c => c.DeviceId == x.Device.Id && c.Element == x.Element.Id && c.Signal == signal)?.Value,
                   [.. changes.Where(c => c.DeviceId == x.Device.Id && c.Element == x.Element.Id && c.Signal == signal)
                       .OrderBy(c => c.At).Select(c => new MomentChange(c.At, c.Value))])
               // Rien de connu ce jour-là : son état d'aujourd'hui ne dit rien d'hier.
               where view.Before is not null || view.Changes.Count > 0
               select view,
        ];
    }

    private async Task<MomentMode?> ModeAsync(Guid place, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        // Où en était la maison ne regarde pas un collaborateur de Kiwibi.
        if (current.Assistance is not null || await db.PlaceModes.AsNoTracking().SingleOrDefaultAsync(m => m.PlaceId == place && m.Enabled, stop) is not { } now) return null;
        var changes = await db.ModeChanges.Where(c => c.PlaceId == place && c.At >= from && c.At < to).OrderBy(c => c.At)
            .Select(c => new ModeChangeView(c.At, c.From, c.To, c.Origin, db.Users.Where(u => u.Id == c.By).Select(u => u.DisplayName).FirstOrDefault())).ToListAsync(stop);
        var last = await db.ModeChanges.Where(c => c.PlaceId == place && c.At < from).OrderByDescending(c => c.At).Select(c => (HouseMode?)c.To).FirstOrDefaultAsync(stop);
        return new MomentMode(last ?? (changes.Count > 0 ? changes[0].From : now.Since < from ? now.Mode : null), changes);
    }

    private async Task<List<MomentCommand>> CommandsAsync(
        Guid place, List<Device> devices, string[] involved, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var rows = await db.Commands.AsNoTracking().Where(c => involved.Contains(c.DeviceId) && c.CreatedAt >= from && c.CreatedAt < to
                && c.Status != CommandStatus.Pending && c.Status != CommandStatus.Sent)
            .OrderByDescending(c => c.CreatedAt).Take(Most)
            .Select(c => new { Command = c, By = db.Users.Where(u => u.Id == c.CreatedBy).Select(u => u.DisplayName).FirstOrDefault() }).ToListAsync(stop);
        if (rows.Count == 0) return [];
        var catalog = await catalogs.GetAsync(stop);
        var known = devices.ToDictionary(d => d.Id, d => (d.Name, Words: catalog.For(d.Contract)));
        return [.. rows.Select(r =>
        {
            var (name, words) = known[r.Command.DeviceId];
            var type = r.Command.Status switch
            {
                CommandStatus.Done => EventType.CommandDone, CommandStatus.Failed => EventType.CommandFailed, _ => EventType.CommandExpired,
            };
            // Comme au journal : ni le texte d'un message, ni un dessin.
            var line = DeviceEvent.Of(r.Command, type, r.Command.CreatedAt, words.FindOrder(r.Command.Type));
            return new MomentCommand(new EventView(r.Command.Id, line.DeviceId, name, place, type, null, line.Data, line.At), r.By, r.Command.Scheduled);
        })];
    }

    private async Task<List<AlertView>> AlertsAsync(string[] involved, Func<string, string?, bool> here, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var found = ListAlertsHandler.Filtered(db, new ListAlerts(false, 1, Period: new Period(from, to), Grouped: true)).Where(a => involved.Contains(a.DeviceId));
        var elements = await found.OrderByDescending(a => a.OpenedAt).Take(Most).Select(a => new { a.Id, a.DeviceId, a.Element }).ToListAsync(stop);
        var kept = elements.Where(a => here(a.DeviceId, a.Element)).Select(a => a.Id).ToArray();
        return await ListAlertsHandler.View(db, db.Alerts.Where(a => kept.Contains(a.Id)).OrderBy(a => a.OpenedAt)).ToListAsync(stop);
    }

    private async Task<List<MomentRun>> RunsAsync(
        Guid place, Guid? room, Func<string, string?, bool> here, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var scenarios = await db.Scenarios.AsNoTracking().Include(s => s.Device).Where(s => (s.PlaceId ?? s.Device!.PlaceId) == place).ToListAsync(stop);
        // Un scénario qui suit le mode dirait où en était la maison.
        var names = scenarios.Where(s => current.Assistance is null || !s.UsesMode).ToDictionary(s => s.Id);
        var ids = names.Keys.ToArray();
        // Retenu, il n'a rien fait.
        var runs = await db.ScenarioRuns.AsNoTracking().Where(r => ids.Contains(r.ScenarioId) && r.At >= from && r.At < to && r.Result != ScenarioResult.Held)
            .OrderByDescending(r => r.At).Take(Most).ToListAsync(stop);
        return [.. runs.Where(r => room is null
                || (names[r.ScenarioId].DeviceId is { } watched && here(watched, names[r.ScenarioId].Element))
                || r.Steps.Any(s => s.Room is { } target ? target.RoomId == room : s.DeviceId is { } device && here(device, s.Element)))
            .Select(r => new MomentRun(r.ScenarioId, names[r.ScenarioId].Name, r.At, r.Back, r.Result))];
    }

    private async Task<List<MomentPhoto>> PhotosAsync(string[] devices, DateTimeOffset from, DateTimeOffset to, CancellationToken stop) =>
        current.Assistance is { Photos: false } ? [] : await db.Photos.Where(p => devices.Contains(p.DeviceId) && p.At >= from && p.At < to)
            .OrderBy(p => p.At).Select(p => new MomentPhoto(p.EventId, p.DeviceId, p.At)).ToListAsync(stop);
}
