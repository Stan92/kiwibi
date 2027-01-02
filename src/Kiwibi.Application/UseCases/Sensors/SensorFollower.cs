using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Notices;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>
/// Qualifie les nouveaux capteurs d'un modèle choisi, comme le dernier du même modèle. Au moindre écart, le capteur attend une
/// personne. Ceux qui gèrent son lieu sont prévenus.
/// </summary>
public sealed class SensorFollower(KiwibiDbContext db, SensorQualifier qualifier, TimeProvider clock)
{
    private static readonly TimeSpan BetweenNotices = TimeSpan.FromHours(1);
    private const int MaxNamed = 10;

    /// <summary>Ceux qui attendent, derrière un serveur à qui on a demandé de les qualifier.</summary>
    internal static IQueryable<Sensor> Waiting(IQueryable<Sensor> sensors, IQueryable<Sensor> relays) =>
        sensors.Where(s => s.QualifiedAt == null && !s.Suspended && s.MessageCount > 0 && s.Announced != null
            && relays.Any(r => r.Id == s.SourceId && !r.Suspended && r.AutoModels.Contains(s.Announced)));

    /// <summary>Les responsables de ces capteurs peuvent être prévenus maintenant.</summary>
    internal static IQueryable<Sensor> Untold(IQueryable<Sensor> sensors, IQueryable<Sensor> relays, DateTimeOffset now) =>
        sensors.Where(s => s.AutoUntold && !relays.Any(r => r.Id == s.SourceId && r.AutoToldAt > now - BetweenNotices));

    internal async Task FollowAsync(IReadOnlyCollection<string> ids, CancellationToken stop)
    {
        var messages = await SeenValues.LoadAsync(db, ids, stop);
        foreach (var sensor in await db.Sensors.AsNoTracking().Where(s => ids.Contains(s.Id)).ToListAsync(stop))
        {
            var seen = SeenValues.Of(messages.GetValueOrDefault(sensor.Id) ?? []);
            if (await db.KnownAsync(sensor, seen, stop, same: true) is not { } like) continue;
            await qualifier.QualifyAsync(sensor.Id, like.Rule!.Model, SensorLikeness.For(like.Rule.Values, seen, true), stop, alone: true);
            db.ChangeTracker.Clear();
        }
    }

    internal async Task TellAsync(Guid account, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var added = await Untold(db.Sensors, db.Sensors, now).OrderBy(s => s.Name).ToListAsync(stop);
        var sources = added.Select(s => s.SourceId).Distinct().ToList();
        var relays = await db.Sensors.Where(s => sources.Contains(s.Id)).ToListAsync(stop);
        foreach (var place in added.GroupBy(s => s.PlaceId))
        {
            var (names, count) = (place.Select(s => s.Name).ToList(), place.Count());
            Text title = count == 1 ? T($"{names[0]} a été ajouté tout seul") : T($"{count} capteurs ont été ajoutés tout seuls");
            List<Text> lines = [.. count == 1 ? [] : names.Take(MaxNamed).Select(Ready)];
            if (count > MaxNamed) lines.Add(T($"… et {count - MaxNamed} de plus."));
            lines.Add(T($"Même modèle et mêmes valeurs qu'un capteur déjà qualifié."));
            lines.Add(T($"Pour que les prochains attendent votre accord : page de {string.Join(", ", relays.Select(r => r.Name))}, « Nouveaux capteurs »."));
            foreach (var manager in await db.PlaceManagersAsync(account, place.Key, stop))
                await db.AddNoticeAsync(manager, title, [.. lines], count == 1 ? $"devices/{place.First().Id}" : "devices", now, stop);
        }
        foreach (var relay in relays) relay.AutoToldAt = now;
        foreach (var sensor in added) sensor.AutoUntold = false;
        await db.SaveChangesAsync(stop);
    }
}
