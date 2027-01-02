using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Sensors;
using Kiwibi.Application.Trash;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Modbus;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Machines;

/// <param name="BoxName">Null : son boîtier n'existe plus, ou n'est pas dans un lieu que gère la personne.</param>
/// <param name="BoxWrites">Le boîtier peut écrire dans ses machines.</param>
public sealed record MachineView(string Id, string? BoxId, string? BoxName, bool BoxOnline, bool BoxWrites, MachineSheet Sheet);

/// <summary>La description d'une machine. Null : ce n'en est pas une, ou la personne ne la gère pas.</summary>
public sealed record GetMachine(string Id);

public sealed class GetMachineHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetMachine, MachineView?>
{
    public async Task<MachineView?> HandleAsync(GetMachine query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || await db.Machines.AsNoTracking().SingleOrDefaultAsync(m => m.DeviceId == query.Id, stop) is not { } machine) return null;
        var box = await db.Devices.Where(d => d.Id == machine.BoxId).Select(d => new { d.Name, d.Online, d.State }).SingleOrDefaultAsync(stop);
        return new MachineView(machine.DeviceId, machine.BoxId, box?.Name, box?.Online == true, box is not null && MachineBoxes.Writes(box.State), machine.Sheet);
    }
}

/// <summary>Vérifie la description d'une machine, et la confie à un boîtier.</summary>
public sealed class MachineKeeper(MachineBoxes boxes, MachineQuestions questions, CatalogCache catalogs)
{
    internal static readonly Error NoAddress = new(ErrorKind.Conflict, T("L'adresse à donner aux appareils n'est pas réglée sur ce serveur."));

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public async Task<(MachineSheet? Sheet, Error? Error)> CheckAsync(MachineSheet? given, MachineSheet? before, CancellationToken stop)
    {
        var (sheet, error) = MachineSheet.Check(given, before, PreviewSensorRuleHandler.Common(await catalogs.GetAsync(stop)));
        return (sheet, error is null ? null : Error.Invalid(error));
    }

    /// <param name="code">Son code de connexion, si le boîtier ne l'a pas déjà.</param>
    public async Task<Error?> KeepAsync(string? boxId, string machine, MachineSheet sheet, string? code, CancellationToken stop)
    {
        var found = await boxes.FindAsync(boxId, sheet.Line, stop);
        if (found.Value is not { } box) return found.Error;
        var data = new Dictionary<string, string> { [MachineTalk.Device] = machine, [MachineTalk.Sheet] = MachineTalk.WriteJson(sheet) };
        if (code is not null) data[MachineTalk.Code] = code;
        return await questions.AskAsync(box, MachineTalk.Keep, data, Patience, stop) switch
        {
            null => MachineBoxes.Quiet,
            { Ok: true } => null,
            _ => new Error(ErrorKind.Conflict, T("Le boîtier a refusé cette machine : son programme est peut-être trop ancien.")),
        };
    }
}

