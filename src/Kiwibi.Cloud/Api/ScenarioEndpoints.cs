using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Pauses;
using Kiwibi.Application.Scenarios;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Modes;

namespace Kiwibi.Cloud.Api;

public sealed record ScenarioRequest(
    string? Name, string? DeviceId, AlertKind Kind, string? Signal, Comparison? Comparison, double? Threshold, int Minutes,
    ScenarioHours? Only, ScenarioStep[]? Steps, ScenarioReturn? After, bool Enabled,
    string? State = null, string? Element = null, ScenarioCondition[]? Conditions = null, Guid? PlaceId = null, HouseMode[]? Modes = null)
{
    public SaveScenario For(Guid? id) =>
        new(id, Name, DeviceId, Kind, Signal, Comparison, Threshold, Minutes, Only, Steps, After, Enabled, State, Element, Conditions, PlaceId, Modes);
}

public sealed record PauseRequest(Guid? PlaceId, DateTimeOffset? Until);

/// <summary>Ce que Kiwibi fait de lui-même : les scénarios, et tout ce qui est programmé.</summary>
public static class ScenarioEndpoints
{
    public static void MapScenarios(this IEndpointRouteBuilder api)
    {
        api.MapGet("/automations", (IQueryHandler<GetAutomations, AutomationsView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetAutomations(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapGet("/pauses", (IQueryHandler<ListPauses, List<PauseView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListPauses(), stop)).ForAssistance(AssistanceUse.Read);
        api.MapPut("/pauses", async (PauseRequest r, ICommandHandler<PauseAutomations, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PauseAutomations(r.PlaceId, r.Until), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Automatismes mis en pause ou repris");
        api.MapPost("/scenarios", async (ScenarioRequest r, ICommandHandler<SaveScenario, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.For(null), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Scénario ajouté");
        // Rien n'est envoyé ni écrit : une assistance en lecture seule peut essayer aussi.
        api.MapPost("/scenarios/try", async (ScenarioRequest r, ICommandHandler<TryScenario, ScenarioTrial> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new TryScenario(r.For(null)), stop)).ToHttp()).ForAssistance(AssistanceUse.Read);
        api.MapPost("/scenarios/runs/{id:guid}/stop", async (Guid id, ICommandHandler<StopScenarioRun, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StopScenarioRun(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Attente d'un scénario arrêtée");
        api.MapPut("/scenarios/{id:guid}", async (
            Guid id, ScenarioRequest r, ICommandHandler<SaveScenario, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r.For(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Scénario modifié");
        api.MapPut("/scenarios/{id:guid}/enabled", async (
            Guid id, EnableRequest r, ICommandHandler<EnableScenario, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new EnableScenario(id, r.Enabled), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Scénario activé ou suspendu");
        api.MapDelete("/scenarios/{id:guid}", async (Guid id, ICommandHandler<DeleteScenario, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteScenario(id), stop)).ToHttp()).ForAssistance(AssistanceUse.Change, "Scénario mis à la corbeille");
        api.MapGet("/scenarios/{id:guid}/runs", (
            Guid id, int? page, IQueryHandler<ListScenarioRuns, Page<ScenarioRunView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListScenarioRuns(id, page ?? 1), stop)).ForAssistance(AssistanceUse.Read);
    }
}
