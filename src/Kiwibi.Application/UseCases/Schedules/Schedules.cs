using Kiwibi.Application.Trash;
using System.Globalization;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Schedules;
using Kiwibi.Core.Sky;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Schedules;

/// <param name="Date">« 2026-12-24 », ou null si elle se répète.</param>
/// <param name="Time">Sans effet quand elle suit le soleil (<paramref name="Sun"/>), <paramref name="SunOffset"/> minutes après lui.</param>
/// <param name="NextAt">Null : suspendue, ou terminée.</param>
/// <param name="Waiting">L'heure est passée, et Kiwibi attend encore que la carte revienne.</param>
/// <param name="LastAt">L'heure prévue la dernière fois.</param>
/// <param name="DeviceId">Null : elle vise les lumières de <paramref name="Room"/>, ou lance l'ambiance <paramref name="Scene"/>.</param>
/// <param name="Author">Celle au nom de qui la commande part ; null si elle a été retirée depuis.</param>
public sealed record ScheduleView(
    Guid Id, string? DeviceId, string Type, Dictionary<string, string> Data, string? Date, string Days, string Time, string TimeZone,
    bool Enabled, DateTimeOffset? NextAt, bool Waiting, DateTimeOffset? LastAt, ScheduleResult? LastResult, string? LastError, PersonView? Author,
    Dictionary<string, string>? Undoes, DateTimeOffset? SkipAt = null, SunEvent? Sun = null, int SunOffset = 0,
    RoomTarget? Room = null, Guid? Scene = null);

/// <summary>
/// Ce qui est programmé : la prochaine commande d'abord. Les fins de durée (<see cref="ScheduleView.Undoes"/>) n'y
/// restent que tant qu'elles sont à venir.
/// </summary>
/// <param name="DeviceId">Null : pour tous les appareils.</param>
/// <param name="Endings">Les fins de durée passées comprises (le calendrier les montre sur demande).</param>
public sealed record ListSchedules(string? DeviceId, bool Endings = false);

public sealed class ListSchedulesHandler(KiwibiDbContext db) : IQueryHandler<ListSchedules, List<ScheduleView>>
{
    public async Task<List<ScheduleView>> HandleAsync(ListSchedules query, CancellationToken stop)
    {
        var rows = await db.Schedules.AsNoTracking().Where(s => query.DeviceId == null || s.DeviceId == query.DeviceId)
            .Where(s => query.Endings || s.Undoes == null || s.NextAt != null || s.DueAt != null)
            .OrderBy(s => s.NextAt == null).ThenBy(s => s.NextAt).ThenBy(s => s.Id)
            .Select(s => new
            {
                Schedule = s,
                Author = db.Users.Where(u => u.Id == s.CreatedBy).Select(u => new PersonView(u.Id, u.DisplayName,
                    db.Avatars.Where(a => a.UserId == u.Id).Select(a => (DateTimeOffset?)a.At).FirstOrDefault())).FirstOrDefault(),
            }).ToListAsync(stop);
        return [.. rows.Select(r => new ScheduleView(
            r.Schedule.Id, r.Schedule.DeviceId, r.Schedule.Type, r.Schedule.Data, Write(r.Schedule.Date), r.Schedule.Days, Write(r.Schedule.Time),
            r.Schedule.TimeZone, r.Schedule.Enabled, r.Schedule.NextAt, r.Schedule.DueAt is not null, r.Schedule.LastAt, r.Schedule.LastResult,
            r.Schedule.LastError, r.Author, r.Schedule.Undoes, r.Schedule.SkipAt,
            r.Schedule.Sun, r.Schedule.SunOffset, r.Schedule.Room, r.Schedule.SceneId))];
    }