[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record CreateMachine(string? BoxId, string? Name, Guid PlaceId, MachineSheet? Sheet);

/// <param name="Id">L'appareil qu'elle est devenue.</param>
public sealed record MachineCreatedView(string Id);

public sealed class CreateMachineHandler(KiwibiDbContext db, MachineKeeper keeper, MachineBoxes boxes, ICommandHandler<CreateDevice, DeviceKeyView> devices, TrashBin bin)
    : ICommandHandler<CreateMachine, MachineCreatedView>
{
    /// <summary>Elles partagent les fils et la mémoire d'un petit ordinateur.</summary>
    public const int MaxPerBox = 50;

    public async Task<Result<MachineCreatedView>> HandleAsync(CreateMachine command, CancellationToken stop)
    {
        // On ne commande qu'une machine déjà lue, et après l'avoir permis : voir AllowMachineControls.
        var (sheet, error) = await keeper.CheckAsync(command.Sheet is { } given ? given with { Controls = null, Commanded = false } : null, null, stop);
        if (sheet is null) return error!;
        // Avant de créer quoi que ce soit : un boîtier absent ne la recevrait pas.
        if ((await boxes.FindAsync(command.BoxId, sheet.Line, stop)).Error is { } absent) return absent;
        if (await db.Machines.IgnoreQueryFilters().CountAsync(m => m.BoxId == command.BoxId, stop) >= MaxPerBox)
            return new Error(ErrorKind.Conflict, T($"{MaxPerBox} machines au plus par boîtier."));

        var created = await devices.HandleAsync(new CreateDevice(command.Name, command.PlaceId, null, null), stop);
        if (created.Value is not { } access) return created.Error!;
        try
        {
            if (access.Connection is null) error = MachineKeeper.NoAddress;
            else
            {
                db.Machines.Add(new Machine { DeviceId = access.DeviceId, BoxId = command.BoxId, Sheet = sheet });
                await db.SaveChangesAsync(stop);
                error = await keeper.KeepAsync(command.BoxId, access.DeviceId, sheet, access.Connection, stop);
            }
            if (error is null) return new MachineCreatedView(access.DeviceId);
        }
        catch
        {
            await UndoAsync(access.DeviceId);
            throw;
        }
        await UndoAsync(access.DeviceId);
        return error;
    }

    /// <summary>Personne ne la lirait : mieux vaut recommencer que garder un appareil qui ne parlera jamais.</summary>
    private Task UndoAsync(string id) => bin.EraseDevicesAsync(db.Devices.Where(d => d.Id == id), CancellationToken.None);
}

[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record UpdateMachine(string Id, MachineSheet? Sheet);

public sealed class UpdateMachineHandler(KiwibiDbContext db, MachineKeeper keeper) : ICommandHandler<UpdateMachine, Done>
{
    public async Task<Result<Done>> HandleAsync(UpdateMachine command, CancellationToken stop)
    {
        if (await db.Machines.SingleOrDefaultAsync(m => m.DeviceId == command.Id, stop) is not { } machine) return Error.NotFound;
        // L'accord ne se donne pas ici : il demande un mot de passe. Sans lui, les commandes restent celles d'avant.
        var given = command.Sheet is null ? null : command.Sheet with
        {
            Commanded = machine.Sheet.Commanded, Controls = machine.Sheet.Commanded ? command.Sheet.Controls : machine.Sheet.Controls,
        };
        var (sheet, error) = await keeper.CheckAsync(given, machine.Sheet, stop);
        if (sheet is null) return error!;
        // Le boîtier d'abord : Kiwibi ne montre jamais une description que personne n'applique.
        if (await keeper.KeepAsync(machine.BoxId, machine.DeviceId, sheet, null, stop) is { } refused) return refused;
        machine.Sheet = sheet;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Permet de commander cette machine, ou l'interdit de nouveau. Ses commandes décrites sont gardées.</summary>
/// <param name="Password">Redemandé pour permettre ; interdire ne doit jamais attendre.</param>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record AllowMachineControls(string Id, bool Allowed, string? Password);

public sealed class AllowMachineControlsHandler(KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, MachineKeeper keeper, IAccountNotifier notifier)
    : ICommandHandler<AllowMachineControls, Done>
{
    public async Task<Result<Done>> HandleAsync(AllowMachineControls command, CancellationToken stop)
    {
        if (await db.Machines.SingleOrDefaultAsync(m => m.DeviceId == command.Id, stop) is not { } machine) return Error.NotFound;
        if (machine.Sheet.Commanded == command.Allowed) return new Done();
        if (command.Allowed)
        {
            var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
            if (await Passwords.CheckAsync(users, user, command.Password) is { } wrong) return wrong;
            var box = await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == machine.BoxId, stop);
            if (box is null || !MachineBoxes.Writes(box.State)) return new Error(ErrorKind.Conflict, T("Son boîtier n'a pas le droit d'écrire : cela se règle sur place."));
        }
        var sheet = machine.Sheet with { Commanded = command.Allowed };
        var refused = await keeper.KeepAsync(machine.BoxId, machine.DeviceId, sheet, null, stop);
        // Interdire vaut même sans le boîtier : Kiwibi n'enverra plus rien, et il l'apprendra à la prochaine description.
        if (refused is not null && command.Allowed) return refused;
        machine.Sheet = sheet;
        var device = await db.Devices.SingleAsync(d => d.Id == machine.DeviceId, stop);
        if (!command.Allowed && device.Contract is { } contract) device.Contract = contract with { Orders = [] };
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}

/// <summary>Confie la machine à un autre boîtier, ou de nouveau au sien s'il l'a oubliée, avec une nouvelle clé. Son passé reste.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record MoveMachine(string Id, string? BoxId, string? Line);

public sealed class MoveMachineHandler(KiwibiDbContext db, MachineKeeper keeper, MachineBoxes boxes, MachineQuestions questions, IDeviceConnections connections, ICommandHandler<RenewDeviceKey, DeviceKeyView> keys)
    : ICommandHandler<MoveMachine, Done>
{
    public async Task<Result<Done>> HandleAsync(MoveMachine command, CancellationToken stop)
    {
        if (await db.Machines.SingleOrDefaultAsync(m => m.DeviceId == command.Id, stop) is not { } machine) return Error.NotFound;
        var found = await boxes.FindAsync(command.BoxId, command.Line, stop);
        if (found.Value is not { } box) return found.Error!;
        var key = DeviceKey.New();
        if (connections.CodeFor(machine.DeviceId, key) is not { } code) return MachineKeeper.NoAddress;
        var (before, sheet) = (machine.BoxId, machine.Sheet with { Line = command.Line! });
        var error = await keeper.KeepAsync(box.Id, machine.DeviceId, sheet, code, stop);
        try
        {
            // La clé ne change qu'une fois la machine acceptée : d'ici là, l'ancien boîtier continue de la lire.
            // Après, on va au bout, même si la personne a fermé la page.
            if (error is null) error = (await keys.HandleAsync(new RenewDeviceKey(machine.DeviceId) { Given = key }, CancellationToken.None)).Error;
        }
        catch
        {
            await LeaveAsync(box);
            throw;
        }
        if (error is not null)
        {
            // Sa réponse s'est peut-être perdue en route : il garderait une machine qui n'est pas la sienne.
            await LeaveAsync(box);
            return error;
        }
        (machine.BoxId, machine.Sheet) = (box.Id, sheet);
        await db.SaveChangesAsync(CancellationToken.None);
        // L'ancien a perdu sa clé : ce message lui évite seulement de la lire pour rien.
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == before && d.Online, CancellationToken.None) is { } old && old.Id != box.Id)
            await questions.ForgetAsync(old, machine.DeviceId, CancellationToken.None);
        return new Done();

        Task LeaveAsync(Device asked) => asked.Id == before ? Task.CompletedTask : questions.ForgetAsync(asked, machine.DeviceId, CancellationToken.None);
    }
}
