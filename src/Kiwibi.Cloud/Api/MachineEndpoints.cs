using Kiwibi.Application;
using Kiwibi.Application.Machines;
using Kiwibi.Core.Modbus;

namespace Kiwibi.Cloud.Api;

public sealed record MachineRequest(string? BoxId, string? Name, Guid PlaceId, MachineSheet? Sheet);
public sealed record MachineMoveRequest(string? BoxId, string? Line);
public sealed record MachineControlsRequest(bool Allowed, string? Password);

/// <summary>Les machines Modbus et les boîtiers qui les lisent : jamais pendant une assistance (aucune adresse n'est marquée pour elle).</summary>
public static class MachineEndpoints
{
    public static void MapMachines(this IEndpointRouteBuilder api)
    {
        api.MapGet("/machines/boxes", async (IQueryHandler<ListMachineBoxes, List<MachineBoxView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListMachineBoxes(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/machines/cells", async (ReadMachineCells r, ICommandHandler<ReadMachineCells, MachineCellsView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/machines/guess", async (GuessMachineValue r, ICommandHandler<GuessMachineValue, MachineGuessesView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/machines/try", async (TryMachineValues r, ICommandHandler<TryMachineValues, MachineTrialsView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapGet("/machines/words", () => MachineWordsView.Now);
        api.MapGet("/machines/models", async (string? search, IQueryHandler<SearchMachineModels, ModelsView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new SearchMachineModels(search), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/machines/models", async (OpenMachineModel r, ICommandHandler<OpenMachineModel, MachineModelView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/machines/find", async (FindMachines r, ICommandHandler<FindMachines, FoundMachinesView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapPost("/machines", async (MachineRequest r, ICommandHandler<CreateMachine, MachineCreatedView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateMachine(r.BoxId, r.Name, r.PlaceId, r.Sheet), stop)).ToHttp());
        api.MapGet("/machines/{id}", async (string id, IQueryHandler<GetMachine, MachineView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetMachine(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPut("/machines/{id}", async (string id, MachineSheet r, ICommandHandler<UpdateMachine, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateMachine(id, r), stop)).ToHttp());
        api.MapPut("/machines/{id}/controls", async (string id, MachineControlsRequest r, ICommandHandler<AllowMachineControls, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AllowMachineControls(id, r.Allowed, r.Password), stop)).ToHttp());
        api.MapPost("/machines/{id}/move", async (string id, MachineMoveRequest r, ICommandHandler<MoveMachine, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new MoveMachine(id, r.BoxId, r.Line), stop)).ToHttp());
    }
}
