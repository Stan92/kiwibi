using Kiwibi.Application;
using Kiwibi.Application.Sensors;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Cloud.Api;

public sealed record SensorRequest(string? Name, Guid PlaceId);
public sealed record SensorSuspendRequest(bool Suspended);
public sealed record SensorCommandsRequest(bool Allowed);
public sealed record SensorExampleRequest(string? Topic, string? Text);
public sealed record SensorRuleRequest(string? Model, List<ValueRule>? Values, bool Twins = false);
public sealed record SensorGroupRequest(List<string>? Ids);
public sealed record SensorGroupRuleRequest(List<string>? Ids, string? Model, List<ValueRule>? Values);
public sealed record SensorGroupSaveRequest(string? Model, List<ValueRule>? Values, List<GroupChoice>? Sensors);
public sealed record RelayModelRequest(string? Name, bool Auto);
public sealed record SensorSilenceRequest(int? Minutes);
public sealed record ZigbeeAddRequest(List<ZigbeeChoice>? Devices);

/// <summary>Les capteurs du commerce, leur accès et le sens de leurs messages : jamais pendant une assistance (aucune adresse n'est marquée pour elle).</summary>
public static class SensorEndpoints
{
    public static void MapSensors(this IEndpointRouteBuilder api)
    {
        api.MapGet("/sensors", async (IQueryHandler<ListSensors, SensorDeskView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListSensors(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapGet("/sensors/groups", async (IQueryHandler<ListSensorGroups, SensorGroupsView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListSensorGroups(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/sensors/groups/values", async (SensorGroupRequest r, IQueryHandler<GetGroupValues, GroupValuesView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetGroupValues(r.Ids), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPost("/sensors/groups/preview", async (SensorGroupRuleRequest r, IQueryHandler<PreviewGroup, GroupPreviewView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new PreviewGroup(r.Ids, r.Model, r.Values), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPost("/sensors/groups", async (SensorGroupSaveRequest r, ICommandHandler<QualifyGroup, GroupDoneView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new QualifyGroup(r.Model, r.Values, r.Sensors), stop)).ToHttp());
        api.MapPost("/sensors/{id}/accept", async (string id, ICommandHandler<AcceptSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AcceptSensor(id), stop)).ToHttp());
        api.MapGet("/relays/{id}/models", async (string id, IQueryHandler<ListRelayModels, List<RelayModelView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListRelayModels(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPut("/relays/{id}/models", async (string id, RelayModelRequest r, ICommandHandler<SetAutoModel, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetAutoModel(id, r.Name, r.Auto), stop)).ToHttp());
        api.MapGet("/homes", async (IQueryHandler<ListHomes, List<HomeView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListHomes(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/homes", async (SensorRequest r, ICommandHandler<CreateHome, SensorAccessView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateHome(r.Name, r.PlaceId), stop)).ToHttp());
        api.MapPost("/relays", async (SensorRequest r, ICommandHandler<CreateRelay, SensorAccessView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateRelay(r.Name, r.PlaceId), stop)).ToHttp());
        api.MapPost("/homes/{id}/devices", async (string id, ZigbeeAddRequest r, ICommandHandler<AddZigbeeDevices, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AddZigbeeDevices(id, r.Devices), stop)).ToHttp());
        api.MapGet("/sensors/{id}", async (string id, IQueryHandler<GetSensor, SensorView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetSensor(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/sensors/{id}/values", async (string id, IQueryHandler<GetSensorValues, SensorValuesView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetSensorValues(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPost("/sensors/{id}/preview", async (string id, SensorRuleRequest r, IQueryHandler<PreviewSensorRule, SensorPreviewView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new PreviewSensorRule(id, r.Model, r.Values), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPut("/sensors/{id}/rule", async (string id, SensorRuleRequest r, ICommandHandler<QualifySensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new QualifySensor(id, r.Model, r.Values, r.Twins), stop)).ToHttp());
        api.MapPut("/sensors/{id}/silence", async (string id, SensorSilenceRequest r, ICommandHandler<SetSensorSilence, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetSensorSilence(id, r.Minutes), stop)).ToHttp());
        api.MapPost("/sensors", async (SensorRequest r, ICommandHandler<CreateSensor, SensorAccessView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateSensor(r.Name, r.PlaceId), stop)).ToHttp());
        api.MapPut("/sensors/{id}", async (string id, SensorRequest r, ICommandHandler<UpdateSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateSensor(id, r.Name, r.PlaceId), stop)).ToHttp());
        api.MapDelete("/sensors/{id}", async (string id, ICommandHandler<DeleteSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteSensor(id), stop)).ToHttp());
        api.MapPost("/sensors/{id}/password", async (string id, ICommandHandler<RenewSensorPassword, SensorAccessView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenewSensorPassword(id), stop)).ToHttp());
        api.MapPost("/sensors/{id}/key", async (string id, ICommandHandler<NewSensorKey, SensorKeyView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new NewSensorKey(id), stop)).ToHttp());
        api.MapDelete("/sensors/{id}/key", async (string id, ICommandHandler<RemoveSensorKey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveSensorKey(id), stop)).ToHttp());
        api.MapPost("/sensors/{id}/suspend", async (string id, SensorSuspendRequest r, ICommandHandler<SuspendSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SuspendSensor(id, r.Suspended), stop)).ToHttp());
        api.MapGet("/sensors/{id}/messages", async (string id, int? page, IQueryHandler<ListSensorMessages, Page<SensorMessageView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListSensorMessages(id, page ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPut("/sensors/{id}/commands", async (string id, SensorCommandsRequest r, ICommandHandler<AllowSensorCommands, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AllowSensorCommands(id, r.Allowed), stop)).ToHttp());
        api.MapPost("/sensors/{id}/examples", async (string id, SensorExampleRequest r, ICommandHandler<PasteSensorMessage, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PasteSensorMessage(id, r.Topic, r.Text), stop)).ToHttp());
    }
}