    internal static string? Write(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    internal static string Write(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>Crée une programmation, ou en modifie une. La commande partira au nom de la personne qui l'enregistre.</summary>
/// <param name="DeviceId">Pour une nouvelle ; une programmation garde son appareil.</param>
/// <param name="Room">Au lieu d'un appareil : les lumières d'une pièce, celles qui y seront à l'heure dite.</param>
/// <param name="Scene">Au lieu d'un appareil : une ambiance à lancer, telle qu'elle sera à l'heure dite.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record SaveSchedule(
    Guid? Id, string? DeviceId, string? Type, Dictionary<string, string>? Data, string? Date, string? Days, string? Time, string? TimeZone,
    SunEvent? Sun = null, int SunOffset = 0, RoomTarget? Room = null, Guid? Scene = null);

public sealed class SaveScheduleHandler(
    KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock, IConfiguration configuration,
    IAccountNotifier notifier)
    : ICommandHandler<SaveSchedule, Done>
{
    private static readonly Error Past = Error.Invalid(T("Cette date est passée."));
    private static readonly Error NoSun = Error.Invalid(T("Cette heure est passée, ou le soleil ne se lève ou ne se couche pas ces jours-là."));

    /// <summary>La prochaine fois, ou pourquoi il n'y en a pas.</summary>
    internal static Result<DateTimeOffset> NextOf(Timetable timetable, TimeZoneInfo zone, DateTimeOffset now) =>
        timetable.Next(now, zone) is { } next ? next.ToUniversalTime() : timetable.Sun is null ? Past : NoSun;

    public async Task<Result<Done>> HandleAsync(SaveSchedule command, CancellationToken stop)
    {
        // Une fin de durée se prolonge ou s'arrête, mais ne se modifie pas.
        var known = command.Id is { } id ? await db.Schedules.SingleOrDefaultAsync(s => s.Id == id && s.Undoes == null, stop) : null;
        if (command.Id is not null && known is null) return Error.NotFound;
        // Une pièce ou une ambiance peut en remplacer une autre, supprimée par exemple ; un appareil garde ses programmations.
        var asked = new ScheduleOrder(known?.DeviceId ?? command.DeviceId, known is null ? command.Room : known.Room is null ? null : command.Room ?? known.Room,
            command.Type, command.Data, known is null ? command.Scene : known.SceneId is null ? null : command.Scene ?? known.SceneId);
        var checkedOrder = await asked.CheckAsync(db, await catalogs.GetAsync(Language.Current, stop), stop);
        if (checkedOrder.Value is not var (place, type, data)) return checkedOrder.Error!;
        SunTime? sun = null;
        if (command.Sun is { } what)
        {
            if (place.Position is not var (latitude, longitude)) return Error.Invalid(SunSchedules.NoPosition(place.Name));
            sun = new SunTime(what, command.SunOffset, latitude, longitude);
        }
        var (timetable, wrong) = Timetable.Read(command.Date, command.Days, command.Time, sun);
        if (timetable is null) return Error.Invalid(wrong!);
        if (command.TimeZone is not { Length: > 0 and <= 64 } name || !TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone))
            return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var now = clock.GetUtcNow();
        var coming = NextOf(timetable, zone, now);
        if (coming.Error is { } never) return never;
        var next = coming.Value;
        if (next > now.AddDays(366)) return Error.Invalid(T("Choisissez une date dans l'année qui vient."));

        if (known is null)
        {
            // Une seule fois et déjà passée : elle ne compte plus, et s'effacera d'elle-même.
            var max = configuration.GetValue("Kiwibi:MaxSchedules", 50);
            if (await db.Schedules.IgnoreQueryFilters().CountAsync(s => s.AccountId == current.Id && s.Undoes == null && (s.NextAt != null || !s.Enabled), stop) >= max)
                return new Error(ErrorKind.Conflict, T($"Un compte a {max} programmations au plus : supprimez-en une."));
            db.Schedules.Add(known = new Schedule
            {
                DeviceId = asked.Room is null && asked.Scene is null ? asked.DeviceId : null, Type = type, CreatedAt = now,
            });
        }
        if (asked.Room is { } site) (known.PlaceId, known.RoomId) = (site.PlaceId, site.RoomId);
        if (asked.Scene is { } scene) (known.PlaceId, known.SceneId) = (place.Id, scene);
        (known.Type, known.Data, known.Date, known.Days, known.Time, known.TimeZone) =
            (type, data, timetable.Date, timetable.Days, timetable.Time, name);
        (known.Sun, known.SunOffset) = (command.Sun, sun?.Offset ?? 0);
        (known.CreatedBy, known.NextAt, known.DueAt) = (current.UserId, known.Enabled ? next : null, null);
        // Les heures ont pu changer : la fois à sauter n'existe peut-être plus.
        if (known.SkipAt is { } skip && !ScheduleCalendarRules.IsOneOf(timetable, zone, skip)) known.SkipAt = null;
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(place.AccountId, place.Id, "schedule", known.DeviceId ?? "");
        return new Done();
    }
}

/// <summary>Ce qu'une programmation doit envoyer : à un appareil, aux lumières d'une pièce, ou à tous ceux d'une ambiance.</summary>
internal sealed record ScheduleOrder(string? DeviceId, RoomTarget? Room, string? Type, Dictionary<string, string>? Data, Guid? Scene)
{
    /// <summary>Le lieu, l'ordre et ses données relues, ou pourquoi c'est impossible.</summary>
    public async Task<Result<PlannedOrder>> CheckAsync(KiwibiDbContext db, Catalog catalog, CancellationToken stop)
    {
        if (Scene is { } scene)
            return await db.Places.AsNoTracking().SingleOrDefaultAsync(p => db.Scenes.Any(s => s.Id == scene && s.PlaceId == p.Id), stop) is { } place
                ? new PlannedOrder(place, SceneSteps.Order, []) : Error.Invalid(T("Choisissez une ambiance."));
        if (Room is { } room)
        {
            if (RoomLights.Read(Type, Data) is not { } on) return Error.Invalid(T("Choisissez d'allumer ou d'éteindre."));
            if (await RoomLights.RefuseAsync(db, catalog, room, stop) is { } reason) return Error.Invalid(reason);
            return new PlannedOrder(await db.Places.AsNoTracking().SingleAsync(p => p.Id == room.PlaceId, stop), RoomLights.Order, RoomLights.Data(on));
        }
        if (await db.Devices.AsNoTracking().Include(d => d.Place).SingleOrDefaultAsync(d => d.Id == DeviceId, stop) is not { } device) return Error.NotFound;
        var read = DeviceOrders.ReadLater(device, catalog, Type, Data);
        return read.Error is { } refusal ? refusal : new PlannedOrder(device.Place!, read.Value.Order.Code, read.Value.Data);
    }
}

internal sealed record PlannedOrder(Place Place, string Type, Dictionary<string, string> Data);

/// <summary>Suspend une programmation, ou la reprend. Reprise, elle part au nom de la personne qui la reprend.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record EnableSchedule(Guid Id, bool Enabled);

public sealed class EnableScheduleHandler(
    KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock, IAccountNotifier notifier)
    : ICommandHandler<EnableSchedule, Done>
{
    public async Task<Result<Done>> HandleAsync(EnableSchedule command, CancellationToken stop)
    {
        if (await db.Schedules.Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place)
                .SingleOrDefaultAsync(s => s.Id == command.Id && s.Undoes == null, stop) is not { } schedule) return Error.NotFound;
        if (schedule.Enabled == command.Enabled) return new Done();
        if (command.Enabled)
        {
            // La carte a pu changer depuis : mieux vaut le dire maintenant qu'à l'heure dite.
            var order = new ScheduleOrder(schedule.DeviceId, schedule.Room, schedule.Type, schedule.Data, schedule.SceneId);
            if ((await order.CheckAsync(db, await catalogs.GetAsync(Language.Current, stop), stop)).Error is { } refusal) return refusal;
            if (schedule.Timetable is not { } timetable) return Error.Invalid(SunSchedules.NoPosition(schedule.Site.Name));
            var next = SaveScheduleHandler.NextOf(timetable, schedule.Zone, clock.GetUtcNow());
            if (next.Error is { } never) return never;
            (schedule.NextAt, schedule.CreatedBy) = (next.Value, current.UserId);
        }
        else (schedule.NextAt, schedule.DueAt, schedule.SkipAt) = (null, null, null);
        schedule.Enabled = command.Enabled;
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(schedule.AccountId, schedule.Site.Id, "schedule", schedule.DeviceId ?? "");
        return new Done();
    }
}

