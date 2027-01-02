using Kiwibi.Application.Mails;
using Kiwibi.Application.Machines;
using Kiwibi.Application.Sensors;
using Kiwibi.Application.Auth;
using Microsoft.EntityFrameworkCore.Query;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Core.History;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Kiwibi.Application.Notifications;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Trash;

public enum TrashKind { Device, Place, AlertRule, Scenario, Schedule, Scene }

/// <param name="Device">L'appareil visé, ou l'appareil lui-même.</param>
/// <param name="Order">Pour une programmation : le code de l'ordre, que la page nomme d'après le catalogue.</param>
/// <param name="ErasedAt">Le moment où il sera effacé pour de bon.</param>
public sealed record TrashItemView(
    TrashKind Kind, string Id, string Name, string? Device, string? Place, string? Order,
    DateTimeOffset DeletedAt, string? DeletedBy, DateTimeOffset ErasedAt);

/// <summary>
/// Mettre à la corbeille, restaurer, effacer pour de bon : commun aux suppressions, à la page « Corbeille » et au
/// nettoyage. Un appareil à la corbeille est coupé par Mosquitto mais garde sa clé.
/// </summary>
public sealed class TrashBin(
    KiwibiDbContext db, CurrentAccount current, IDeviceAccess access, IAccountNotifier notifier, TimeProvider clock,
    IConfiguration configuration, SettingTrail trail, Live.LiveKeeper live, MachineQuestions machines, AccountMails? mails = null)
{
    /// <summary>Le super administrateur est prévenu ce temps avant qu'un appareil soit effacé.</summary>
    public static readonly TimeSpan Warning = TimeSpan.FromDays(3);

    /// <summary>Combien de temps la corbeille garde ce qu'on y met.</summary>
    public TimeSpan Kept => TimeSpan.FromDays(configuration.GetValue<int?>("Kiwibi:TrashRetentionDays") ?? 30);

    /// <summary>Faux si rien ne correspondait.</summary>
    public async Task<bool> PutAsync<T>(IQueryable<T> items, CancellationToken stop) where T : class, ITrashable
    {
        var by = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleOrDefaultAsync(stop);
        var now = clock.GetUtcNow();
        await trail.NoteItemsAsync(db, items.Where(x => EF.Property<DateTimeOffset?>(x, nameof(ITrashable.DeletedAt)) == null), ChangeAction.Trashed, stop);
        return await items.ExecuteUpdateAsync(s => s
            .SetProperty(x => EF.Property<DateTimeOffset?>(x, nameof(ITrashable.DeletedAt)), now)
            .SetProperty(x => EF.Property<string?>(x, nameof(ITrashable.DeletedBy)), by), stop) > 0;
    }

    public async Task<Result<Done>> PutDeviceAsync(string id, CancellationToken stop)
    {
        var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == id, stop);
        if (device is null) return Error.NotFound;
        // Coupée tout de suite : elle ne pourra plus rien envoyer ni recevoir tant qu'elle y est.
        if (device.ProtectedSecret is not null) await access.SetEnabledAsync(id, false, stop);
        if (device.Online)
        {
            device.Online = false;
            db.Events.Add(new DeviceEvent { DeviceId = id, At = clock.GetUtcNow(), Type = EventType.Offline });
            await db.SaveChangesAsync(stop);
        }
        await PutAsync(db.Devices.Where(d => d.Id == id), stop);
        if (device.Bought) await db.TellDoorAsync(id, stop);
        await live.EndAllAsync(v => v.Stream.Device == id, stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", id);
        return new Done();
    }

    public async Task RestoreDeviceAsync(Device device, CancellationToken stop)
    {
        // Son lieu revient avec lui : il n'y a pas d'appareil sans lieu.
        await RestoreAsync(db.Places.Where(p => p.Id == device.PlaceId && p.DeletedAt != null), stop);
        await RestoreAsync(db.Devices.Where(d => d.Id == device.Id), stop);
        await db.Devices.Where(d => d.Id == device.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.TrashWarnedAt, (DateTimeOffset?)null), stop);
        // Même clé qu'avant : la carte revient seule à sa prochaine connexion.
        if (device.ProtectedSecret is not null) await access.SetEnabledAsync(device.Id, true, stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
    }

    public async Task RestoreAsync<T>(IQueryable<T> items, CancellationToken stop) where T : class, ITrashable
    {
        await trail.NoteItemsAsync(db, items.Where(x => EF.Property<DateTimeOffset?>(x, nameof(ITrashable.DeletedAt)) != null), ChangeAction.Restored, stop);
        await items.ExecuteUpdateAsync(Cleared, stop);
    }

    /// <summary>Efface pour de bon ce qui n'a rien d'autre à nettoyer (règles, scénarios, programmations) ; rend leur nombre.</summary>
    public async Task<int> EraseAsync<T>(IQueryable<T> items, CancellationToken stop) where T : class, ITrashable
    {
        await trail.NoteItemsAsync(db, items, ChangeAction.Deleted, stop);
        return await items.ExecuteDeleteAsync(stop);
    }

    private static void Cleared<T>(UpdateSettersBuilder<T> s) where T : class => s
        .SetProperty(x => EF.Property<DateTimeOffset?>(x, nameof(ITrashable.DeletedAt)), (DateTimeOffset?)null)
        .SetProperty(x => EF.Property<string?>(x, nameof(ITrashable.DeletedBy)), (string?)null);

    /// <summary>
    /// Efface pour de bon ces appareils et tout ce qui leur appartient, après avoir retiré leur accès à Mosquitto.
    /// Lu sans filtre : le nettoyage passe par ici pour tous les comptes.
    /// </summary>
    public async Task EraseDevicesAsync(IQueryable<Device> devices, CancellationToken stop)
    {
        foreach (var id in await devices.Select(d => d.Id).ToListAsync(stop))
        {
            await access.RevokeAsync(id, stop);
            await ForgetMachineAsync(id, stop);
            await trail.NoteItemsAsync(db, db.Devices.IgnoreQueryFilters().Where(d => d.Id == id), ChangeAction.Deleted, stop);
            await db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).ExecuteDeleteAsync(stop);
            // Un capteur du commerce : son accès et ses messages partent avec lui. Un serveur LoRaWAN emporte ceux de ses capteurs que personne n'a qualifiés ;
            // il part le premier : la porte verrouille dans cet ordre.
            var waiting = await db.Sensors.IgnoreQueryFilters().Where(s => s.SourceId == id && s.QualifiedAt == null).Select(s => s.Id).ToArrayAsync(stop);
            await db.Sensors.IgnoreQueryFilters().Where(s => s.Id == id).ExecuteDeleteAsync(stop);
            if (waiting.Length > 0) await db.Sensors.IgnoreQueryFilters().Where(s => waiting.Contains(s.Id)).ExecuteDeleteAsync(stop);
        }
    }

    /// <summary>Son boîtier cesse de la lire. Absent, il ne pourra de toute façon plus rien envoyer pour elle.</summary>
    private async Task ForgetMachineAsync(string id, CancellationToken stop)
    {
        var box = await db.Machines.IgnoreQueryFilters().Where(m => m.DeviceId == id)
            .Join(db.Devices.IgnoreQueryFilters().Where(d => d.Online), m => m.BoxId, d => d.Id, (_, d) => d).AsNoTracking().SingleOrDefaultAsync(stop);
        if (box is not null) await machines.ForgetAsync(box, id, stop);
    }

    /// <summary>Un lieu n'a plus, à ce moment, que des appareils à la corbeille : ils partent avec lui.</summary>
    public async Task ErasePlacesAsync(IQueryable<Place> places, CancellationToken stop)
    {
        var ids = await places.Select(p => p.Id).ToListAsync(stop);
        await EraseDevicesAsync(db.Devices.IgnoreQueryFilters().Where(d => ids.Contains(d.PlaceId) && d.DeletedAt != null), stop);
        await trail.NoteItemsAsync(db, db.Places.IgnoreQueryFilters().Where(p => ids.Contains(p.Id)), ChangeAction.Deleted, stop);
        await db.Places.IgnoreQueryFilters().Where(p => ids.Contains(p.Id)).ExecuteDeleteAsync(stop);
    }

    /// <summary>
    /// Prévient le super administrateur de chaque compte dont des appareils seront effacés d'ici <see cref="Warning"/>.
    /// Ceux du jour suivant partent dans le même e-mail : un compte en reçoit un par jour au plus.
    /// </summary>
    public async Task WarnAsync(CancellationToken stop)
    {
        if (mails is null) return;
        var now = clock.GetUtcNow();
        var due = now - Kept + Warning;
        var soon = due + TimeSpan.FromDays(1);
        var accounts = await db.Devices.IgnoreQueryFilters().Where(d => d.DeletedAt < due && d.TrashWarnedAt == null)
            .Select(d => d.AccountId).Distinct().ToListAsync(stop);
        foreach (var account in accounts)
        {
            var devices = await db.Devices.IgnoreQueryFilters()
                .Where(d => d.AccountId == account && d.DeletedAt < soon && d.TrashWarnedAt == null)
                .OrderBy(d => d.DeletedAt).Select(d => new { d.Id, d.Name, DeletedAt = d.DeletedAt!.Value }).ToListAsync(stop);
            if (await AccountOwner.FindAsync(db, account, stop) is { } owner && await db.WantsAsync(owner.User.Id, Topic.Trash, Channel.Email, stop))
                mails.TrashEnding(owner.User, owner.Account, string.Join(", ", devices.Select(d => d.Name)), devices.Count,
                    LocalTimes.Say(devices[0].DeletedAt + Kept, owner.Zone));
            var ids = devices.Select(d => d.Id).ToList();
            await db.Devices.IgnoreQueryFilters().Where(d => ids.Contains(d.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.TrashWarnedAt, now), stop);
        }
    }

    /// <summary>Ce que la corbeille garde depuis plus longtemps que <see cref="Kept"/>, dans tous les comptes.</summary>
    public async Task EraseExpiredAsync(CancellationToken stop)
    {
        var limit = clock.GetUtcNow() - Kept;
        await EraseDevicesAsync(db.Devices.IgnoreQueryFilters().Where(d => d.DeletedAt < limit), stop);
        await EraseAsync(db.AlertRules.IgnoreQueryFilters().Where(r => r.DeletedAt < limit), stop);
        await EraseAsync(db.Scenarios.IgnoreQueryFilters().Where(s => s.DeletedAt < limit), stop);
        await EraseAsync(db.Schedules.IgnoreQueryFilters().Where(s => s.DeletedAt < limit), stop);
        await EraseAsync(db.Scenes.IgnoreQueryFilters().Where(s => s.DeletedAt < limit), stop);
        await ErasePlacesAsync(db.Places.IgnoreQueryFilters().Where(p => p.DeletedAt < limit), stop);
    }
}

