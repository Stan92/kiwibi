using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Trash;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Scenes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Scenes;

/// <param name="Steps">Ce qu'elle règle. Vide pour qui peut seulement la lancer.</param>
/// <param name="BackUntil">Jusqu'à quand « Remettre comme avant » est proposé ; null : rien à remettre.</param>
public sealed record SceneView(Guid Id, Guid PlaceId, string Name, string Icon, ScenarioStep[] Steps, DateTimeOffset? BackUntil);

/// <summary>Les ambiances des lieux visibles.</summary>
public sealed record ListScenes;

public sealed class ListScenesHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : IQueryHandler<ListScenes, List<SceneView>>
{
    public async Task<List<SceneView>> HandleAsync(ListScenes query, CancellationToken stop)
    {
        var (manages, now) = (current.Role <= MemberRole.Administrator, clock.GetUtcNow());
        return [.. (await db.Scenes.AsNoTracking().OrderBy(s => s.CreatedAt).ThenBy(s => s.Id).ToListAsync(stop))
            .Select(s => new SceneView(s.Id, s.PlaceId, s.Name, s.Icon, manages ? s.Steps : [], s.Last?.BackUntil(now)))];
    }
}

/// <summary>Ce qui peut entrer dans une ambiance : un réglage d'un appareil, ou une ampoule entière.</summary>
/// <param name="Orders">Les ordres qui le règlent : une ampoule éteinte n'a qu'une valeur, mais peut être allumée dans l'ambiance.</param>
/// <param name="Lists">Les listes de choix que la carte annonce elle-même : ses stations de radio.</param>
/// <param name="Steps">Ses valeurs du moment.</param>
public sealed record SceneThing(
    string DeviceId, string DeviceName, Guid PlaceId, Guid? RoomId, string? Element, string Name, bool Online, DeviceKind Kind,
    string[] Orders, Dictionary<string, string> Lists, ScenarioStep[] Steps);

/// <summary>Tout ce qui se règle dans les lieux visibles, tel que c'est maintenant. Null pour un simple utilisateur.</summary>
public sealed record ListSceneThings;

public sealed class ListSceneThingsHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs) : IQueryHandler<ListSceneThings, List<SceneThing>?>
{
    public async Task<List<SceneThing>?> HandleAsync(ListSceneThings query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || current.Wall is not null) return null;
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var things = new List<SceneThing>();
        foreach (var d in await db.Devices.AsNoTracking().Include(d => d.ElementRooms).Include(d => d.Latest).AsSplitQuery()
            .OrderBy(d => d.Name).ThenBy(d => d.Id).ToListAsync(stop))
        {
            var own = catalog.For(d.Contract);
            var kind = Categories.Of(d.Contract, d.Category, d.Latest.Select(l => l.Metric), d.Capabilities);
            foreach (var step in SceneSteps.OfDevice(d, catalog))
            {
                var order = own.FindOrder(step.Type)!;
                var lists = order.Parameters.Select(p => p.ChoicesFrom).OfType<string>().Where(d.State.ContainsKey).Distinct().ToDictionary(c => c, c => d.State[c]);
                things.Add(new(d.Id, d.Name, d.PlaceId, d.RoomId, null, order.Name, d.Online, kind, [order.Code], lists, [step]));
            }
            foreach (var e in d.Elements)
                if (SceneSteps.OfElement(d, catalog, e) is { Length: > 0 } steps)
                    things.Add(new(d.Id, d.Name, d.PlaceId, d.ElementRooms.FirstOrDefault(r => r.Element == e.Id)?.RoomId, e.Id,
                        DeviceOrders.ElementName(d, steps[0].Type, e.Id), d.Online && e.Reachable != false, kind,
                        [.. SceneSteps.OrdersOf(d, catalog, e).Select(o => o.Code)], [], steps));
        }
        return things;
    }
}

/// <summary>Crée une ambiance, ou en modifie une.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SaveScene(Guid? Id, Guid PlaceId, string? Name, string? Icon, ScenarioStep[]? Steps);