/// <summary>Repousse la fin d'une commande à durée limitée : de tant de minutes après la fin prévue.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record ExtendTimedCommand(Guid Id, int Minutes);

public sealed class ExtendTimedCommandHandler(KiwibiDbContext db, TimeProvider clock, IAccountNotifier notifier)
    : ICommandHandler<ExtendTimedCommand, Done>
{
    public async Task<Result<Done>> HandleAsync(ExtendTimedCommand command, CancellationToken stop)
    {
        if (await db.Schedules.Include(s => s.Device).SingleOrDefaultAsync(s => s.Id == command.Id && s.Undoes != null && s.NextAt != null, stop)
            is not { } end) return Error.NotFound;
        if (Timed.Check(command.Minutes) is { } wrong) return Error.Invalid(wrong);
        var now = clock.GetUtcNow();
        var at = (end.NextAt > now ? end.NextAt.Value : now).AddMinutes(command.Minutes);
        if (at > now.AddMinutes(Timed.MaxMinutes)) return Error.Invalid(T("La fin ne peut pas être à plus de 24 heures d'ici."));
        var local = TimeZoneInfo.ConvertTime(at, end.Zone);
        (end.NextAt, end.Date, end.Time) = (at, DateOnly.FromDateTime(local.DateTime), TimeOnly.FromDateTime(local.DateTime));
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(end.Device!.AccountId, end.Device.PlaceId, "schedule", end.Device.Id);
        return new Done();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteSchedule(Guid Id);

public sealed class DeleteScheduleHandler(KiwibiDbContext db, TrashBin bin) : ICommandHandler<DeleteSchedule, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteSchedule command, CancellationToken stop) =>
        await bin.PutAsync(db.Schedules.Where(s => s.Id == command.Id), stop) ? new Done() : Error.NotFound;
}

