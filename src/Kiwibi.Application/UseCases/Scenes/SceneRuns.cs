using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Kiwibi.Core.Catalog;
using System.Text.Json.Serialization;

namespace Kiwibi.Application.Scenes;

/// <summary>Ce qu'il en est d'un appareil, ou d'une ampoule, quand l'ambiance est lancée.</summary>
/// <param name="Commands">Les ordres partis : leur résultat se lit ensuite comme celui de toute commande.</param>
/// <param name="Steps">Les réglages demandés.</param>
/// <param name="Error">Pourquoi rien n'a pu partir. Ni erreur ni commande : c'était déjà ainsi.</param>
/// <param name="Sent">Le réglage de chaque commande partie, dans le même ordre.</param>
public sealed record SceneLine(string Name, ScenarioStep[] Steps, Guid[] Commands, string? Error, [property: JsonIgnore] ScenarioStep[] Sent);

public sealed record SceneRunView(List<SceneLine> Lines, DateTimeOffset? BackUntil);

/// <summary>
/// Lance une ambiance. Toute personne qui voit le lieu le peut, même celle qui ne commande rien d'autre : elle ne choisit
/// aucune valeur, un administrateur les a choisies.
/// </summary>
/// <param name="Scheduled">Elle part d'un automatisme.</param>
[AllowedFor(MemberRole.User)]
public sealed record RunScene(Guid Id, bool Scheduled = false);

/// <summary>Remet ce que le dernier lancement a changé, sauf ce que quelqu'un a touché depuis.</summary>
[AllowedFor(MemberRole.User)]
public sealed record UndoScene(Guid Id);

/// <summary>Envoie des réglages, appareil par appareil. Un appareil absent n'arrête pas les autres.</summary>
/// <remarks>Le gestionnaire est pris sans son contrôle de rôle : l'ambiance est la permission, comme un bouton d'écran mural.</remarks>
public sealed class SceneSender(KiwibiDbContext db, CatalogCache catalogs, SendDeviceCommandHandler send)
{
    /// <summary>Les réglages qui vont ensemble : ceux d'une ampoule, ou d'un appareil.</summary>
    /// <param name="Device">Null : il n'est plus dans ce lieu.</param>
    /// <param name="Missing">Ceux qui n'ont pas déjà la valeur voulue.</param>
    private sealed record Group(string Name, ScenarioStep[] Asked, Device? Device, Element? Element, ScenarioStep[] Missing);

    private async Task<List<Group>> ReadAsync(IEnumerable<ScenarioStep> steps, Catalog catalog, CancellationToken stop)
    {
        var groups = steps.GroupBy(s => (s.DeviceId, Element: SceneSteps.ElementOf(s))).ToList();
        var ids = groups.Select(g => g.Key.DeviceId).ToArray();
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        return groups.ConvertAll(group =>
        {
            ScenarioStep[] asked = [.. group];
            return !devices.TryGetValue(group.Key.DeviceId!, out var device) ? new Group(T("Appareil supprimé").ToString(), asked, null, null, asked)
                : new Group(DeviceOrders.TargetName(device, asked[0].Type, group.Key.Element), asked, device,
                    device.Elements.FirstOrDefault(e => e.Id == group.Key.Element), [.. asked.Where(s => !SceneSteps.IsNow(device, catalog, s))]);
        });
    }

    /// <summary>Ses réglages. Un appareil déplacé dans un autre lieu n'est plus de cette ambiance : il y est vide.</summary>
    internal async Task<IEnumerable<ScenarioStep>> StepsOfAsync(Scene scene, CancellationToken stop)
    {
        var here = await db.Devices.Where(d => d.PlaceId == scene.PlaceId).Select(d => d.Id).ToListAsync(stop);
        return scene.Steps.Select(s => here.Contains(s.DeviceId!) ? s : s with { DeviceId = "" });
    }

    /// <summary>Ce qui changerait si elle était lancée maintenant, et ce qui ne répondrait pas. Rien n'est envoyé.</summary>
    internal async Task<(string[] Changes, string[] Missed)> PreviewAsync(Scene scene, CancellationToken stop)
    {
        var groups = (await ReadAsync(await StepsOfAsync(scene, stop), await catalogs.GetAsync(Language.Current, stop), stop)).Where(g => g.Missing.Length > 0)
            .ToLookup(g => g.Device?.Online == true && g.Element?.Reachable != false, g => g.Name);
        return ([.. groups[true]], [.. groups[false]]);
    }

