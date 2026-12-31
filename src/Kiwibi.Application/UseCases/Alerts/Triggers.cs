using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>Une condition à surveiller : celle d'une règle d'alerte, ou celle d'un scénario.</summary>
public interface ITrigger
{
    AlertKind Kind { get; }
    string? Signal { get; }
    string? Element { get; }
    Comparison? Comparison { get; }
    double? Threshold { get; }
    int Minutes { get; }
    Guid EventCursor { get; }
}

/// <param name="Online">Un retour en ligne, et non un événement annoncé par la carte.</param>
/// <param name="Away">Pour un retour en ligne : la durée de l'absence. Null si l'appareil n'avait jamais été vu partir.</param>
internal sealed record Reported(Guid Id, string DeviceId, string? Signal, DateTimeOffset At, bool Online = false, TimeSpan? Away = null);

/// <summary>Ce qui est vrai en ce moment, pour les alertes comme pour les scénarios.</summary>
internal static class Triggers
{
    private const int MaxEvents = 1000;

    /// <summary>Un instant, et non un état qui dure.</summary>
    public static bool IsMomentary(this ITrigger trigger) => trigger.Kind is AlertKind.Event or AlertKind.Online;

    /// <summary>Les valeurs au-delà du seuil. « temperature » surveille aussi « temperature.outside ».</summary>
    public static List<double> Passed(this ITrigger trigger, IEnumerable<LatestValue> latest) =>
        [.. latest.Where(l => Thresholds.Covers(trigger.Signal!, l.Metric) && trigger.Comparison!.Value.Passed(l.Value, trigger.Threshold!.Value)).Select(l => l.Value)];

    /// <summary>Les événements de cette condition arrivés depuis son dernier passage. « motion.garden » est un « motion ».</summary>
    public static IEnumerable<Reported> Seen(this ITrigger trigger, string deviceId, List<Reported> events) =>
        events.Where(e => e.DeviceId == deviceId && e.Id.CompareTo(trigger.EventCursor) > 0 && (trigger.Kind == AlertKind.Online
            // Une première connexion compte toujours ; un retour, si l'absence a duré assez.
            ? e.Online && (e.Away is not { } away || away >= TimeSpan.FromMinutes(trigger.Minutes))
            : !e.Online && e.Signal?.Split('.', 2)[0] == trigger.Signal));

    /// <summary>
    /// Les événements arrivés depuis le dernier passage. Leur identifiant croît avec l'heure de leur arrivée : celui
    /// d'une photo prise hier et envoyée aujourd'hui compte aujourd'hui.
    /// </summary>
    public static async Task<List<Reported>> NewEventsAsync(this KiwibiDbContext db, IEnumerable<ITrigger> triggers, CancellationToken stop)
    {
        var watching = triggers.Where(t => t.IsMomentary()).ToList();
        if (watching.Count == 0) return [];
        var floor = watching.Min(t => t.EventCursor);
        var found = await db.Events.AsNoTracking()
            .Where(e => (e.Type == EventType.Reported || e.Type == EventType.Online) && e.Id.CompareTo(floor) > 0)
            .OrderBy(e => e.Id).Take(MaxEvents)
            .Select(e => new { e.Id, e.DeviceId, e.Signal, e.Type, e.At }).ToListAsync(stop);

        var events = new List<Reported>(found.Count);
        var timed = watching.Any(t => t.Kind == AlertKind.Online && t.Minutes > 0);
        foreach (var e in found)
        {
            if (e.Type != EventType.Online) events.Add(new Reported(e.Id, e.DeviceId, e.Signal, e.At));
            else if (!timed) events.Add(new Reported(e.Id, e.DeviceId, null, e.At, Online: true));
            else
            {
                // L'absence : depuis le dernier départ noté avant ce retour.
                var left = await db.Events.AsNoTracking()
                    .Where(o => o.DeviceId == e.DeviceId && o.Type == EventType.Offline && o.Id.CompareTo(e.Id) < 0)
                    .OrderByDescending(o => o.Id).Select(o => (DateTimeOffset?)o.At).FirstOrDefaultAsync(stop);
                events.Add(new Reported(e.Id, e.DeviceId, null, e.At, Online: true, Away: e.At - left));
            }
        }
        return events;
    }
}
