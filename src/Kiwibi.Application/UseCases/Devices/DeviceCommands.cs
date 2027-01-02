using Kiwibi.Application.Trash;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Core.History;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Application.Schedules;
using Kiwibi.Core;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Devices;

/// <summary>La clé n'est donnée qu'ici : ensuite, Mosquitto garde l'empreinte d'une moitié, et la base l'autre, chiffrée.</summary>
/// <param name="Connection">Tout ce qu'une carte doit savoir, en un seul texte. Null si l'adresse n'est pas réglée.</param>
public sealed record DeviceKeyView(string DeviceId, string Key, string? Connection);

[AllowedFor(MemberRole.Administrator)]
public sealed record CreateDevice(string? Name, Guid PlaceId, Position? Position, string? Category, bool ForAssistant = true, Guid? RoomId = null);

public sealed class CreateDeviceHandler(
    KiwibiDbContext db, IDeviceAccess access, IDeviceSecrets secrets, IDeviceConnections connections, IAccountNotifier notifier)
    : ICommandHandler<CreateDevice, DeviceKeyView>
{
    internal static readonly Error BadCategory = Error.Invalid(T("Cette catégorie n'existe pas."));

    public async Task<Result<DeviceKeyView>> HandleAsync(CreateDevice command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Position is { IsValid: false }) return Names.BadPosition;
        if (!await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)) return Error.Invalid(T("Choisissez un lieu."));
        if (command.Category is not null && Categories.Find(command.Category) is null) return BadCategory;
        if (command.RoomId is { } room && !await db.Rooms.AnyAsync(r => r.Id == room && r.PlaceId == command.PlaceId, stop)) return PutInRoomHandler.Elsewhere;

        var key = DeviceKey.New();
        var device = new Device
        {
            Id = DeviceId.New(), Name = name, Category = command.Category, ProtectedSecret = secrets.Protect(key), PlaceId = command.PlaceId, RoomId = command.RoomId, CreatedAt = DateTimeOffset.UtcNow,
            Latitude = command.Position?.Latitude, Longitude = command.Position?.Longitude, ForAssistant = command.ForAssistant,
        };
        // Si Mosquitto ne répond pas, l'appareil n'est pas créé non plus.
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        db.Devices.Add(device);
        await db.SaveChangesAsync(stop);
        await access.GrantAsync(device.Id, key, stop);
        await transaction.CommitAsync(stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new DeviceKeyView(device.Id, key, connections.CodeFor(device.Id, key));
    }
}

/// <param name="ForAssistant">Null : inchangé, pour une page ouverte avant que ce choix n'existe.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record UpdateDevice(string Id, string? Name, Guid PlaceId, Position? Position, string? Category, bool? ForAssistant = null);

