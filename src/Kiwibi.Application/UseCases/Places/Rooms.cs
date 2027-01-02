using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.History;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Places;
using Kiwibi.Core.Search;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Places;

/// <param name="Things">Combien d'appareils et d'objets derrière une carte y sont rangés.</param>
public sealed record RoomView(Guid Id, Guid PlaceId, string Name, string Icon, int Things);

/// <summary>Les pièces des lieux visibles.</summary>
public sealed record ListRooms;

public sealed class ListRoomsHandler(KiwibiDbContext db) : IQueryHandler<ListRooms, List<RoomView>>
{
    public async Task<List<RoomView>> HandleAsync(ListRooms query, CancellationToken stop)
    {
        var rooms = await db.Rooms.AsNoTracking().OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(stop);
        var devices = await db.Devices.AsNoTracking()
            .Select(d => new { d.RoomId, d.Elements, Chosen = d.ElementRooms.Select(e => new { e.Element, e.RoomId }).ToList() }).ToListAsync(stop);
        // Un objet n'a que sa pièce à lui, jamais celle de sa carte ; un choix gardé pour un objet disparu ne compte pas.
        var things = devices
            .SelectMany(d => d.Elements.Select(e => d.Chosen.FirstOrDefault(c => c.Element == e.Id)?.RoomId).Append(d.RoomId))
            .OfType<Guid>().CountBy(id => id).ToDictionary();
        return [.. rooms.Select(r => new RoomView(r.Id, r.PlaceId, r.Name, r.Icon, things.GetValueOrDefault(r.Id)))];
    }
}

/// <summary>Quelque chose à ranger : un appareil, ou un objet derrière lui.</summary>
/// <param name="Element">L'objet derrière la carte ; null : l'appareil lui-même.</param>
/// <param name="Holder">Le nom de la carte qui le porte, pour un objet.</param>
/// <param name="RoomId">La pièce choisie ; null : sans affectation, même si la carte d'un objet en a une.</param>
/// <param name="NeverSeen">L'appareil ne s'est jamais connecté : sans doute un essai abandonné.</param>
public sealed record ThingView(string DeviceId, string? Element, string Name, string? Holder, DeviceKind Kind, Guid PlaceId, Guid? RoomId, bool NeverSeen = false);

/// <summary>Tout ce qui se range : chaque carte suivie de ses objets, celles à qui il manque quelque chose d'abord.</summary>
public sealed record ListThings;

public sealed class ListThingsHandler(KiwibiDbContext db, CatalogCache catalogs) : IQueryHandler<ListThings, List<ThingView>>
{
    public async Task<List<ThingView>> HandleAsync(ListThings query, CancellationToken stop)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var devices = await db.Devices.AsNoTracking().OrderBy(d => db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).FirstOrDefault())
            .ThenBy(d => d.Name).ThenBy(d => d.Id).Select(d => new
            {
                d.Id, d.Name, d.PlaceId, d.RoomId, d.Contract, d.Elements, d.Bought, d.LastSeenAt,
                Kind = Categories.Of(d.Contract, d.Category, d.Latest.Select(l => l.Metric), d.Capabilities),
                Chosen = d.ElementRooms.Select(r => new { r.Element, r.RoomId }).ToList(),
            }).ToListAsync(stop);
        // Une ampoule ou un capteur du commerce est un seul objet : ce qu'il porte n'est pas ailleurs que lui.
        return [.. devices.Select(d => d.Elements.Where(_ => !d.Bought || d.Elements.Count > 1).Select(e =>
            {
                var kind = d.Contract?.In(catalog.Language).Kinds?.FirstOrDefault(k => k.Kind == e.Kind);
                return new ThingView(d.Id, e.Id, Elements.Label(e, kind?.Name ?? "").Trim(), d.Name, KindOf(kind), d.PlaceId, d.Chosen.FirstOrDefault(c => c.Element == e.Id)?.RoomId);
            }).Prepend(new ThingView(d.Id, null, d.Name, null, d.Kind, d.PlaceId, d.RoomId, d.LastSeenAt is null)).ToList())
            .OrderBy(things => things.TrueForAll(t => t.RoomId is not null)).SelectMany(things => things)];
    }

    /// <summary>La même règle que l'écran : une lampe se reconnaît à ce qu'elle s'allume.</summary>
    internal static DeviceKind KindOf(ElementKind? kind)
    {
        var category = Categories.Find(kind?.Category ?? (kind?.Orders.Any(o => o.Code == "on") == true ? "light" : null)) ?? Categories.Find("other")!;
        return new DeviceKind(category.Code, category.Icon, category.Color);
    }
}