    /// <param name="scheduled">Elles partent d'un automatisme.</param>
    internal async Task<(List<SceneLine> Lines, SceneChange[] Changes)> SendAsync(IEnumerable<ScenarioStep> steps, CancellationToken stop, bool scheduled = false)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var (lines, changes) = (new List<SceneLine>(), new List<SceneChange>());
        foreach (var (name, asked, device, element, missing) in await ReadAsync(steps, catalog, stop))
        {
            if (device is null)
            {
                lines.Add(new(name, asked, [], T("Il n'est plus dans ce lieu.").ToString(), []));
                continue;
            }
            // Lu avant l'envoi : c'est ce qu'il faudra remettre.
            ScenarioStep[] before = element is not null ? SceneSteps.OfElement(device, catalog, element)
                : [.. SceneSteps.OfDevice(device, catalog).Where(b => missing.Any(m => m.Type == b.Type))];
            var (sent, error) = (new List<Guid>(), (string?)null);
            if (missing.Length > 0 && element?.Reachable == false) error = T("L'ampoule ne répond pas à sa carte.").ToString();
            else foreach (var step in missing)
            {
                var result = await send.HandleAsync(new SendDeviceCommand(device.Id, step.Type, step.Data, Scheduled: scheduled), stop);
                if (result.Error is null) sent.Add(result.Value!.Id);
                else
                {
                    error = result.Error.Message.ToString();
                    break;
                }
            }
            ScenarioStep[] gone = [.. missing.Take(sent.Count)];
            lines.Add(new(name, asked, [.. sent], error, gone));
            if (sent.Count > 0 && before.Length > 0) changes.Add(new(gone, before));
        }
        return (lines, [.. changes]);
    }
}

public sealed class RunSceneHandler(KiwibiDbContext db, SceneSender sender, TimeProvider clock, IAccountNotifier notifier) : ICommandHandler<RunScene, SceneRunView>
{
    public async Task<Result<SceneRunView>> HandleAsync(RunScene command, CancellationToken stop)
    {
        if (await db.Scenes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } scene) return Error.NotFound;
        var (lines, changes) = await sender.SendAsync(await sender.StepsOfAsync(scene, stop), stop, command.Scheduled);
        var now = clock.GetUtcNow();
        var last = scene.Last;
        // Relancée par un second appui, elle ne change plus rien : ce qui était avant le premier reste à remettre.
        if (changes.Length > 0 || last?.BackUntil(now) is null)
            await db.Scenes.Where(s => s.Id == scene.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Last, last = new SceneRun(now, changes)), stop);
        await notifier.NotifyAsync(scene.AccountId, scene.PlaceId, "scene", "");
        return new SceneRunView(lines, last?.BackUntil(now));
    }
}

public sealed class UndoSceneHandler(KiwibiDbContext db, SceneSender sender, CatalogCache catalogs, TimeProvider clock, IAccountNotifier notifier)
    : ICommandHandler<UndoScene, SceneRunView>
{
    public async Task<Result<SceneRunView>> HandleAsync(UndoScene command, CancellationToken stop)
    {
        if (await db.Scenes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } scene) return Error.NotFound;
        if (scene.Last is not { } last || last.BackUntil(clock.GetUtcNow()) is null)
            return new Error(ErrorKind.Conflict, T("Il n'y a plus rien à remettre."));
        // Oublié d'abord : deux personnes qui appuient ensemble ne remettent qu'une fois.
        if (await db.Scenes.Where(s => s.Id == scene.Id && s.Last != null).ExecuteUpdateAsync(u => u.SetProperty(s => s.Last, (SceneRun?)null), stop) == 0)
            return new Error(ErrorKind.Conflict, T("Il n'y a plus rien à remettre."));

        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var ids = last.Changes.Select(c => c.Before[0].DeviceId).ToArray();
        var devices = await db.Devices.AsNoTracking().Where(d => d.PlaceId == scene.PlaceId && ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var (kept, back) = (new List<SceneLine>(), new List<ScenarioStep>());
        foreach (var change in last.Changes)
        {
            if (!devices.TryGetValue(change.Before[0].DeviceId!, out var device)) continue;
            // La carte peut n'avoir pas encore appliqué l'ambiance : elle a alors toujours les valeurs d'avant.
            var untouched = change.Sent.All(s => SceneSteps.IsNow(device, catalog, s)) || change.Before.All(s => SceneSteps.IsNow(device, catalog, s));
            if (untouched) back.AddRange(change.Before);
            else kept.Add(new(DeviceOrders.TargetName(device, change.Before[0].Type, SceneSteps.ElementOf(change.Before[0])), change.Before, [],
                T("Quelqu'un l'a changé depuis : laissé ainsi.").ToString(), []));
        }
        var (lines, _) = await sender.SendAsync(back, stop);
        await notifier.NotifyAsync(scene.AccountId, scene.PlaceId, "scene", "");
        return new SceneRunView([.. lines, .. kept], null);
    }
}