public sealed class UpdateDeviceHandler(KiwibiDbContext db, SettingTrail trail, SunSchedules sun, IAccountNotifier notifier) : ICommandHandler<UpdateDevice, Done>
{
    public async Task<Result<Done>> HandleAsync(UpdateDevice command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Position is { IsValid: false }) return Names.BadPosition;
        if (!await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)) return Error.Invalid(T("Choisissez un lieu."));
        if (command.Category is not null && Categories.Find(command.Category) is null) return CreateDeviceHandler.BadCategory;
        // Ces colonnes seulement : la réception des mesures modifie les autres au même moment.
        var (latitude, longitude) = (command.Position?.Latitude, command.Position?.Longitude);
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.Id, stop) is not { } before) return Error.NotFound;
        // Une pièce est dans un lieu : en changer la fait perdre, à l'appareil comme à ses ampoules.
        var room = command.PlaceId == before.PlaceId ? before.RoomId : null;
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (command.PlaceId != before.PlaceId) await db.ElementRooms.Where(r => r.DeviceId == command.Id).ExecuteDeleteAsync(stop);
        if (await db.Devices.Where(d => d.Id == command.Id).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.RoomId, d => d.PlaceId == command.PlaceId ? d.RoomId : null)
            .SetProperty(d => d.Name, name).SetProperty(d => d.Category, command.Category).SetProperty(d => d.PlaceId, command.PlaceId)
            .SetProperty(d => d.Latitude, latitude).SetProperty(d => d.Longitude, longitude)
            .SetProperty(d => d.ForAssistant, d => command.ForAssistant ?? d.ForAssistant), stop) == 0) return Error.NotFound;
        if (before.Bought)
        {
            await db.Sensors.Where(s => s.Id == command.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Name, name).SetProperty(x => x.PlaceId, command.PlaceId), stop);
            // Un serveur LoRaWAN : ceux de ses capteurs qui attendent encore le suivent.
            await db.Sensors.Where(s => s.SourceId == command.Id && s.QualifiedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.PlaceId, command.PlaceId), stop);
        }
        await trail.NoteAsync(db, before, ChangeAction.Updated, stop, new Dictionary<string, object?>
        {
            [nameof(Device.Name)] = name, [nameof(Device.Category)] = command.Category, [nameof(Device.PlaceId)] = command.PlaceId,
            [nameof(Device.RoomId)] = room,
            [nameof(Device.Latitude)] = latitude, [nameof(Device.Longitude)] = longitude,
            [nameof(Device.ForAssistant)] = command.ForAssistant ?? before.ForAssistant,
        });
        await transaction.CommitAsync(stop);
        if (command.PlaceId != before.PlaceId) await sun.DeviceMovedAsync(command.Id, stop);
        // Aussi à ceux qui ne voient que son ancien lieu : il y disparaît.
        foreach (var place in new[] { before.PlaceId, command.PlaceId }.Distinct()) await notifier.NotifyAsync(before.AccountId, place, "device", command.Id);
        return new Done();
    }
}

/// <summary>Ce qu'un service d'IA peut savoir de cet appareil, parmi ce que sa carte a décrit.</summary>
/// <param name="ContractAt">Le contrat que la personne avait sous les yeux : son accord ne vaut que pour lui.</param>
/// <param name="About">Vrai : l'assistant lit les descriptions de la carte.</param>
/// <param name="Closed">Ce qui ne sort pas de Kiwibi.</param>
/// <param name="Texts">Les descriptions écrites dans Kiwibi, par mesure, événement ou ordre ; vide : celle de la carte. Null : inchangées.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record SetAiView(string Id, DateTimeOffset? ContractAt, bool About, string[]? Closed, Dictionary<string, string?>? Texts = null);

public sealed class SetAiViewHandler(KiwibiDbContext db, IAccountNotifier notifier, SettingTrail trail) : ICommandHandler<SetAiView, Done>
{
    public async Task<Result<Done>> HandleAsync(SetAiView command, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.Id, stop) is not { } device) return Error.NotFound;
        var known = AiView.Choices(device.Contract).Union(device.Closed);
        string[] closed = [.. (command.Closed ?? []).Distinct().Intersect(known)];
        var accepted = command.About ? device.Contract?.AboutPrint : null;
        var abouts = command.Texts is null ? device.Abouts : AiView.Write(device.Contract, command.Texts);
        if (abouts is null)
            return Error.Invalid(T($"Une description tient en une ligne de {Descriptions.MaxLength} caractères au plus, sans balise, accolade ni adresse web ou e-mail."));
        // Encore ce contrat-là au moment d'écrire : la carte a pu en annoncer un autre entre-temps.
        if (await db.Devices.Where(d => d.Id == command.Id && d.ContractAt == command.ContractAt).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.AboutAccepted, accepted).SetProperty(d => d.Closed, closed).SetProperty(d => d.Abouts, abouts), stop) == 0)
            return new Error(ErrorKind.Conflict, T("La carte vient de changer ce qu'elle annonce : relisez-le avant de choisir."));
        await trail.NoteAsync(db, device, ChangeAction.Updated, stop, new Dictionary<string, object?>
        {
            [nameof(Device.AboutAccepted)] = accepted, [nameof(Device.Closed)] = closed, [nameof(Device.Abouts)] = abouts,
        });
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}

