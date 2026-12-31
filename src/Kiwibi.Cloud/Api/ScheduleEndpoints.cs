using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Schedules;
using Kiwibi.Core.Sky;

namespace Kiwibi.Cloud.Api;

public sealed record ScheduleRequest(
    string? Type, Dictionary<string, string>? Data, string? Date, string? Days, string? Time, string? TimeZone,
    SunEvent? Sun = null, int SunOffset = 0, RoomTarget? Room = null, Guid? Scene = null)
{
    public SaveSchedule For(Guid? id, string? device) => new(id, device, Type, Data, Date, Days, Time, TimeZone, Sun, SunOffset, device is null ? Room : null, device is null ? Scene : null);
}

public sealed record EnableRequest(bool Enabled);
public sealed record ExtendRequest(int Minutes);
public sealed record SkipRequest(DateTimeOffset? At);

/// <summary>Les commandes programmées, d'un appareil, des lumières d'une pièce ou d'une ambiance.</summary>
public static class ScheduleEndpoints
{
    public static void MapSchedules(this IEndpointRouteBuilder api)
    {
        api.MapGet("/devices/{id}/schedules", (string id, IQueryHandler<ListSchedules, List<ScheduleView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListSchedules(id), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/devices/{id}/schedules", async (
            string id, ScheduleRequest r, ICommandHandler<SaveSchedule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.For(null, id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Programmation ajoutée");
        api.MapPost("/schedules", async (ScheduleRequest r, ICommandHandler<SaveSchedule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.For(null, null), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Programmation ajoutée");
        api.MapPut("/schedules/{id:guid}", async (
            Guid id, ScheduleRequest r, ICommandHandler<SaveSchedule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.For(id, null), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Programmation modifiée");
        api.MapPut("/schedules/{id:guid}/enabled", async (
            Guid id, EnableRequest r, ICommandHandler<EnableSchedule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new EnableSchedule(id, r.Enabled), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Programmation activée ou suspendue");
        api.MapGet("/schedules/calendar", async (DateTimeOffset from, DateTimeOffset to, string? device,
            IQueryHandler<GetScheduleCalendar, Result<ScheduleCalendar>> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new GetScheduleCalendar(from, to, device), stop)).ToHttp()).ForAssistance(AssistanceUse.Read);
        api.MapPost("/schedules/{id:guid}/skip", async (
            Guid id, SkipRequest r, ICommandHandler<SkipScheduleOnce, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SkipScheduleOnce(id, r.At), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Fois d'une programmation sautée");
        api.MapPost("/schedules/{id:guid}/extend", async (
            Guid id, ExtendRequest r, ICommandHandler<ExtendTimedCommand, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ExtendTimedCommand(id, r.Minutes), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Commande à durée limitée prolongée");
        api.MapDelete("/schedules/{id:guid}", async (Guid id, ICommandHandler<DeleteSchedule, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteSchedule(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Programmation mise à la corbeille");
    }
}