/// <summary>Une fois dans le calendrier.</summary>
/// <param name="State">À venir, à sauter, en attente de la carte, ou ce qu'il en a été.</param>
/// <param name="ConflictWith">Une autre programmation du même réglage, à la même minute, avec d'autres valeurs.</param>
public sealed record CalendarTime(Guid ScheduleId, DateTimeOffset At, CalendarState State, string? Error, Guid? ConflictWith);

/// <summary><see cref="Paused"/> : les fois qu'aurait une programmation suspendue ; <see cref="Held"/> : celles d'un lieu en pause.</summary>
public enum CalendarState { Coming, Skip, Waiting, Sent, Done, Failed, Offline, Missed, Refused, Skipped, Paused, Held, Nothing }

/// <summary>Les programmations vues (pour leurs détails) et leurs fois dans la période.</summary>
public sealed record ScheduleCalendar(List<ScheduleView> Schedules, List<CalendarTime> Times);

/// <summary>
/// Le calendrier d'une période : les fois passées telles qu'elles se sont passées, les fois à venir calculées par
/// <see cref="Timetable"/> (rien de plus n'est écrit en base). Mêmes droits que la liste.
/// </summary>
public sealed record GetScheduleCalendar(DateTimeOffset From, DateTimeOffset To, string? DeviceId = null);