/// <summary>Met l'appareil à la corbeille, avec tout son historique : la carte est coupée, sa clé gardée.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteDevice(string Id);

public sealed class DeleteDeviceHandler(TrashBin bin) : ICommandHandler<DeleteDevice, Done>
{
    public Task<Result<Done>> HandleAsync(DeleteDevice command, CancellationToken stop) => bin.PutDeviceAsync(command.Id, stop);
}

/// <summary>
/// Coupe la carte de Kiwibi en gardant l'appareil et son historique. Le mot de passe est redemandé : la carte ne
/// reviendra qu'avec une nouvelle clé, à lui donner en main propre.
/// </summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record UnlinkDevice(string Id, string? Password);

public sealed class UnlinkDeviceHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, IDeviceAccess access, IDeviceCommandSender sender,
    CatalogCache catalogs, IAccountNotifier notifier, TimeProvider clock)
    : ICommandHandler<UnlinkDevice, Done>
{
    /// <summary>Le temps laissé à la carte pour répondre qu'elle a oublié son code. Passé ce délai, elle est coupée quand même.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    public async Task<Result<Done>> HandleAsync(UnlinkDevice command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        if (!await db.Devices.AnyAsync(d => d.Id == command.Id && !d.Bought, stop)) return Error.NotFound;
        if (await db.Machines.AnyAsync(m => m.DeviceId == command.Id, stop)) return RenewDeviceKey.InBox;
        await TellAsync(command.Id, stop);
        // Relu après l'attente : la carte a pu annoncer elle-même son départ.
        var device = await db.Devices.SingleAsync(d => d.Id == command.Id, stop);

        // Si Mosquitto ne répond pas, la carte reste reliée en entier.
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        device.ProtectedSecret = null;
        if (device.Online)
        {
            // La carte ne pourra plus annoncer elle-même qu'elle est partie.
            device.Online = false;
            db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = clock.GetUtcNow(), Type = EventType.Offline });
        }
        await db.SaveChangesAsync(stop);
        await access.RevokeAsync(device.Id, stop);
        await transaction.CommitAsync(stop);
        // Les pages ouvertes se relisent maintenant : prévenues au départ de la carte, elles ont pu lire l'ancien état.
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }

    /// <summary>
    /// Demande à la carte d'oublier son code, si elle est là et sait le faire. Sans cela elle resterait à frapper à
    /// une porte fermée. Sa réponse est attendue un court instant ; son silence n'empêche rien.
    /// </summary>
    private async Task TellAsync(string deviceId, CancellationToken stop)
    {
        var card = await db.Devices.AsNoTracking().Where(d => d.Id == deviceId).Select(d => new { d.Online, d.Capabilities }).SingleAsync(stop);
        if (!card.Online || !card.Capabilities.Contains(Order.Unlink)) return;
        if ((await catalogs.GetAsync(stop)).FindOrder(Order.Unlink) is not { } kind) return;

        var now = clock.GetUtcNow();
        var order = new DeviceCommand
        {
            DeviceId = deviceId, Type = kind.Code, Data = [], CreatedBy = current.UserId, CreatedAt = now, ExpiresAt = now + kind.Lifetime,
        };
        db.Commands.Add(order);
        await db.SaveChangesAsync(stop);
        await sender.SendAsync(order, stop);

        var until = clock.GetUtcNow() + Patience;
        while (clock.GetUtcNow() < until)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), stop);
            var status = await db.Commands.AsNoTracking().Where(c => c.Id == order.Id).Select(c => c.Status).SingleAsync(stop);
            if (status is not (CommandStatus.Pending or CommandStatus.Sent)) return;
        }
    }
}