/// <summary>Ce que la personne peut voir dans la corbeille : ses lieux, et les lieux eux-mêmes pour le super administrateur.</summary>
public sealed class TrashReader(KiwibiDbContext db, CurrentAccount current, TrashBin bin)
{
    public async Task<List<TrashItemView>> ListAsync(CancellationToken stop)
    {
        db.ShowTrash = true;
        var kept = bin.Kept;
        var items = new List<TrashItemView>();
        items.AddRange((await db.Devices.Where(d => d.DeletedAt != null)
                .Select(d => new { d.Id, d.Name, Place = db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).FirstOrDefault(), d.DeletedAt, d.DeletedBy })
                .ToListAsync(stop))
            .Select(d => new TrashItemView(TrashKind.Device, d.Id, d.Name, d.Name, d.Place, null, d.DeletedAt!.Value, d.DeletedBy, d.DeletedAt.Value + kept)));
        if (current.Role == MemberRole.SuperAdministrator)
            items.AddRange((await db.Places.Where(p => p.DeletedAt != null).Select(p => new { p.Id, p.Name, p.DeletedAt, p.DeletedBy }).ToListAsync(stop))
                .Select(p => new TrashItemView(TrashKind.Place, p.Id.ToString(), p.Name, null, p.Name, null, p.DeletedAt!.Value, p.DeletedBy, p.DeletedAt.Value + kept)));
        items.AddRange((await db.AlertRules.Where(r => r.DeletedAt != null)
                .Select(r => new
                {
                    r.Id, r.Name, Device = db.Devices.Where(d => d.Id == r.DeviceId).Select(d => d.Name).FirstOrDefault(),
                    Place = db.Places.Where(p => p.Id == r.PlaceId).Select(p => p.Name).FirstOrDefault(), r.DeletedAt, r.DeletedBy,
                })
                .ToListAsync(stop))
            .Select(r => new TrashItemView(TrashKind.AlertRule, r.Id.ToString(), r.Name, r.Device, r.Place, null, r.DeletedAt!.Value, r.DeletedBy, r.DeletedAt.Value + kept)));
        items.AddRange((await db.Scenarios.Where(s => s.DeletedAt != null)
                .Select(s => new { s.Id, s.Name, Device = s.Device == null ? null : s.Device.Name, Place = s.Place == null ? null : s.Place.Name, s.DeletedAt, s.DeletedBy })
                .ToListAsync(stop))
            .Select(s => new TrashItemView(TrashKind.Scenario, s.Id.ToString(), s.Name, s.Device, s.Place, null, s.DeletedAt!.Value, s.DeletedBy, s.DeletedAt.Value + kept)));
        items.AddRange((await db.Schedules.Where(s => s.DeletedAt != null)
                .Select(s => new
                {
                    s.Id, Device = s.Device == null ? null : s.Device.Name, Place = s.Place == null ? null : s.Place.Name,
                    Room = db.Rooms.Where(r => r.Id == s.RoomId).Select(r => r.Name).FirstOrDefault(),
                    Scene = db.Scenes.Where(x => x.Id == s.SceneId).Select(x => x.Name).FirstOrDefault(), s.Type, s.DeletedAt, s.DeletedBy,
                })
                .ToListAsync(stop))
            .Select(s => new TrashItemView(TrashKind.Schedule, s.Id.ToString(), s.Device ?? s.Scene ?? s.Room ?? s.Place!, s.Device, s.Place, s.Type, s.DeletedAt!.Value, s.DeletedBy, s.DeletedAt.Value + kept)));
        items.AddRange((await db.Scenes.Where(s => s.DeletedAt != null)
                .Select(s => new { s.Id, s.Name, Place = db.Places.Where(p => p.Id == s.PlaceId).Select(p => p.Name).FirstOrDefault(), s.DeletedAt, s.DeletedBy })
                .ToListAsync(stop))
            .Select(s => new TrashItemView(TrashKind.Scene, s.Id.ToString(), s.Name, null, s.Place, null, s.DeletedAt!.Value, s.DeletedBy, s.DeletedAt.Value + kept)));
        return [.. items.OrderByDescending(i => i.DeletedAt)];
    }
}

