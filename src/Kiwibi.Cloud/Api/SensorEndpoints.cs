using Kiwibi.Application;
using Kiwibi.Application.Sensors;

namespace Kiwibi.Cloud.Api;

public sealed record SensorRequest(string? Name, Guid PlaceId);
public sealed record SensorSuspendRequest(bool Suspended);
public sealed record SensorExampleRequest(string? Topic, string? Text);

/// <summary>Les capteurs du commerce pas encore qualifiés : jamais pendant une assistance (aucune adresse n'est marquée pour elle).</summary>
public static class SensorEndpoints
{
    public static void MapSensors(this IEndpointRouteBuilder api)
    {
        api.MapGet("/sensors", async (IQueryHandler<ListSensors, SensorDeskView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListSensors(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/sensors", async (SensorRequest r, ICommandHandler<CreateSensor, SensorAccessView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateSensor(r.Name, r.PlaceId), stop)).ToHttp());
        api.MapPut("/sensors/{id}", async (string id, SensorRequest r, ICommandHandler<UpdateSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateSensor(id, r.Name, r.PlaceId), stop)).ToHttp());
        api.MapDelete("/sensors/{id}", async (string id, ICommandHandler<DeleteSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteSensor(id), stop)).ToHttp());
        api.MapPost("/sensors/{id}/password", async (string id, ICommandHandler<RenewSensorPassword, SensorAccessView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenewSensorPassword(id), stop)).ToHttp());
        api.MapPost("/sensors/{id}/suspend", async (string id, SensorSuspendRequest r, ICommandHandler<SuspendSensor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SuspendSensor(id, r.Suspended), stop)).ToHttp());
        api.MapGet("/sensors/{id}/messages", async (string id, int? page, IQueryHandler<ListSensorMessages, Page<SensorMessageView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListSensorMessages(id, page ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapPost("/sensors/{id}/examples", async (string id, SensorExampleRequest r, ICommandHandler<PasteSensorMessage, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PasteSensorMessage(id, r.Topic, r.Text), stop)).ToHttp());
    }
}