[AllowedFor(MemberRole.Administrator)]
/// <param name="NewCard">Elle est pour une autre carte, qui remplace celle-ci : voir <see cref="CardSwaps"/>.</param>
public sealed record RenewDeviceKey(string Id, bool NewCard = false)
{
    internal static readonly Error InBox = new(ErrorKind.Conflict, T("C'est une machine : sa clé est dans son boîtier. « Changer de boîtier » la confie à un autre."));

    /// <summary>Celle que Kiwibi a déjà remise lui-même au boîtier d'une machine. Null : une nouvelle.</summary>
    public string? Given { get; init; }
}

public sealed class RenewDeviceKeyHandler(KiwibiDbContext db, IDeviceAccess access, IDeviceSecrets secrets, IDeviceConnections connections, SettingTrail trail,
    CardSwaps swaps, IAccountNotifier notifier) : ICommandHandler<RenewDeviceKey, DeviceKeyView>
{
    public async Task<Result<DeviceKeyView>> HandleAsync(RenewDeviceKey command, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.Id, stop) is not { Bought: false } device) return Error.NotFound;
        if (command.Given is null && await db.Machines.AnyAsync(m => m.DeviceId == command.Id, stop)) return RenewDeviceKey.InBox;
        var linked = device.ProtectedSecret is not null;
        var key = command.Given ?? DeviceKey.New();
        var secret = secrets.Protect(key);
        // Si Mosquitto ne répond pas, l'ancienne clé reste valable en entier.
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        await db.Devices.Where(d => d.Id == command.Id).ExecuteUpdateAsync(
            s => s.SetProperty(d => d.ProtectedSecret, secret).SetProperty(d => d.Rights, Topics.DeviceRights), stop);
        await trail.NoteAsync(db, device, ChangeAction.Updated, stop, new Dictionary<string, object?> { [nameof(Device.ProtectedSecret)] = secret });
        if (command.NewCard) await swaps.BeginAsync(command.Id, stop);
        if (linked) await access.ReplaceKeyAsync(command.Id, key, stop);
        else
        {
            // Une carte déliée n'a plus d'accès à modifier : on lui en refait un.
            await access.RevokeAsync(command.Id, stop);
            await access.GrantAsync(command.Id, key, stop);
        }
        await transaction.CommitAsync(stop);
        if (command.NewCard) await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new DeviceKeyView(command.Id, key, connections.CodeFor(command.Id, key));
    }
}

/// <summary>Ce qu'un appareil peut recevoir, pour l'ordre que l'on envoie comme pour celui que l'assistant propose.</summary>
internal static class DeviceOrders
{
    /// <summary>
    /// Le nom d'un élément, dans la langue courante. Retiré de la carte, il ne reste que sa sorte et la fin de son identifiant.
    /// </summary>
    /// <param name="type">Un ordre ou un état de sa sorte : « light.on ».</param>
    internal static string ElementName(Device? device, string? type, string id)
    {
        var kind = Elements.Split(type)?.Kind;
        var known = device?.Contract?.In(Language.Current).Kinds?.FirstOrDefault(k => k.Kind == kind);
        if (id == Elements.All) return Elements.AllOf(kind ?? "", known?.Group ?? known?.Name).ToString();
        return Elements.Label(device?.Elements.FirstOrDefault(e => e.Id == id) ?? new Element(id, kind ?? "", ""), known?.Name ?? "").Trim();
    }

    /// <summary>
    /// Les données à envoyer pour cette commande : une seule fois, ou une par élément si elle les vise tous. Sans aucun
    /// élément, elle reste telle quelle : l'envoi dira pourquoi il la refuse.
    /// </summary>
    internal static List<Dictionary<string, string>> Aim(Device device, string type, Dictionary<string, string> data)
    {
        if (data.GetValueOrDefault(Elements.DataKey) != Elements.All || Elements.Split(type) is not var (kind, code)) return [data];
        var aimed = device.Elements.Where(e => e.Kind == kind && Elements.Allows(e, code))
            .Select(e => new Dictionary<string, string>(data) { [Elements.DataKey] = e.Id }).ToList();
        return aimed.Count == 0 ? [data] : aimed;
    }