/// <summary>Administrateurs seulement : null pour un utilisateur.</summary>
public sealed record ListTrash(int Page = 1);

public sealed class ListTrashHandler(TrashReader reader, CurrentAccount current) : IQueryHandler<ListTrash, Page<TrashItemView>?>
{
    public async Task<Page<TrashItemView>?> HandleAsync(ListTrash query, CancellationToken stop) =>
        current.Role > MemberRole.Administrator ? null : (await reader.ListAsync(stop)).ToPage(query.Page);
}

/// <summary>Pour le compteur du menu. Administrateurs seulement : null pour un utilisateur.</summary>
public sealed record CountTrash;

public sealed class CountTrashHandler(TrashReader reader, CurrentAccount current) : IQueryHandler<CountTrash, int?>
{
    public async Task<int?> HandleAsync(CountTrash query, CancellationToken stop) =>
        current.Role > MemberRole.Administrator ? null : (await reader.ListAsync(stop)).Count;
}

[AllowedFor(MemberRole.Administrator)]
public sealed record RestoreFromTrash(TrashKind Kind, string Id);

public sealed class RestoreFromTrashHandler(KiwibiDbContext db, CurrentAccount current, TrashBin bin)
    : ICommandHandler<RestoreFromTrash, Done>
{
    public async Task<Result<Done>> HandleAsync(RestoreFromTrash command, CancellationToken stop)
    {
        db.ShowTrash = true;
        switch (command.Kind)
        {
            case TrashKind.Device:
                var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == command.Id && d.DeletedAt != null, stop);
                if (device is null) return Error.NotFound;
                await bin.RestoreDeviceAsync(device, stop);
                return new Done();
            case TrashKind.Place:
                if (current.Role != MemberRole.SuperAdministrator) return Error.Forbidden;
                return await Restored(db.Places.Where(p => p.Id == Id(command) && p.DeletedAt != null), stop);
            case TrashKind.AlertRule:
                var rule = await db.AlertRules.Where(r => r.Id == Id(command) && r.DeletedAt != null)
                    .Select(r => new
                    {
                        Device = db.Devices.Where(d => d.Id == r.DeviceId && d.DeletedAt != null).Select(d => d.Name).FirstOrDefault(),
                        Place = db.Places.Where(p => p.Id == r.PlaceId && p.DeletedAt != null).Select(p => p.Name).FirstOrDefault(),
                    })
                    .SingleOrDefaultAsync(stop);
                if (rule is null) return Error.NotFound;
                if (rule.Device is not null) return DeviceFirst(rule.Device);
                if (rule.Place is not null) return PlaceFirst(rule.Place);
                return await Restored(db.AlertRules.Where(r => r.Id == Id(command)), stop);
            case TrashKind.Scenario:
                var scenario = await db.Scenarios.Where(s => s.Id == Id(command) && s.DeletedAt != null)
                    .Select(s => new
                    {
                        Device = s.Device != null && s.Device.DeletedAt != null ? s.Device.Name : null,
                        Place = s.Place != null && s.Place.DeletedAt != null ? s.Place.Name : null,
                    }).SingleOrDefaultAsync(stop);
                if (scenario is null) return Error.NotFound;
                if (scenario.Device is not null) return DeviceFirst(scenario.Device);
                if (scenario.Place is not null) return PlaceFirst(scenario.Place);
                return await Restored(db.Scenarios.Where(s => s.Id == Id(command)), stop);
            case TrashKind.Schedule:
                var schedule = await db.Schedules.Where(s => s.Id == Id(command) && s.DeletedAt != null)
                    .Select(s => new
                    {
                        Device = s.Device != null && s.Device.DeletedAt != null ? s.Device.Name : null,
                        Place = s.Place != null && s.Place.DeletedAt != null ? s.Place.Name : null,
                    })
                    .SingleOrDefaultAsync(stop);
                if (schedule is null) return Error.NotFound;
                if (schedule.Device is not null) return DeviceFirst(schedule.Device);
                if (schedule.Place is not null) return PlaceFirst(schedule.Place);
                return await Restored(db.Schedules.Where(s => s.Id == Id(command)), stop);
            case TrashKind.Scene:
                var site = await db.Scenes.Where(s => s.Id == Id(command) && s.DeletedAt != null)
                    .Select(s => db.Places.First(p => p.Id == s.PlaceId)).AsNoTracking().SingleOrDefaultAsync(stop);
                if (site is null) return Error.NotFound;
                if (site.DeletedAt is not null) return PlaceFirst(site.Name);
                return await Restored(db.Scenes.Where(s => s.Id == Id(command)), stop);
            default:
                return Error.NotFound;
        }
    }

    private async Task<Result<Done>> Restored<T>(IQueryable<T> items, CancellationToken stop) where T : class, ITrashable
    {
        if (!await items.AnyAsync(stop)) return Error.NotFound;
        await bin.RestoreAsync(items, stop);
        return new Done();
    }

    private static Guid Id(RestoreFromTrash command) => Guid.TryParse(command.Id, out var id) ? id : Guid.Empty;

    private static Error DeviceFirst(string device) =>
        new(ErrorKind.Conflict, T($"Restaurez d'abord l'appareil « {device} », qui est aussi à la corbeille."));

    private static Error PlaceFirst(string place) =>
        new(ErrorKind.Conflict, T($"Restaurez d'abord le lieu « {place} », qui est aussi à la corbeille."));
}

