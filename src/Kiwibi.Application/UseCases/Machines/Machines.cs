using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Sensors;
using Kiwibi.Application.Trash;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Modbus;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Machines;

/// <param name="BoxName">Null : son boîtier n'existe plus, ou n'est pas dans un lieu que gère la personne.</param>
public sealed record MachineView(string Id, string? BoxId, string? BoxName, bool BoxOnline, MachineSheet Sheet);

/// <summary>La description d'une machine. Null : ce n'en est pas une, ou la personne ne la gère pas.</summary>
public sealed record GetMachine(string Id);

public sealed class GetMachineHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetMachine, MachineView?>
{
    public async Task<MachineView?> HandleAsync(GetMachine query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || await db.Machines.AsNoTracking().SingleOrDefaultAsync(m => m.DeviceId == query.Id, stop) is not { } machine) return null;
        var box = await db.Devices.Where(d => d.Id == machine.BoxId).Select(d => new { d.Name, d.Online }).SingleOrDefaultAsync(stop);
        return new MachineView(machine.DeviceId, machine.BoxId, box?.Name, box?.Online == true, machine.Sheet);
    }
}

/// <summary>Vérifie la description d'une machine, et la confie à un boîtier.</summary>
public sealed class MachineKeeper(MachineBoxes boxes, MachineQuestions questions, CatalogCache catalogs)
{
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
        var (sheet, error) = await keeper.CheckAsync(command.Sheet, null, stop);
        if (sheet is null) return error!;
        // Avant de créer quoi que ce soit : un boîtier absent ne la recevrait pas.
        if ((await boxes.FindAsync(command.BoxId, sheet.Line, stop)).Error is { } absent) return absent;
        if (await db.Machines.IgnoreQueryFilters().CountAsync(m => m.BoxId == command.BoxId, stop) >= MaxPerBox)
            return new Error(ErrorKind.Conflict, T($"{MaxPerBox} machines au plus par boîtier."));

        var created = await devices.HandleAsync(new CreateDevice(command.Name, command.PlaceId, null, null), stop);
        if (created.Value is not { } access) return created.Error!;
        try
        {
            if (access.Connection is null) error = new Error(ErrorKind.Conflict, T("L'adresse à donner aux appareils n'est pas réglée sur ce serveur."));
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
        var (sheet, error) = await keeper.CheckAsync(command.Sheet, machine.Sheet, stop);
        if (sheet is null) return error!;
        // Le boîtier d'abord : Kiwibi ne montre jamais une description que personne n'applique.
        if (await keeper.KeepAsync(machine.BoxId, machine.DeviceId, sheet, null, stop) is { } refused) return refused;
        machine.Sheet = sheet;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Confie la machine à un autre boîtier, ou de nouveau au sien s'il l'a oubliée, avec une nouvelle clé. Son passé reste.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record MoveMachine(string Id, string? BoxId, string? Line);

public sealed class MoveMachineHandler(KiwibiDbContext db, MachineKeeper keeper, MachineBoxes boxes, MachineQuestions questions, ICommandHandler<RenewDeviceKey, DeviceKeyView> keys)
    : ICommandHandler<MoveMachine, Done>
{
    public async Task<Result<Done>> HandleAsync(MoveMachine command, CancellationToken stop)
    {
        if (await db.Machines.SingleOrDefaultAsync(m => m.DeviceId == command.Id, stop) is not { } machine) return Error.NotFound;
        if ((await boxes.FindAsync(command.BoxId, command.Line, stop)).Error is { } absent) return absent;
        var renewed = await keys.HandleAsync(new RenewDeviceKey(command.Id) { ForMachine = true }, stop);
        if (renewed.Value is not { } access) return renewed.Error!;
        var (before, sheet) = (machine.BoxId, machine.Sheet with { Line = command.Line! });
        if (await keeper.KeepAsync(command.BoxId, machine.DeviceId, sheet, access.Connection, stop) is { } refused) return refused;
        (machine.BoxId, machine.Sheet) = (command.BoxId, sheet);
        await db.SaveChangesAsync(stop);
        // L'ancien a perdu sa clé : ce message lui évite seulement de la lire pour rien.
        if (before != command.BoxId && await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == before && d.Online, stop) is { } old)
            await questions.ForgetAsync(old, machine.DeviceId, stop);
        return new Done();
    }
}