    /// <summary>« Salon (Passerelle) » pour une commande d'ampoule, sinon le nom de l'appareil.</summary>
    internal static string TargetName(Device device, string? type, string? element) =>
        // Une ampoule Zigbee est à la fois l'appareil et son seul objet : son nom une fois suffit.
        element is null || ElementName(device, type, element) is var name && name == device.Name ? device.Name : $"{name} ({device.Name})";

    /// <summary>Les valeurs en vigueur de ce réglage, celles d'une ampoule pour un ordre d'élément.</summary>
    internal static Dictionary<string, string> CurrentOf(Device device, Order order, IReadOnlyDictionary<string, string> data)
    {
        if (Elements.Split(order.Code) is not var (_, code)) return order.Current(device.State);
        var element = device.Elements.FirstOrDefault(e => e.Id == data.GetValueOrDefault(Elements.DataKey));
        // Une ampoule range ses réglages sous le code de l'ordre de sa sorte : « on », pas « light.on ».
        return (order with { Code = code }).Current(element?.State ?? []);
    }

    /// <summary>Les fins de durée encore prévues pour ce réglage : le même ordre, et la même ampoule.</summary>
    internal static async Task<List<Schedule>> EndsAsync(
        KiwibiDbContext db, string device, string type, IReadOnlyDictionary<string, string> data, CancellationToken stop)
    {
        var element = data.GetValueOrDefault(Elements.DataKey);
        var ends = await db.Schedules.Where(s => s.DeviceId == device && s.Type == type && s.Undoes != null && (s.NextAt != null || s.DueAt != null))
            .ToListAsync(stop);
        return [.. ends.Where(s => s.Data.GetValueOrDefault(Elements.DataKey) == element)];
    }

    /// <summary>La programmation qui remettra la valeur d'avant, au nom de la personne qui a donné l'ordre.</summary>
    internal static Schedule EndOf(DeviceCommand order, Dictionary<string, string> before, DateTimeOffset at, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        if (order.Data.GetValueOrDefault(Elements.DataKey) is { } element) before = new(before) { [Elements.DataKey] = element };
        return new Schedule
        {
            DeviceId = order.DeviceId, Type = order.Type, Data = before, Undoes = order.Data,
            Date = DateOnly.FromDateTime(local.DateTime), Time = TimeOnly.FromDateTime(local.DateTime), TimeZone = zone.Id,
            NextAt = at, CreatedBy = order.CreatedBy!.Value, CreatedAt = order.CreatedAt,
        };
    }

    /// <summary>L'ordre et ses données vérifiées, ou la raison du refus. Être en ligne ou non n'entre pas en compte.</summary>
    /// <param name="later">Il est préparé d'avance : il peut viser tous les éléments d'une sorte.</param>
    internal static Result<(Order Order, Dictionary<string, string> Data)> Read(
        Device device, Catalog catalog, string? type, IReadOnlyDictionary<string, string>? given, bool later = false)
    {
        // Une carte qui s'est décrite a ses propres ordres.
        if (catalog.For(device.Contract).FindOrder(type) is not { Internal: false } order) return Error.Invalid(T("Ordre inconnu."));
        var (data, error) = order.Read(given);
        if (error is not null) return Error.Invalid(error);
        if (Elements.Split(order.Code) is not var (kind, code))
            return device.Capabilities.Contains(order.Code) ? (order, data) : Error.Invalid(T("Cet appareil ne sait pas exécuter cet ordre."));
        // Un élément que la carte annonce encore, de la bonne sorte, et qui comprend cet ordre.
        var id = given?.GetValueOrDefault(Elements.DataKey);
        if (id == Elements.All)
        {
            // Une cible de commande préparée, développée au départ : jamais celle d'un envoi.
            if (!later || !device.Elements.Any(e => e.Kind == kind && Elements.Allows(e, code)))
                return Error.Invalid(T("Aucun élément de cette carte ne peut recevoir cet ordre."));
            data[Elements.DataKey] = Elements.All;
            return (order, data);
        }
        if (device.Elements.FirstOrDefault(e => e.Id == id) is not { } element || element.Kind != kind)
            return Error.Invalid(T("Cet élément n'existe plus : la carte ne l'annonce pas."));
        if (!Elements.Allows(element, code)) return Error.Invalid(T("Cet élément ne sait pas exécuter cet ordre."));
        data[Elements.DataKey] = element.Id;
        return (order, data);
    }

