using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Places;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Schedules;
using Kiwibi.Core.Sky;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Schedules;

/// <summary>Le soleil des prochains jours en un lieu, à partir d'aujourd'hui. Vide : le lieu n'a pas de position.</summary>
/// <param name="TimeZone">Les jours sont ceux de ce fuseau : celui de qui programme.</param>
public sealed record GetSun(Guid PlaceId, string? TimeZone, int Days);

public sealed class GetSunHandler(KiwibiDbContext db, TimeProvider clock) : IQueryHandler<GetSun, List<SunDay>?>
{
    /// <summary>Assez pour les trois prochaines fois d'une programmation qui n'a lieu qu'un jour par semaine.</summary>
    public const int MaxDays = 28;

    /// <returns>Null : ce lieu ou ce fuseau n'existe pas.</returns>
    public async Task<List<SunDay>?> HandleAsync(GetSun query, CancellationToken stop)
    {
        if (query.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(query.TimeZone, out var zone)) return null;
        if (await db.Places.AsNoTracking().SingleOrDefaultAsync(p => p.Id == query.PlaceId, stop) is not { } place) return null;
        if (place.Position is not var (latitude, longitude)) return [];
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);
        return [.. Enumerable.Range(0, Math.Clamp(query.Days, 1, MaxDays)).Select(i => Sun.Of(today.AddDays(i), zone, latitude, longitude))];
    }
}

/// <summary>Les programmations qui suivent le soleil, quand la position de leur lieu change.</summary>
public sealed class SunSchedules(KiwibiDbContext db, CatalogCache catalogs, TimeProvider clock, IAccountNotifier notifier)
{
    internal static Text NoPosition(string place) =>
        T($"Le lieu « {place} » n'a pas de position : Kiwibi en a besoin pour savoir quand le soleil s'y lève et s'y couche.");

    public Task PlaceMovedAsync(Guid place, CancellationToken stop) => ReplanAsync(db.Schedules.Where(s => s.PlaceId == place || s.Device!.PlaceId == place), stop);

    public Task DeviceMovedAsync(string device, CancellationToken stop) => ReplanAsync(db.Schedules.Where(s => s.DeviceId == device), stop);

    private async Task ReplanAsync(IQueryable<Schedule> schedules, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var followed = await schedules.Where(s => s.Sun != null && s.Enabled && s.NextAt != null)
            .Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place).ToListAsync(stop);
        foreach (var schedule in followed)
        {
            if (schedule.Timetable is { } timetable)
            {
                // Déjà partie aujourd'hui : quelques minutes d'écart ne la font pas repartir.
                var after = schedule.LastAt?.AddHours(12) is { } rest && rest > now ? rest : now;
                schedule.NextAt = timetable.Next(after, schedule.Zone)?.ToUniversalTime();
                // La fois à sauter reste celle du même jour.
                if (schedule.SkipAt is { } skip) schedule.SkipAt = timetable.Next(skip.AddHours(-12), schedule.Zone)?.ToUniversalTime();
                continue;
            }
            var reason = NoPosition(schedule.Site.Name);
            schedule.Suspend(reason.In(Language.French));
            await db.TellAsync(catalogs, schedule, [schedule.CreatedBy], [reason, ScheduleNotices.Suspended], now, stop);
        }
        await db.SaveChangesAsync(stop);
        foreach (var (site, device) in followed.Select(s => (s.Site, s.DeviceId)).Distinct())
            await notifier.NotifyAsync(site.AccountId, site.Id, "schedule", device ?? "");
    }
}

internal static class ScheduleNotices
{
    internal static readonly Text Suspended = T("Cette programmation est suspendue, jusqu'à ce que vous la repreniez.");

    /// <summary>Prépare un message sur cette programmation pour ces personnes. À enregistrer ensuite.</summary>
    internal static async Task TellAsync(
        this KiwibiDbContext db, CatalogCache catalogs, Schedule schedule, List<Guid> people, Text[] lines, DateTimeOffset now, CancellationToken stop)
    {
        var (title, line, page) = schedule.SceneId is { } scene ? await OfSceneAsync()
            : schedule.Room is { } room ? await OfRoomAsync() : await OfDeviceAsync(schedule.Device!);
        // Retirée du compte, une personne n'en reçoit plus rien.
        foreach (var person in await db.Memberships.Where(m => m.AccountId == schedule.AccountId && people.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(stop))
            await db.AddNoticeAsync(person, title, [line, .. lines], page, now, stop);

        async Task<(Text, Text, string)> OfSceneAsync()
        {
            var name = await db.Scenes.Where(s => s.Id == scene).Select(s => s.Name).SingleOrDefaultAsync(stop);
            return (T("Commande programmée : lancer une ambiance"), Ready(name is null ? schedule.Site.Name : $"{name}, {schedule.Site.Name}"), "automations?tab=schedules");
        }

        async Task<(Text, Text, string)> OfRoomAsync()
        {
            var name = await db.Rooms.Where(r => r.Id == room.RoomId).Select(r => r.Name).SingleOrDefaultAsync(stop);
            return (RoomLights.Read(schedule.Type, schedule.Data) == true ? T("Commande programmée : allumer les lumières") : T("Commande programmée : éteindre les lumières"),
                Ready(name is null ? schedule.Site.Name : $"{name}, {schedule.Site.Name}"), "automations?tab=schedules");
        }

        async Task<(Text, Text, string)> OfDeviceAsync(Device device)
        {
            var order = (await catalogs.GetAsync(stop)).For(device.Contract).FindOrder(schedule.Type)?.Name ?? schedule.Type;
            var place = await db.Places.Where(p => p.Id == device.PlaceId).Select(p => p.Name).SingleAsync(stop);
            var target = DeviceOrders.TargetName(device, schedule.Type, schedule.Data.GetValueOrDefault(Elements.DataKey));
            // Une fin de durée se voit sous son réglage.
            var tab = schedule.Undoes is not null ? "orders" : "automations";
            return (schedule.Undoes is not null ? T($"Fin d'une durée : {order}") : T($"Commande programmée : {order}"),
                Ready($"{target}, {place}"), $"devices/{device.Id}?tab={tab}");
        }
    }
}
