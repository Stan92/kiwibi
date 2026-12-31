using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <param name="Shown">Faux : le calcul tourne à blanc, rien n'est montré. À ouvrir une fois les écarts réglés avec de vraies mesures.</param>
public sealed record UnusualSettings(bool Shown = false);

/// <summary>Une mesure hors de ses valeurs habituelles en ce moment. Pas forcément un problème.</summary>
/// <param name="Low">Ce qui est habituel à cette heure, avec <paramref name="High"/>.</param>
/// <param name="Notice">Le seuil à proposer pour être prévenu : là où cela commence à se remarquer.</param>
public sealed record UnusualView(
    Guid Id, string DeviceId, string DeviceName, Guid PlaceId, Guid? RoomId, string Metric, Comparison Side, double Value, double Low, double High,
    double Notice, DateTimeOffset Since);

/// <summary>Ce qui est inhabituel en ce moment, le plus loin de l'habitude d'abord. Vide tant que le calcul est à blanc.</summary>
public sealed record ListUnusual;

public sealed class ListUnusualHandler(KiwibiDbContext db, UnusualSettings settings, TimeProvider clock) : IQueryHandler<ListUnusual, List<UnusualView>>
{
    public async Task<List<UnusualView>> HandleAsync(ListUnusual query, CancellationToken stop)
    {
        if (!settings.Shown) return [];
        var now = clock.GetUtcNow();
        var open = await db.UnusualValues.AsNoTracking()
            .Where(u => u.EndedAt == null && !db.UnusualValues.Any(n => n.DeviceId == u.DeviceId && n.Metric == u.Metric && n.NormalUntil > now))
            .Join(db.Devices, u => u.DeviceId, d => d.Id, (u, d) => new { Unusual = u, d.Name, d.PlaceId, d.RoomId }).ToListAsync(stop);
        if (open.Count == 0) return [];
        // Une alerte en cours le dit déjà : un seul message pour une même cause.
        var devices = open.Select(o => o.Unusual.DeviceId).Distinct().ToList();
        var told = (await db.Alerts.Where(a => devices.Contains(a.DeviceId) && a.OpenedAt != null && a.ClosedAt == null && a.Rule!.Signal != null)
            .Select(a => new { a.DeviceId, a.Rule!.Signal }).ToListAsync(stop)).Select(a => (a.DeviceId, Base(a.Signal!))).ToHashSet();
        return
        [
            .. open.Where(o => !told.Contains((o.Unusual.DeviceId, Base(o.Unusual.Metric))))
                .OrderByDescending(o => UsualValues.Distance(o.Unusual.Metric, o.Unusual.Value, o.Unusual.Low, o.Unusual.High)).ThenBy(o => o.Name)
                .Select(o => View(o.Unusual, o.Name, o.PlaceId, o.RoomId)),
        ];
    }

    private static UnusualView View(UnusualValue u, string name, Guid place, Guid? room)
    {
        var margin = UsualValues.Margin(u.Metric) ?? 0;
        var notice = u.Side == Comparison.Above ? Math.Ceiling(u.High + margin) : Math.Floor(u.Low - margin);
        return new UnusualView(u.Id, u.DeviceId, name, place, room, u.Metric, u.Side, u.Value, u.Low, u.High, notice, u.Since);
    }

    private static string Base(string metric) => metric.Split('.', 2)[0];
}

/// <summary>« C'est normal » : cette mesure ne se signale plus pendant une semaine, pour tout le compte. Les alertes continuent.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record AcceptUnusual(Guid Id);

public sealed class AcceptUnusualHandler(KiwibiDbContext db, TimeProvider clock) : ICommandHandler<AcceptUnusual, Done>
{
    public async Task<Result<Done>> HandleAsync(AcceptUnusual command, CancellationToken stop)
    {
        var until = clock.GetUtcNow() + UsualValues.Accepted;
        // Revenue à la normale pendant le geste : la semaine compte quand même.
        return await db.UnusualValues.Where(u => u.Id == command.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.NormalUntil, until), stop) > 0 ? new Done() : Error.NotFound;
    }
}