/// <param name="Icon">Null : proposée d'après le nom.</param>
[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record CreateRoom(Guid PlaceId, string? Name, string? Icon);

public sealed class CreateRoomHandler(KiwibiDbContext db, TimeProvider clock) : ICommandHandler<CreateRoom, RoomView>
{
    internal static readonly Error BadIcon = Error.Invalid(T("Cette icône n'existe pas."));
    private static readonly Error Taken = new(ErrorKind.Conflict, T("Ce lieu a déjà une pièce de ce nom."));

    /// <summary>« Cuisine » et « cuisine » seraient la même : sans majuscules ni accents.</summary>
    internal static Error? Check(IEnumerable<string> others, string name) =>
        others.Any(o => SearchText.Fold(o) == SearchText.Fold(name)) ? Taken : null;

    public async Task<Result<RoomView>> HandleAsync(CreateRoom command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Icon is { } icon && !RoomIcons.All.Contains(icon)) return BadIcon;
        if (!await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)) return Error.Invalid(T("Choisissez un lieu."));
        var others = await db.Rooms.Where(r => r.PlaceId == command.PlaceId).Select(r => r.Name).ToListAsync(stop);
        if (others.Count >= Room.MaxPerPlace) return new Error(ErrorKind.Conflict, T($"{Room.MaxPerPlace} pièces au plus dans un lieu."));
        if (Check(others, name) is { } taken) return taken;
        var room = new Room { PlaceId = command.PlaceId, Name = name, Icon = command.Icon ?? RoomIcons.For(name), CreatedAt = clock.GetUtcNow() };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(stop);
        return new RoomView(room.Id, room.PlaceId, room.Name, room.Icon, 0);
    }
}

/// <param name="Icon">Null : proposée d'après le nouveau nom.</param>
[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record UpdateRoom(Guid Id, string? Name, string? Icon);

public sealed class UpdateRoomHandler(KiwibiDbContext db) : ICommandHandler<UpdateRoom, Done>
{
    public async Task<Result<Done>> HandleAsync(UpdateRoom command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Icon is { } icon && !RoomIcons.All.Contains(icon)) return CreateRoomHandler.BadIcon;
        if (await db.Rooms.SingleOrDefaultAsync(r => r.Id == command.Id, stop) is not { } room) return Error.NotFound;
        var others = await db.Rooms.Where(r => r.PlaceId == room.PlaceId && r.Id != room.Id).Select(r => r.Name).ToListAsync(stop);
        if (CreateRoomHandler.Check(others, name) is { } taken) return taken;
        (room.Name, room.Icon) = (name, command.Icon ?? RoomIcons.For(name));
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Ses appareils restent, sans pièce. Rien à récupérer : elle ne passe pas par la corbeille.</summary>
[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record DeleteRoom(Guid Id);

public sealed class DeleteRoomHandler(KiwibiDbContext db, RoomAutomations automations) : ICommandHandler<DeleteRoom, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteRoom command, CancellationToken stop)
    {
        if (await db.Rooms.SingleOrDefaultAsync(r => r.Id == command.Id, stop) is not { } room) return Error.NotFound;
        await automations.SuspendAsync(room, stop);
        db.Rooms.Remove(room);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Range un appareil, ou un objet derrière lui, dans une pièce de son lieu.</summary>
/// <param name="Element">Null : l'appareil lui-même.</param>
/// <param name="RoomId">Null : sans affectation.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record PutInRoom(string DeviceId, string? Element, Guid? RoomId);

public sealed class PutInRoomHandler(KiwibiDbContext db, SettingTrail trail, IAccountNotifier notifier) : ICommandHandler<PutInRoom, Done>
{
    internal static readonly Error Elsewhere = Error.Invalid(T("Cette pièce n'est pas dans le lieu de cet appareil."));

    public async Task<Result<Done>> HandleAsync(PutInRoom command, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device) return Error.NotFound;
        if (command.RoomId is { } id && !await db.Rooms.AnyAsync(r => r.Id == id && r.PlaceId == device.PlaceId, stop))
            return Elsewhere;
        if (command.Element is { } element) return await PutElementAsync(device, element, command.RoomId, stop);

        if (device.Bought) await FollowAsync(device, command.RoomId, stop);
        if (device.RoomId == command.RoomId) return new Done();
        // Cette colonne seulement : la réception des mesures modifie les autres au même moment.
        await db.Devices.Where(d => d.Id == device.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.RoomId, command.RoomId), stop);
        await trail.NoteAsync(db, device, ChangeAction.Updated, stop, new Dictionary<string, object?> { [nameof(Device.RoomId)] = command.RoomId });
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }

    /// <summary>Acheté tel quel, un appareil emmène ce qu'il porte : son ampoule est là où il est.</summary>
    private async Task FollowAsync(Device device, Guid? room, CancellationToken stop)
    {
        await db.ElementRooms.Where(r => r.DeviceId == device.Id).ExecuteDeleteAsync(stop);
        if (room is not { } there) return;
        db.ElementRooms.AddRange(device.Elements.Select(e => new ElementRoom { DeviceId = device.Id, Element = e.Id, RoomId = there }));
        await db.SaveChangesAsync(stop);
    }

    private async Task<Result<Done>> PutElementAsync(Device device, string element, Guid? room, CancellationToken stop)
    {
        var known = await db.ElementRooms.SingleOrDefaultAsync(r => r.DeviceId == device.Id && r.Element == element, stop);
        if (room is null)
        {
            if (known is not null) db.ElementRooms.Remove(known);
        }
        else if (known is not null) known.RoomId = room.Value;
        else if (device.Elements.Any(e => e.Id == element))
            db.ElementRooms.Add(new ElementRoom { DeviceId = device.Id, Element = element, RoomId = room.Value });
        else return Error.Invalid(T("Cet élément n'existe plus : la carte ne l'annonce pas."));
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}
