using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <param name="DeviceId">Son appareil dans Kiwibi. Null : pas encore ajouté.</param>
/// <param name="Kind">Ce qu'il sera une fois ajouté : ampoule, capteur…</param>
/// <param name="Trashed">Son appareil est à la corbeille.</param>
/// <param name="Gone">Il n'est plus dans Zigbee2MQTT.</param>
public sealed record ZigbeeThingView(
    string Ieee, string Name, string? Vendor, string? Model, DeviceKind Kind, ZigbeeLimit Limit, string? DeviceId, bool Trashed, bool Gone, DateTimeOffset? LastAt);

/// <param name="Listed">Sa liste d'appareils est arrivée : la liaison marche.</param>
public sealed record HomeView(
    string Id, string Name, Guid PlaceId, string UserName, bool Online, bool Suspended, bool Listed, DateTimeOffset? LastMessageAt, List<ZigbeeThingView> Devices);

/// <summary>Les Zigbee2MQTT des lieux que gère la personne, et leurs appareils. Null : elle ne gère rien.</summary>
public sealed record ListHomes;

public sealed class ListHomesHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs) : IQueryHandler<ListHomes, List<HomeView>?>
{
    public async Task<List<HomeView>?> HandleAsync(ListHomes query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        // À la corbeille, l'appareil qui représente la maison n'est plus visible, et elle non plus.
        var homes = await (from s in db.Sensors.AsNoTracking()
            join d in db.Devices on s.Id equals d.Id
            where s.Home
            orderby s.Name, s.Id
            select new { Sensor = s, d.Online }).ToListAsync(stop);
        var ids = homes.Select(h => h.Sensor.Id).ToArray();
        var things = (await db.ZigbeeThings.AsNoTracking().Where(t => ids.Contains(t.HomeId)).OrderBy(t => t.Name).ThenBy(t => t.Ieee)
            .Select(t => new { Thing = t, Visible = db.Devices.Any(d => d.Id == t.DeviceId) }).ToListAsync(stop)).ToLookup(t => t.Thing.HomeId);
        var catalog = await catalogs.GetAsync(stop);
        return [.. homes.Select(h => new HomeView(h.Sensor.Id, h.Sensor.Name, h.Sensor.PlaceId, h.Sensor.UserName, h.Online, h.Sensor.Suspended,
            h.Sensor.HomeTopic is not null, h.Sensor.LastMessageAt, [.. things[h.Sensor.Id].Select(t => new ZigbeeThingView(
                t.Thing.Ieee, t.Thing.Name, t.Thing.Said.Vendor, t.Thing.Said.Model, KindOf(t.Thing, catalog), t.Thing.Said.Limit, t.Thing.DeviceId,
                t.Thing.DeviceId is not null && !t.Visible, t.Thing.Gone, t.Thing.LastAt))]))];
    }

    /// <summary>Décrit comme s'il était ajouté : ce que la liste montre est ce qu'on obtiendra.</summary>
    private static DeviceKind KindOf(ZigbeeThing thing, Catalog catalog)
    {
        var device = new Device { Id = "", Name = thing.Name };
        ZigbeeDevices.Describe(device, thing, catalog, default);
        return Categories.Of(device.Contract, null, thing.Rule!.Values.Where(v => v is { IsState: false, Code: not null }).Select(v => v.Code!), []);
    }
}

/// <summary>Un accès pour un Zigbee2MQTT. Il est aussitôt un appareil, une passerelle : sa coupure se voit et s'annonce comme les autres.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record CreateHome(string? Name, Guid PlaceId);

public sealed class CreateHomeHandler(KiwibiDbContext db, IntakeSettings intake, TimeProvider clock) : ICommandHandler<CreateHome, SensorAccessView>
{
    private const int MaxHomes = 10;

    public async Task<Result<SensorAccessView>> HandleAsync(CreateHome command, CancellationToken stop)
    {
        if (intake.Host.Length == 0) return new Error(ErrorKind.Conflict, T("Cette installation de Kiwibi ne reçoit pas les capteurs du commerce."));
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (await db.Places.Where(p => p.Id == command.PlaceId).Select(p => (Guid?)p.AccountId).SingleOrDefaultAsync(stop) is not { } account)
            return Error.Invalid(T("Choisissez un lieu."));
        if (await db.Sensors.IgnoreQueryFilters().CountAsync(s => s.AccountId == account && s.Home, stop) >= MaxHomes)
            return new Error(ErrorKind.Conflict, T($"{MaxHomes} Zigbee2MQTT au plus par compte."));

        var (password, now) = (SensorCredentials.NewPassword(), clock.GetUtcNow());
        var home = new Sensor
        {
            Id = DeviceId.New(), Name = name, PlaceId = command.PlaceId, UserName = SensorCredentials.NewUserName(name), Home = true,
            PasswordHash = SensorCredentials.Hash(password), CreatedAt = now, QualifiedAt = now,
        };
        db.Sensors.Add(home);
        db.Devices.Add(new Device
        {
            Id = home.Id, Name = name, PlaceId = command.PlaceId, CreatedAt = now, Bought = true, ContractAt = now,
            Contract = SensorContract.Of(new SensorRule(null, []), new HashSet<string>()) with { Model = "zigbee2mqtt", Name = "Zigbee2MQTT", Category = Categories.Gateway },
        });
        await db.SaveChangesAsync(stop);
        return new SensorAccessView(home.Id, name, intake.Host, intake.Port, home.UserName, password);
    }
}

