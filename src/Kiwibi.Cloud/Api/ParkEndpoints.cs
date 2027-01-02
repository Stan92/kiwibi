using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Dashboard;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Faults;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Moments;
using Kiwibi.Application.Readings;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Schedules;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Faults;
using Kiwibi.Core.Sky;

namespace Kiwibi.Cloud.Api;

public sealed record PlaceRequest(string? Name, Position? Position);
public sealed record RoomRequest(Guid PlaceId, string? Name, string? Icon = null);
/// <param name="RoomId">Null : ce qui n'a pas de pièce dans ce lieu.</param>
public sealed record LightsOutRequest(Guid PlaceId, Guid? RoomId = null);
/// <param name="Element">Un objet derrière la carte ; null : l'appareil lui-même.</param>
public sealed record InRoomRequest(Guid? RoomId, string? Element = null);
public sealed record ElementSwapRequest(string? New);
public sealed record AiViewRequest(DateTimeOffset? ContractAt, bool About, string[]? Closed, Dictionary<string, string?>? Texts = null);
/// <param name="RoomId">À la création seulement : ensuite, « /room » le range.</param>
public sealed record DeviceRequest(string? Name, Guid PlaceId, Position? Position, string? Category = null, bool? ForAssistant = null, Guid? RoomId = null);
/// <param name="Minutes">Pour une durée ; la fin est dite à l'heure de <paramref name="TimeZone"/>.</param>
public sealed record CommandRequest(string? Type, Dictionary<string, string>? Data, int? Minutes = null, string? TimeZone = null);