    /// <summary>
    /// Ce qui peut être préparé d'avance, par l'assistant ou pour plus tard. Pas les ordres que Kiwibi envoie de
    /// lui-même, ni l'extinction, dont la carte ne revient pas seule, ni ce qui est trop long pour être relu.
    /// </summary>
    internal static bool CanPrepare(Order order) => order is { Internal: false, Code: not Order.Shutdown }
        && order.Parameters.All(p => p.Kind is not (ParameterKind.Drawing or ParameterKind.Stations));

    internal static readonly Error ByHand = Error.Invalid(T("Cette commande n'est pas permise aux automatismes."));

    /// <summary>Comme <see cref="Read"/>, pour une commande qui partira plus tard.</summary>
    internal static Result<(Order Order, Dictionary<string, string> Data)> ReadLater(
        Device device, Catalog catalog, string? type, IReadOnlyDictionary<string, string>? given)
    {
        var read = Read(device, catalog, type, given, later: true);
        if (read.Error is not null) return read;
        if (read.Value.Order.Manual) return ByHand;
        if (!CanPrepare(read.Value.Order) || !Elements.CanPlan(read.Value.Order.Code))
            return Error.Invalid(T("Cette commande ne se programme pas."));
        // Les choix annoncés par la carte elle-même : ses stations de radio, par exemple.
        return read.Value.Order.WithChoices(device.State).Read(given).Error is { } wrong ? Error.Invalid(wrong) : read;
    }
}

/// <summary>Donne à un appareil un ordre du catalogue.</summary>
/// <param name="Scheduled">Il part d'une programmation.</param>
/// <param name="Minutes">Pour une durée : Kiwibi remettra ensuite la valeur d'avant, à l'heure de <paramref name="TimeZone"/>.</param>
/// <param name="Ending">Il remet la valeur d'avant, à la fin d'une durée.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record SendDeviceCommand(
    string DeviceId, string? Type, Dictionary<string, string>? Data, bool Scheduled = false, int? Minutes = null, string? TimeZone = null,
    bool Ending = false);