/// <param name="Name">Null : son nom dans Zigbee2MQTT.</param>
/// <param name="PlaceId">Null : le lieu de sa maison.</param>
public sealed record ZigbeeChoice(string? Ieee, string? Name = null, Guid? PlaceId = null, Guid? RoomId = null);

/// <summary>Fait entrer dans Kiwibi les appareils cochés. Ceux qui y sont déjà sont laissés tels quels.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record AddZigbeeDevices(string HomeId, List<ZigbeeChoice>? Devices);

public sealed class AddZigbeeDevicesHandler(KiwibiDbContext db, CatalogCache catalogs, IAccountNotifier notifier, TimeProvider clock)
    : ICommandHandler<AddZigbeeDevices, Done>
{
    public async Task<Result<Done>> HandleAsync(AddZigbeeDevices command, CancellationToken stop)
    {
        if (command.Devices is not { Count: > 0 and <= ZigbeeList.MaxDevices } chosen) return Error.Invalid(T("Choisissez au moins un appareil."));
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await HomeLock.TakeAsync(db, command.HomeId, stop) is not { } home
            || await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.HomeId, stop) is not { } gateway) return Error.NotFound;
        var addresses = chosen.Select(c => c.Ieee).OfType<string>().Distinct().ToArray();
        var things = await db.ZigbeeThings.Where(t => t.HomeId == home.Id && addresses.Contains(t.Ieee)).ToDictionaryAsync(t => t.Ieee, stop);
        var (catalog, now) = (await catalogs.GetAsync(stop), clock.GetUtcNow());
        var added = new List<(Guid Place, string Id)> { (home.PlaceId, home.Id) };
        foreach (var choice in chosen.DistinctBy(c => c.Ieee))
        {
            if (choice.Ieee is null || things.GetValueOrDefault(choice.Ieee) is not { } thing || thing.Gone) return Error.Invalid(T("Cet appareil n'est plus dans Zigbee2MQTT."));
            if (thing.DeviceId is not null) continue;
            if (thing.Said.Limit != ZigbeeLimit.None) return Error.Invalid(T($"« {Ready(thing.Name)} » ne peut pas entrer dans Kiwibi."));
            if (Names.Clean(choice.Name ?? Short(thing.Name)) is not { } name) return Names.Bad;
            var place = choice.PlaceId ?? home.PlaceId;
            if (!await db.Places.AnyAsync(p => p.Id == place, stop)) return Error.Invalid(T("Choisissez un lieu."));
            if (choice.RoomId is { } room && !await db.Rooms.AnyAsync(r => r.Id == room && r.PlaceId == place, stop)) return Error.NotFound;

            var device = new Device { Id = DeviceId.New(), AccountId = home.AccountId, Name = name, PlaceId = place, RoomId = choice.RoomId, CreatedAt = now, Bought = true };
            ZigbeeDevices.Describe(device, thing, catalog, now);
            db.Devices.Add(device);
            // Une ampoule a sa propre pièce, comme tout objet.
            if (choice.RoomId is { } own) device.ElementRooms.AddRange(device.Elements.Select(e => new ElementRoom { DeviceId = device.Id, Element = e.Id, RoomId = own }));
            thing.DeviceId = device.Id;
            if (thing is { Last: { } last, LastAt: { } at })
            {
                // Il a parlé avant d'être ajouté : sa page n'est pas vide.
                ZigbeeDevices.Apply(db, device, thing, new SensorMessage { At = at, SensorId = home.Id, Topic = "", Payload = last }, new MinuteRows());
                (device.FirstSeenAt, device.LastSeenAt) = (at, at);
            }
            device.Online = gateway.Online && thing.Available != false && (thing.Available == true || thing.LastAt is not null);
            added.Add((place, device.Id));
        }
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        foreach (var (place, id) in added) await notifier.NotifyAsync(home.AccountId, place, "device", id);
        return new Done();
    }

    /// <summary>« maison/salon/lampe » : Zigbee2MQTT permet un nom plus long que les nôtres.</summary>
    private static string Short(string name) => name.Length <= Names.MaxLength ? name : name[..Names.MaxLength];
}