/// <summary>Efface pour de bon un élément de la corbeille. Le mot de passe est redemandé.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record EraseFromTrash(TrashKind Kind, string Id, string? Password);

public sealed class EraseFromTrashHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, TrashBin bin)
    : ICommandHandler<EraseFromTrash, Done>
{
    public async Task<Result<Done>> HandleAsync(EraseFromTrash command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        db.ShowTrash = true;
        Guid.TryParse(command.Id, out var id);
        switch (command.Kind)
        {
            case TrashKind.Device:
                var devices = db.Devices.Where(d => d.Id == command.Id && d.DeletedAt != null);
                if (!await devices.AnyAsync(stop)) return Error.NotFound;
                await bin.EraseDevicesAsync(devices, stop);
                return new Done();
            case TrashKind.Place:
                if (current.Role != MemberRole.SuperAdministrator) return Error.Forbidden;
                var places = db.Places.Where(p => p.Id == id && p.DeletedAt != null);
                if (!await places.AnyAsync(stop)) return Error.NotFound;
                await bin.ErasePlacesAsync(places, stop);
                return new Done();
            case TrashKind.AlertRule:
                return Erased(await bin.EraseAsync(db.AlertRules.Where(r => r.Id == id && r.DeletedAt != null), stop));
            case TrashKind.Scenario:
                return Erased(await bin.EraseAsync(db.Scenarios.Where(s => s.Id == id && s.DeletedAt != null), stop));
            case TrashKind.Schedule:
                return Erased(await bin.EraseAsync(db.Schedules.Where(s => s.Id == id && s.DeletedAt != null), stop));
            case TrashKind.Scene:
                return Erased(await bin.EraseAsync(db.Scenes.Where(s => s.Id == id && s.DeletedAt != null), stop));
            default:
                return Error.NotFound;
        }
    }

    private static Result<Done> Erased(int count) => count == 0 ? Error.NotFound : new Done();
}

/// <summary>
/// Vide la corbeille de ce que la personne voit : ses lieux, et les lieux eux-mêmes pour le super administrateur.
/// Le mot de passe est redemandé.
/// </summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record EmptyTrash(string? Password);

public sealed class EmptyTrashHandler(KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, TrashBin bin)
    : ICommandHandler<EmptyTrash, Done>
{
    public async Task<Result<Done>> HandleAsync(EmptyTrash command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        db.ShowTrash = true;
        await bin.EraseAsync(db.AlertRules.Where(r => r.DeletedAt != null), stop);
        await bin.EraseAsync(db.Scenarios.Where(s => s.DeletedAt != null), stop);
        await bin.EraseAsync(db.Schedules.Where(s => s.DeletedAt != null), stop);
        await bin.EraseAsync(db.Scenes.Where(s => s.DeletedAt != null), stop);
        await bin.EraseDevicesAsync(db.Devices.Where(d => d.DeletedAt != null), stop);
        if (current.Role == MemberRole.SuperAdministrator) await bin.ErasePlacesAsync(db.Places.Where(p => p.DeletedAt != null), stop);
        return new Done();
    }
}