public sealed class SaveSceneHandler(
    KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock, IAccountNotifier notifier) : ICommandHandler<SaveScene, SceneView>
{
    public async Task<Result<SceneView>> HandleAsync(SaveScene command, CancellationToken stop)
    {
        var known = command.Id is { } id ? await db.Scenes.SingleOrDefaultAsync(s => s.Id == id, stop) : null;
        if (command.Id is not null && known is null) return Error.NotFound;
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Icon is not { } icon || !SceneRules.Icons.Contains(icon)) return Error.Invalid(T("Choisissez une icône."));
        // Une ambiance ne change pas de lieu : ses appareils n'y seraient plus.
        var place = known?.PlaceId ?? command.PlaceId;
        if (!await db.Places.AnyAsync(p => p.Id == place, stop)) return Error.Invalid(T("Choisissez un lieu."));
        var read = await ReadAsync(command.Steps ?? [], place, stop);
        if (read.Error is { } refusal) return refusal;

        if (known is null)
        {
            // Celles de la corbeille comptent : les restaurer ne doit pas dépasser la limite.
            if (await db.Scenes.IgnoreQueryFilters().CountAsync(s => s.AccountId == current.Id && s.PlaceId == place, stop) >= SceneRules.MaxPerPlace)
                return new Error(ErrorKind.Conflict, T($"Un lieu a {SceneRules.MaxPerPlace} ambiances au plus : supprimez-en une, dans la corbeille aussi."));
            db.Scenes.Add(known = new Scene { PlaceId = place, Name = name, Icon = icon, Steps = read.Value!, CreatedBy = current.UserId, CreatedAt = clock.GetUtcNow() });
        }
        (known.Name, known.Icon, known.Steps) = (name, icon, read.Value!);
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(known.AccountId, place, "scene", "");
        return new SceneView(known.Id, place, name, icon, known.Steps, known.Last?.BackUntil(clock.GetUtcNow()));
    }

    private async Task<Result<ScenarioStep[]>> ReadAsync(ScenarioStep[] asked, Guid place, CancellationToken stop)
    {
        if (asked.Length is 0 or > SceneRules.MaxSteps) return Error.Invalid(T($"Une ambiance a de 1 à {SceneRules.MaxSteps} réglages."));
        var ids = asked.Select(s => s?.DeviceId).ToArray();
        var devices = await db.Devices.AsNoTracking().Where(d => d.PlaceId == place && ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var steps = new List<ScenarioStep>();
        foreach (var step in asked)
        {
            if (step?.DeviceId is not { } id || !devices.TryGetValue(id, out var device)) return Error.Invalid(T("Choisissez des appareils de ce lieu."));
            var read = DeviceOrders.ReadLater(device, catalog, step.Type, step.Data);
            if (read.Error is { } refusal) return Error.Invalid(T($"« {device.Name} » : {refusal.Message}"));
            var clean = new ScenarioStep(device.Id, read.Value.Order.Code, read.Value.Data);
            if (!SceneSteps.Fits(read.Value.Order) || SceneSteps.ElementOf(clean) == Elements.All)
                return Error.Invalid(T($"« {device.Name} » : ce réglage n'entre pas dans une ambiance."));
            if (steps.Any(s => s.DeviceId == clean.DeviceId && s.Type == clean.Type && SceneSteps.ElementOf(s) == SceneSteps.ElementOf(clean)))
                return Error.Invalid(T($"« {device.Name} » : le même réglage y est deux fois."));
            steps.Add(clean);
        }
        return steps.ToArray();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteScene(Guid Id);

public sealed class DeleteSceneHandler(KiwibiDbContext db, TrashBin bin, IAccountNotifier notifier) : ICommandHandler<DeleteScene, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteScene command, CancellationToken stop)
    {
        if (await db.Scenes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } scene) return Error.NotFound;
        await bin.PutAsync(db.Scenes.Where(s => s.Id == command.Id), stop);
        await notifier.NotifyAsync(scene.AccountId, scene.PlaceId, "scene", "");
        return new Done();
    }
}