/// <summary>Les lieux et leurs appareils.</summary>
public static class ParkEndpoints
{
    public static void MapPlaces(this IEndpointRouteBuilder api)
    {
        api.MapGet("/places", (IQueryHandler<ListPlaces, List<PlaceSummaryView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListPlaces(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/places/{id:guid}/sun", async (
            Guid id, string? zone, int? days, IQueryHandler<GetSun, List<SunDay>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetSun(id, zone, days ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound()).ForAssistance(AssistanceUse.Read);
        api.MapPost("/places", async (
            PlaceRequest r, ICommandHandler<CreatePlace, PlaceView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreatePlace(r.Name, r.Position), stop)).ToHttp());
        api.MapPut("/places/{id:guid}", async (
            Guid id, PlaceRequest r, ICommandHandler<UpdatePlace, PlaceView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdatePlace(id, r.Name, r.Position), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Lieu modifié");
        api.MapDelete("/places/{id:guid}", async (
            Guid id, ICommandHandler<DeletePlace, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeletePlace(id), stop)).ToHttp());

        api.MapGet("/rooms", (IQueryHandler<ListRooms, List<RoomView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListRooms(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/rooms/things", (IQueryHandler<ListThings, List<ThingView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListThings(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/rooms/lights", (IQueryHandler<ListRoomLights, List<RoomLightView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListRoomLights(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/rooms", async (RoomRequest r, ICommandHandler<CreateRoom, RoomView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateRoom(r.PlaceId, r.Name, r.Icon), stop)).ToHttp());
        api.MapPut("/rooms/{id:guid}", async (Guid id, RoomRequest r, ICommandHandler<UpdateRoom, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateRoom(id, r.Name, r.Icon), stop)).ToHttp());
        api.MapDelete("/rooms/{id:guid}", async (Guid id, ICommandHandler<DeleteRoom, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteRoom(id), stop)).ToHttp());
    }

    public static void MapDevices(this IEndpointRouteBuilder api)
    {
        api.MapGet("/catalog", (IQueryHandler<GetCatalog, CatalogView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetCatalog(), stop)).ForAssistance(AssistanceUse.Read).ForWall();

        api.MapGet("/devices/reports", (IQueryHandler<GetDeviceReports, Dictionary<string, DeviceReports>> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetDeviceReports(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/devices", (
            IQueryHandler<ListDevices, DeviceListView> handler, CancellationToken stop,
            Guid? place = null, string? search = null, bool? online = null, int page = 1, Guid? room = null) =>
            handler.HandleAsync(new ListDevices(place, search, online, page, room), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/devices/{id}", async (
            string id, IQueryHandler<GetDevice, DeviceView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetDevice(id), stop) is { } device ? Results.Ok(device) : Results.NotFound()).ForAssistance(AssistanceUse.Read);
        api.MapGet("/devices/{id}/offline", async (
            string id, IQueryHandler<DiagnoseDevice, OfflineView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new DiagnoseDevice(id), stop) is { } found ? Results.Ok(found) : Results.NoContent()).ForAssistance(AssistanceUse.Read);
        api.MapPost("/devices", async (
            DeviceRequest r, ICommandHandler<CreateDevice, DeviceKeyView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CreateDevice(r.Name, r.PlaceId, r.Position, r.Category, r.ForAssistant ?? true, r.RoomId), stop)).ToHttp());
        api.MapPut("/devices/{id}", async (
            string id, DeviceRequest r, ICommandHandler<UpdateDevice, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateDevice(id, r.Name, r.PlaceId, r.Position, r.Category, r.ForAssistant), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Appareil modifié");
        api.MapPut("/devices/{id}/room", async (
            string id, InRoomRequest r, ICommandHandler<PutInRoom, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PutInRoom(id, r.Element, r.RoomId), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Appareil rangé dans une pièce");
        api.MapPost("/dashboard/lights-out", async (
            LightsOutRequest r, ICommandHandler<TurnLightsOut, LightsOutView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new TurnLightsOut(r.PlaceId, r.RoomId), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Lumières d'une pièce éteintes");
        api.MapGet("/commands", (Guid[] id, IQueryHandler<ListCommandStates, List<CommandStateView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListCommandStates(id), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/devices/{id}/expected-offline", async (
            string id, ICommandHandler<ExpectOffline, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ExpectOffline(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Appareil éteint exprès");
        api.MapPut("/devices/{id}/ai", async (
            string id, AiViewRequest r, ICommandHandler<SetAiView, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetAiView(id, r.ContractAt, r.About, r.Closed, r.Texts), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Description pour l'assistant modifiée");
        api.MapDelete("/devices/{id}", async (
            string id, ICommandHandler<DeleteDevice, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteDevice(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Appareil mis à la corbeille");
        api.MapPost("/devices/{id}/unlink", async (
            string id, ConfirmRequest r, ICommandHandler<UnlinkDevice, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UnlinkDevice(id, r.Password), stop)).ToHttp());
        api.MapPost("/devices/{id}/key", async (
            string id, ICommandHandler<RenewDeviceKey, DeviceKeyView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenewDeviceKey(id), stop)).ToHttp());
        api.MapGet("/devices/{id}/replacement", async (
            string id, IQueryHandler<GetCardSwap, CardSwapView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetCardSwap(id), stop) is { } swap ? Results.Ok(swap) : Results.NotFound()).ForAssistance(AssistanceUse.Read);
        api.MapPost("/devices/{id}/replacement", async (
            string id, ICommandHandler<RenewDeviceKey, DeviceKeyView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenewDeviceKey(id, NewCard: true), stop)).ToHttp());
        api.MapPost("/devices/{id}/replacement/settings", async (
            string id, ICommandHandler<RestoreSettings, List<SceneLine>> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RestoreSettings(id), stop)).ToHttp());
        api.MapDelete("/devices/{id}/replacement", async (
            string id, ICommandHandler<CloseCardSwap, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CloseCardSwap(id), stop)).ToHttp());

        api.MapGet("/devices/{id}/elements/{element}/replacement", async (
            string id, string element, IQueryHandler<GetElementSwap, ElementSwapView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetElementSwap(id, element), stop) is { } swap ? Results.Ok(swap) : Results.NotFound());
        api.MapPost("/devices/{id}/elements/{element}/replacement", async (
            string id, string element, ElementSwapRequest r, ICommandHandler<SwapElement, ElementSwapped> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SwapElement(id, element, r.New), stop)).ToHttp());

        api.MapGet("/devices/{id}/measurements", async (
            string id, string metric, int hours,
            IQueryHandler<GetMeasurements, List<MeasurePoint>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetMeasurements(id, metric, hours), stop) is { } points
                ? Results.Ok(points) : Results.Problem(T("Durée inconnue.").ToString(), statusCode: 400)).ForAssistance(AssistanceUse.Read);

        api.MapGet("/devices/{id}/gaps", async (string id, string metric, int hours, IQueryHandler<GetGaps, GapsView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetGaps(id, metric, hours), stop) is { } gaps ? Results.Ok(gaps) : Results.NotFound()).ForAssistance(AssistanceUse.Read);

        api.MapPost("/measurements/export", async (ExportMeasures r, ICommandHandler<ExportMeasures, MeasureFile> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(r, stop);
            return result.Value is { } file ? Results.Stream(output => file.WriteAsync(output, stop), file.ContentType, file.Name) : result.ToHttp();
        });

        api.MapGet("/devices/{id}/usual", (string id, string metric, IQueryHandler<GetUsualRanges, List<UsualRangeView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetUsualRanges(id, metric), stop)).ForAssistance(AssistanceUse.Read);

        api.MapGet("/devices/{id}/battery", async (string id, IQueryHandler<GetBattery, BatteryView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetBattery(id), stop) is { } battery ? Results.Ok(battery) : Results.NoContent()).ForAssistance(AssistanceUse.Read);

        api.MapGet("/dashboard", (IQueryHandler<GetDashboard, DashboardView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetDashboard(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/unusual/{id:guid}/normal", async (Guid id, ICommandHandler<AcceptUnusual, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AcceptUnusual(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Mesure inhabituelle dite normale");
        // Ce que la personne a manqué, et ses visites : à elle seule, jamais à un collaborateur en assistance.
        api.MapGet("/me/absence", async (IQueryHandler<GetAbsence, AbsenceView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAbsence(), stop) is { } absence ? Results.Ok(absence) : Results.NoContent());
        api.MapDelete("/me/absence", async (ICommandHandler<DismissAbsence, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DismissAbsence(), stop)).ToHttp());
        api.MapPost("/me/visits", async (ICommandHandler<RecordVisit, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RecordVisit(), stop)).ToHttp());
        api.MapGet("/events", (
            IQueryHandler<ListEvents, Page<EventView>> handler, CancellationToken stop,
            string? device = null, int page = 1, int size = Paging.Size,
            string? kind = null, DateTimeOffset? from = null, DateTimeOffset? to = null) =>
            handler.HandleAsync(new ListEvents(device, false, page, size, kind, new Period(from, to)), stop)).ForAssistance(AssistanceUse.Read);

        api.MapGet("/faults", (
            IQueryHandler<GetFaults, FaultsView> handler, CancellationToken stop, string? device = null, Guid? place = null, string? kind = null,
            DateTimeOffset? from = null, DateTimeOffset? to = null, int page = 1, int size = Paging.Size) =>
            handler.HandleAsync(new GetFaults(new FaultFilter(device, place, Enum.TryParse<FaultKind>(kind, true, out var one) ? one : null, new Period(from?.ToUniversalTime(), to?.ToUniversalTime())), page, size), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/faults/export", async (ExportFaults r, ICommandHandler<ExportFaults, MeasureFile> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(r, stop);
            return result.Value is { } file ? Results.Stream(output => file.WriteAsync(output, stop), file.ContentType, file.Name) : result.ToHttp();
        });

        api.MapGet("/moments", async (
            DateTimeOffset from, DateTimeOffset to, IQueryHandler<GetMoments, MomentsView?> handler, CancellationToken stop,
            Guid? place = null, string? device = null, Guid? room = null) =>
            await handler.HandleAsync(new GetMoments(place, device, room, from, to), stop) is { } day
                ? Results.Ok(day) : Results.NotFound()).ForAssistance(AssistanceUse.Read);
        api.MapGet("/devices/{id}/event-signals", (
            string id, IQueryHandler<ListEventSignals, List<string>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListEventSignals(id), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/devices/{id}/commands", (
            string id, IQueryHandler<ListDeviceCommands, Page<DeviceCommandView>> handler, CancellationToken stop,
            int page = 1, string? type = null, DateTimeOffset? from = null, DateTimeOffset? to = null) =>
            handler.HandleAsync(new ListDeviceCommands(id, page, type, new Period(from, to)), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/devices/{id}/commands", async (
            string id, CommandRequest r, ICommandHandler<SendDeviceCommand, DeviceCommandView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SendDeviceCommand(id, r.Type, r.Data, Minutes: r.Minutes, TimeZone: r.TimeZone), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Commande envoyée");
    }
}