public sealed class GetScheduleCalendarHandler(
    KiwibiDbContext db, IQueryHandler<ListSchedules, List<ScheduleView>> list, CatalogCache catalogs, TimeProvider clock)
    : IQueryHandler<GetScheduleCalendar, Result<ScheduleCalendar>>
{
    public async Task<Result<ScheduleCalendar>> HandleAsync(GetScheduleCalendar query, CancellationToken stop)
    {
        if (ScheduleCalendarRules.Check(query.From, query.To) is { } wrong) return Error.Invalid(wrong);
        var now = clock.GetUtcNow();
        var (from, to) = (query.From.ToUniversalTime(), query.To.ToUniversalTime());
        var views = await list.HandleAsync(new ListSchedules(query.DeviceId, Endings: true), stop);
        var schedules = await db.Schedules.AsNoTracking().Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place)
            .Where(s => query.DeviceId == null || s.DeviceId == query.DeviceId).ToListAsync(stop);
        var known = schedules.ToDictionary(s => s.Id);

        var times = new List<(Schedule Schedule, CalendarTime Time)>();
        var runs = await db.ScheduleRuns.AsNoTracking().Where(r => r.At >= from && r.At < to).ToListAsync(stop);
        foreach (var run in runs.Where(r => known.ContainsKey(r.ScheduleId)))
            times.Add((known[run.ScheduleId], new(run.ScheduleId, run.At, StateOf(run.Result), run.Error, null)));
        foreach (var schedule in schedules)
        {
            if (schedule.DueAt is { } due && due >= from && due < to && !runs.Any(r => r.ScheduleId == schedule.Id && r.At == due))
                times.Add((schedule, new(schedule.Id, due, CalendarState.Waiting, null, null)));
            // Suspendue, elle se montre quand même, en pointillés ; terminée, non. Une fin de durée suspendue n'existe pas.
            var paused = !schedule.Enabled && schedule.Undoes is null;
            if ((schedule.NextAt is null && !paused) || schedule.Timetable is not { } timetable) continue;
            var start = now > from ? now : from;
            foreach (var at in ScheduleCalendarRules.Between(timetable, schedule.Zone, start.AddTicks(-1), to)
                         .Where(at => !runs.Any(r => r.ScheduleId == schedule.Id && r.At == at)))
                times.Add((schedule, new(schedule.Id, at.ToUniversalTime(), paused ? CalendarState.Paused : schedule.SkipAt == at ? CalendarState.Skip
                    : schedule.Undoes is null && schedule.Site.IsPaused(at) ? CalendarState.Held : CalendarState.Coming, null, null)));
        }

        // Une fois sautée ou passée ne contredit rien.
        var coming = times.Where(t => t.Time.State is CalendarState.Coming or CalendarState.Waiting).ToList();
        var lights = await LightsAsync(coming.Select(t => t.Schedule), stop);
        var scenes = await ScenesAsync(coming.Select(t => t.Schedule), stop);
        var conflicts = ScheduleCalendarRules.Conflicts(coming.SelectMany(t => t.Schedule.SceneId is { } scene
            ? scenes.GetValueOrDefault(scene, []).Select(s => new CalendarSlot(t.Schedule.Id, s.DeviceId!, s.Type!, s.Data!, t.Time.At))
            : t.Schedule.Room is { } room
            ? lights[room.PlaceId].Where(l => room.RoomId is null || l.RoomId == room.RoomId).Select(l => new CalendarSlot(
                t.Schedule.Id, l.Device.Id, l.Type, l.Turn(RoomLights.Read(t.Schedule.Type, t.Schedule.Data) == true), t.Time.At))
            : [new CalendarSlot(t.Schedule.Id, t.Schedule.DeviceId!, t.Schedule.Type, t.Schedule.Data, t.Time.At)]));
        var shown = views.Select(v => v.Id).ToHashSet();
        return new ScheduleCalendar(
            [.. views.Where(v => times.Any(t => t.Schedule.Id == v.Id))],
            [.. times.Where(t => shown.Contains(t.Schedule.Id)).OrderBy(t => t.Time.At)
                .Select(t => conflicts.TryGetValue((t.Schedule.Id, t.Time.At), out var other) ? t.Time with { ConflictWith = other } : t.Time)]);
    }

    /// <summary>Les lumières d'aujourd'hui des lieux visés : une pièce contredit aussi une commande donnée à l'une de ses lampes.</summary>
    private async Task<Dictionary<Guid, List<PlacedLight>>> LightsAsync(IEnumerable<Schedule> schedules, CancellationToken stop)
    {
        var lights = new Dictionary<Guid, List<PlacedLight>>();
        foreach (var place in schedules.Select(s => s.Room?.PlaceId).OfType<Guid>().Distinct())
            lights[place] = await RoomLights.OfPlaceAsync(db, await catalogs.GetAsync(Language.Current, stop), place, stop);
        return lights;
    }

    /// <summary>Ce que règlent les ambiances programmées : chacun de leurs réglages peut en contredire un autre.</summary>
    private async Task<Dictionary<Guid, ScenarioStep[]>> ScenesAsync(IEnumerable<Schedule> schedules, CancellationToken stop)
    {
        var ids = schedules.Select(s => s.SceneId).OfType<Guid>().Distinct().ToArray();
        return ids.Length == 0 ? [] : await db.Scenes.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Steps, stop);
    }

    private static CalendarState StateOf(ScheduleResult result) => result switch
    {
        ScheduleResult.Sent => CalendarState.Sent,
        ScheduleResult.Done => CalendarState.Done,
        ScheduleResult.Failed => CalendarState.Failed,
        ScheduleResult.Offline => CalendarState.Offline,
        ScheduleResult.Refused => CalendarState.Refused,
        ScheduleResult.Skipped => CalendarState.Skipped,
        ScheduleResult.Held => CalendarState.Held,
        ScheduleResult.Nothing => CalendarState.Nothing,
        _ => CalendarState.Missed,
    };
}

/// <summary>Saute une fois à venir d'une programmation, ou ne la saute plus (<paramref name="At"/> nul). Une seule à la fois.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SkipScheduleOnce(Guid Id, DateTimeOffset? At);

public sealed class SkipScheduleOnceHandler(KiwibiDbContext db, TimeProvider clock, IAccountNotifier notifier) : ICommandHandler<SkipScheduleOnce, Done>
{
    public async Task<Result<Done>> HandleAsync(SkipScheduleOnce command, CancellationToken stop)
    {
        if (await db.Schedules.Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place)
                .SingleOrDefaultAsync(s => s.Id == command.Id && s.Undoes == null, stop) is not { } schedule) return Error.NotFound;
        if (command.At is { } at)
        {
            if (!schedule.Enabled || at <= clock.GetUtcNow()
                || schedule.Timetable is not { } timetable || !ScheduleCalendarRules.IsOneOf(timetable, schedule.Zone, at))
                return Error.Invalid(T("Cette fois n'est pas l'une de celles à venir."));
            schedule.SkipAt = at.ToUniversalTime();
        }
        else schedule.SkipAt = null;
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(schedule.AccountId, schedule.Site.Id, "schedule", schedule.DeviceId ?? "");
        return new Done();
    }
}
