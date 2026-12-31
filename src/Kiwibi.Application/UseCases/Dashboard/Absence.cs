using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Photos;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Dashboard;

/// <summary>
/// La personne est devant Kiwibi : elle vient de l'ouvrir, ou d'y toucher. Une page qui se relit seule n'en est pas une
/// visite, et ne doit pas l'envoyer.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record RecordVisit;

public sealed class RecordVisitHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<RecordVisit, Done>
{
    /// <summary>Partie moins longtemps, elle n'a rien manqué qu'elle ne retrouve facilement.</summary>
    public static readonly TimeSpan Away = TimeSpan.FromHours(8);

    public async Task<Result<Done>> HandleAsync(RecordVisit command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        // En une écriture : le téléphone et l'ordinateur ouverts ensemble ne comptent qu'un retour.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Visits" ("UserId", "SeenAt") VALUES ({current.UserId}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET
                "LeftAt" = CASE WHEN "Visits"."SeenAt" <= {now - Away} THEN "Visits"."SeenAt" ELSE "Visits"."LeftAt" END,
                "BackAt" = CASE WHEN "Visits"."SeenAt" <= {now - Away} THEN {now} ELSE "Visits"."BackAt" END,
                "SeenAt" = greatest("Visits"."SeenAt", {now})
            """, stop);
        return new Done();
    }
}

/// <summary>« Vu » : la carte ne revient pas, sur aucun de ses appareils.</summary>
[AllowedFor(MemberRole.User)]
public sealed record DismissAbsence;

public sealed class DismissAbsenceHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<DismissAbsence, Done>
{
    public async Task<Result<Done>> HandleAsync(DismissAbsence command, CancellationToken stop)
    {
        await db.Visits.Where(v => v.UserId == current.UserId).ExecuteUpdateAsync(s => s
            .SetProperty(v => v.LeftAt, (DateTimeOffset?)null).SetProperty(v => v.BackAt, (DateTimeOffset?)null), stop);
        return new Done();
    }
}

public sealed record PastOutageView(string PlaceName, OutageView Outage);

/// <param name="Times">Combien de fois cette règle a prévenu pour cet appareil ; <paramref name="Alert"/> est la dernière.</param>
public sealed record PastAlertView(AlertView Alert, int Times);

/// <summary>Un scénario ou une commande programmée qui n'a pas abouti.</summary>
/// <param name="Scenario">Son nom ; null pour une commande programmée.</param>
/// <param name="Target">L'appareil en cause, ou la pièce ou le lieu visé.</param>
/// <param name="Error">En français, comme dans le journal des automatismes.</param>
public sealed record PastFailureView(Guid Id, string? Scenario, string? Target, DateTimeOffset At, int Times, string? Error);

/// <summary>Un événement important, compté.</summary>
public sealed record PastEventView(string DeviceId, string DeviceName, string Signal, DateTimeOffset At, int Times, bool Alert);

/// <summary>Ce qui s'est passé et ne demande plus rien. Ce qui dure est dans « À regarder », et n'est pas répété.</summary>
/// <param name="Others">Ce qui ne tient pas dans la carte.</param>
public sealed record AbsenceView(
    DateTimeOffset From, DateTimeOffset To, List<PastOutageView> Outages, List<PastAlertView> Alerts, List<PastFailureView> Failures,
    List<PastEventView> Events, int Others);

/// <summary>Null : elle n'est pas partie assez longtemps, il ne s'est rien passé, ou elle a dit « Vu ».</summary>
public sealed record GetAbsence;

public sealed class GetAbsenceHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock)
    : IQueryHandler<GetAbsence, AbsenceView?>
{
    public const int MaxLines = 5;
    /// <summary>Sans « Vu », la carte s'efface d'elle-même.</summary>
    public static readonly TimeSpan Shown = TimeSpan.FromDays(1);
    /// <summary>Après de longues vacances, le plus ancien n'intéresse plus.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromDays(30);
    private const string Contact = "contact";
    private static readonly ScheduleResult[] Lost = [ScheduleResult.Failed, ScheduleResult.Offline, ScheduleResult.Missed, ScheduleResult.Refused];

    public async Task<AbsenceView?> HandleAsync(GetAbsence query, CancellationToken stop)
    {
        var visit = await db.Visits.AsNoTracking().SingleOrDefaultAsync(v => v.UserId == current.UserId, stop);
        if (visit is not { LeftAt: { } left, BackAt: { } to } || clock.GetUtcNow() - to >= Shown) return null;
        var from = left > to - Longest ? left : to - Longest;

        var outages = await OutagesAsync(from, to, stop);
        var alerts = await AlertsAsync(from, to, stop);
        var failures = await FailuresAsync(from, to, stop);
        var events = await EventsAsync(from, to, stop);
        var total = outages.Count + alerts.Count + failures.Count + events.Count;
        if (total == 0) return null;

        var room = MaxLines;
        List<T> Fit<T>(List<T> lines)
        {
            List<T> kept = [.. lines.Take(room)];
            room -= kept.Count;
            return kept;
        }
        return new AbsenceView(left, to, Fit(outages), Fit(alerts), Fit(failures), Fit(events), Math.Max(0, total - MaxLines));
    }

    private async Task<List<PastOutageView>> OutagesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var outages = await db.Outages.AsNoTracking().Where(o => o.EndedAt > from && o.Since < to).OrderByDescending(o => o.EndedAt)
            .Select(o => new { Outage = o, Place = db.Places.Where(p => p.Id == o.PlaceId).Select(p => p.Name).First() }).ToListAsync(stop);
        if (outages.Count == 0) return [];
        var ids = outages.SelectMany(o => o.Outage.Devices).Distinct().ToList();
        var names = await db.Devices.Where(d => ids.Contains(d.Id)).OrderBy(d => d.Name).Select(d => new OutageDeviceView(d.Id, d.Name)).ToListAsync(stop);
        return [.. outages.Select(o => new PastOutageView(o.Place, OutageView.Of(o.Outage, names)))];
    }

    private async Task<List<PastAlertView>> AlertsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var closed = db.Alerts.Where(a => a.OpenedAt < to && a.ClosedAt > from
            // Un retour n'est pas un problème ; une coupure commune a déjà sa ligne.
            && a.Rule!.Kind != AlertKind.Online && a.OutageId == null
            // Revenu depuis : « À regarder » le dit.
            && !db.Alerts.Any(o => o.RuleId == a.RuleId && o.DeviceId == a.DeviceId && o.OpenedAt != null && o.ClosedAt == null));
        var times = (await closed.OrderByDescending(a => a.OpenedAt).Select(a => new { a.Id, a.RuleId, a.DeviceId, a.Element }).ToListAsync(stop))
            .GroupBy(a => (a.RuleId, a.DeviceId, a.Element)).ToDictionary(g => g.First().Id, g => g.Count());
        var last = times.Keys.ToList();
        return [.. (await ListAlertsHandler.View(db, db.Alerts.Where(a => last.Contains(a.Id))).ToListAsync(stop))
            .Select(a => new PastAlertView(a, times[a.Id])).OrderByDescending(a => a.Alert.Urgent).ThenByDescending(a => a.Alert.OpenedAt)];
    }

    private async Task<List<PastFailureView>> FailuresAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var runs = await db.ScenarioRuns.AsNoTracking().Where(r => r.Result == ScenarioResult.Failed && r.At > from && r.At < to)
            .Join(db.Scenarios, r => r.ScenarioId, s => s.Id, (r, s) => new { Run = r, s.Name, Stopped = !s.Enabled && s.Suspended != null })
            // Kiwibi l'a suspendu : « À regarder » le dit à ceux qui peuvent le reprendre.
            .Where(r => current.Role == MemberRole.User || !r.Stopped).ToListAsync(stop);
        var schedules = await db.ScheduleRuns.AsNoTracking().Where(r => Lost.Contains(r.Result) && r.At > from && r.At < to)
            .Join(db.Schedules, r => r.ScheduleId, s => s.Id, (r, s) => new
            {
                Run = r,
                Target = s.DeviceId != null ? db.Devices.Where(d => d.Id == s.DeviceId).Select(d => d.Name).FirstOrDefault()
                    : db.Rooms.Where(o => o.Id == s.RoomId).Select(o => o.Name).FirstOrDefault() ?? db.Places.Where(p => p.Id == s.PlaceId).Select(p => p.Name).FirstOrDefault(),
            }).ToListAsync(stop);
        var broken = runs.Select(r => r.Run.Steps.FirstOrDefault(s => s.Error is not null)?.DeviceId).OfType<string>().Distinct().ToList();
        var names = await db.Devices.Where(d => broken.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, stop);
        return
        [
            .. runs.GroupBy(r => r.Run.ScenarioId).Select(g =>
            {
                var last = g.MaxBy(r => r.Run.At)!;
                var step = last.Run.Steps.FirstOrDefault(s => s.Error is not null);
                return new PastFailureView(g.Key, last.Name, step?.DeviceId is { } id ? names.GetValueOrDefault(id) : null, last.Run.At, g.Count(), step?.Error);
            }).Concat(schedules.GroupBy(r => r.Run.ScheduleId).Select(g =>
            {
                var last = g.MaxBy(r => r.Run.At)!;
                return new PastFailureView(g.Key, null, last.Target, last.Run.At, g.Count(), last.Run.Error);
            })).OrderByDescending(f => f.At),
        ];
    }

    /// <summary>Ce que le catalogue tient pour un problème, une personne vue, et les portes. Un simple mouvement ne compte pas : il y en aurait des centaines.</summary>
    private async Task<List<PastEventView>> EventsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var counted = await db.Events.Where(e => e.Type == EventType.Reported && e.Signal != null && e.Signal != Restarts.Event && e.At > from && e.At < to
                && !EF.Functions.JsonExists(e.Data, PhotoReview.Refuted))
            .GroupBy(e => new { e.DeviceId, e.Signal }).Select(g => new { g.Key.DeviceId, Signal = g.Key.Signal!, At = g.Max(e => e.At), Times = g.Count() }).ToListAsync(stop);
        if (counted.Count == 0) return [];
        var ids = counted.Select(c => c.DeviceId).Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new
        {
            d.Id, d.Name, d.Contract, Kind = Categories.Of(d.Contract, d.Category, d.Latest.Select(l => l.Metric), d.Capabilities),
        }).ToDictionaryAsync(d => d.Id, stop);
        // Une règle a déjà prévenu de cet événement : sa ligne suffit.
        var told = (await db.Alerts.Where(a => a.Rule!.Kind == AlertKind.Event && a.OpenedAt < to && (a.ClosedAt == null || a.ClosedAt > from))
            .Select(a => new { a.DeviceId, a.Rule!.Signal }).ToListAsync(stop)).Select(a => (a.DeviceId, a.Signal)).ToHashSet();
        var catalog = await catalogs.GetAsync(stop);
        return
        [
            .. counted.Where(c => devices.ContainsKey(c.DeviceId) && !told.Contains((c.DeviceId, c.Signal))).Select(c =>
            {
                var device = devices[c.DeviceId];
                var alert = catalog.For(device.Contract).Find(c.Signal, SignalKind.Event)?.Alert == true;
                return (Important: alert || c.Signal == PhotoReview.Person || device.Kind.Category == Contact,
                    View: new PastEventView(c.DeviceId, device.Name, c.Signal, c.At, c.Times, alert));
            }).Where(c => c.Important).Select(c => c.View).OrderByDescending(c => c.Alert).ThenByDescending(c => c.At),
        ];
    }
}