public sealed class SendDeviceCommandHandler(
    KiwibiDbContext db, IDeviceCommandSender sender, CurrentAccount current, CatalogCache catalogs, TimeProvider clock)
    : ICommandHandler<SendDeviceCommand, DeviceCommandView>
{
    private static readonly Error Offline = new(ErrorKind.Conflict, T("Cet appareil est hors ligne : il ne peut rien recevoir pour l'instant."));
    /// <summary>Entre deux écritures d'une même case par un automatisme.</summary>
    private static readonly TimeSpan MachineRest = TimeSpan.FromMinutes(1);
    private static readonly Error TooSoon = new(ErrorKind.Conflict, T("Un automatisme a déjà réglé cette machine il y a moins d'une minute."));
    internal static readonly Error Untimed = Error.Invalid(T("Cette commande ne se donne pas pour une durée."));
    internal static readonly Error Unknown = Error.Invalid(T("La carte n'annonce pas la valeur actuelle de ce réglage : Kiwibi ne saurait pas la remettre."));

    public async Task<Result<DeviceCommandView>> HandleAsync(SendDeviceCommand command, CancellationToken stop)
    {
        // Éteindre une carte demande ensuite de la rebrancher : pas pendant une assistance.
        if (current.Assistance is not null && command.Type == Order.Shutdown) return Error.Forbidden;
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop);
        if (device is null) return Error.NotFound;
        var read = DeviceOrders.Read(device, await catalogs.GetAsync(Language.Current, stop), command.Type, command.Data);
        if (read.Error is { } refusal) return refusal;
        var (kind, data) = read.Value;
        TimeZoneInfo? zone = null;
        if (command.Minutes is { } minutes)
        {
            if (Timed.Check(minutes) is { } wrong) return Error.Invalid(wrong);
            if (!Timed.Fits(kind) || !DeviceOrders.CanPrepare(kind)) return Untimed;
            if (command.TimeZone is not { Length: > 0 and <= 64 } name || !TimeZoneInfo.TryFindSystemTimeZoneById(name, out zone))
                return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        }
        // Une permission retirée depuis arrête ce qui était prévu ; la fin d'une durée, elle, remet tout en ordre.
        if (kind.Manual && command is { Scheduled: true, Ending: false }) return DeviceOrders.ByHand;
        if (await db.Machines.AnyAsync(m => m.DeviceId == device.Id, stop))
        {
            // Une machine ne se commande pas à la place du client.
            if (current.Assistance is not null) return Error.Forbidden;
            // Beaucoup gardent leurs réglages dans une mémoire qui s'use : un automatisme qui s'emballe ne doit pas l'épuiser.
            var since = clock.GetUtcNow() - MachineRest;
            if (command is { Scheduled: true, Ending: false } && await db.Commands.AnyAsync(c => c.DeviceId == device.Id && c.Type == kind.Code && c.Scheduled && c.CreatedAt > since, stop)) return TooSoon;
        }
        // Personne n'attend devant un écran qu'une carte revienne : mieux vaut le dire tout de suite.
        if (!device.Online) return Offline;

        // Une nouvelle commande sur ce réglage remplace la fin prévue ; une nouvelle durée garde la valeur du tout début.
        var ends = await DeviceOrders.EndsAsync(db, device.Id, kind.Code, data, stop);
        Dictionary<string, string>? before = null;
        if (command.Minutes is not null)
        {
            var current = DeviceOrders.CurrentOf(device, kind, data);
            before = ends.FirstOrDefault()?.Data ?? Timed.Before(kind, current);
            if (before is null) return Unknown;
            if (ends.Count == 0 && Timed.Same(kind, current, data)) return Error.Invalid(T("Ce réglage a déjà cette valeur."));
        }
        db.Schedules.RemoveRange(ends);

        var now = clock.GetUtcNow();
        var order = new DeviceCommand
        {
            DeviceId = device.Id, Type = kind.Code, Data = data, Minutes = command.Minutes, Ending = command.Ending,
            CreatedBy = current.UserId, CreatedAt = now, Scheduled = command.Scheduled,
            // Prévu à une heure, il n'attend pas le retour de la carte bien après.
            ExpiresAt = now + (command.Scheduled && kind.Lifetime > ScheduleRunner.Patience ? ScheduleRunner.Patience : kind.Lifetime),
        };
        db.Commands.Add(order);
        if (before is not null) db.Schedules.Add(DeviceOrders.EndOf(order, before, now.AddMinutes(command.Minutes!.Value), zone!));
        await db.SaveChangesAsync(stop);
        // Si l'appareil disparaît à cet instant, l'ordre attend son retour, jusqu'à son expiration.
        await sender.SendAsync(order, stop);
        return await db.Commands.Where(c => c.Id == order.Id).Select(DeviceCommandView.Of(db)).SingleAsync(stop);
    }
}
