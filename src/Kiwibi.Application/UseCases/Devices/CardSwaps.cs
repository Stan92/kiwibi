using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Devices;

public enum CardUseKind { Rule, Scenario, Schedule, Scene, Favorite, Wall, Pass }

/// <summary>Ce qui se sert de la nouvelle carte et ne marchera plus. Kiwibi ne corrige rien seul.</summary>
/// <param name="Id">La règle, le scénario, l'ambiance… à corriger.</param>
/// <param name="Name">Null pour un favori : il n'a pas de nom.</param>
/// <param name="What">La commande ou la mesure en cause.</param>
public sealed record BrokenUse(CardUseKind Kind, Guid Id, string? Name, string What, string Why);

/// <param name="Uses">Combien de choses se servent de cet appareil, par sorte.</param>
/// <param name="At">Quand la carte a été remplacée ; null : aucun remplacement en cours.</param>
/// <param name="Ready">La nouvelle carte est venue et s'est décrite : ce qui suit peut être lu.</param>
/// <param name="Settings">Les réglages de l'ancienne que la nouvelle accepte, et n'a pas.</param>
public sealed record CardSwapView(
    Dictionary<CardUseKind, int> Uses, DateTimeOffset? At, bool Ready, List<BrokenUse> Broken, ScenarioStep[] Settings);

public sealed record GetCardSwap(string DeviceId);

/// <summary>Remet sur la nouvelle carte les réglages de l'ancienne : seulement à la demande d'une personne.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record RestoreSettings(string DeviceId);

/// <summary>Le remplacement a été lu : la page de l'appareil n'en parle plus.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record CloseCardSwap(string DeviceId);

/// <summary>Une chose qui se sert d'un appareil : les ordres qu'elle lui donne, ce qu'elle surveille, ce qu'elle montre.</summary>
internal sealed record CardUse(CardUseKind Kind, Guid Id, string? Name, List<ScenarioStep> Steps, List<ITrigger> Watched, List<(string Type, string? Element)> Shown)
{
    public CardUse(CardUseKind kind, Guid id, string? name) : this(kind, id, name, [], [], []) { }
}

/// <summary>Remplacer une carte en panne : tout reste attaché à l'appareil, seule la carte change.</summary>
public sealed class CardSwaps(KiwibiDbContext db, CatalogCache catalogs, TimeProvider clock)
{
    /// <summary>Les mesures qui ne parlaient que de l'ancienne carte.</summary>
    private static readonly string[] Own = ["battery", "battery_voltage"];

    /// <summary>L'ancienne carte est partie : ce qui ne parlait que d'elle est effacé, et ses réglages sont gardés de côté.</summary>
    internal async Task BeginAsync(string deviceId, CancellationToken stop)
    {
        var device = await db.Devices.Include(d => d.Latest).SingleAsync(d => d.Id == deviceId, stop);
        var now = clock.GetUtcNow();
        // Recommencé avant qu'une nouvelle carte soit venue : ce que l'on sait est toujours celui de la première.
        device.Swap = device.Swap is { Answered: false } waiting ? waiting with { At = now }
            : new CardSwap(now, [.. SceneSteps.OfDevice(device, await catalogs.GetAsync(stop))], device.Contract?.ToJson());
        if (device.Online)
        {
            // Sa clé ne vaut plus rien : elle ne pourra pas annoncer elle-même son départ.
            device.Online = false;
            db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = now, Type = EventType.Offline });
        }
        db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = now, Type = EventType.CardReplaced });
        (device.Version, device.Sdk, device.Hardware) = (null, null, null);
        (device.WifiSignal, device.LowestHeap, device.StartedAt) = (null, null, null);
        (device.LastErrorCode, device.LastErrorCount, device.LastErrorAt) = (null, null, null);
        device.Latest.RemoveAll(l => Own.Contains(l.Metric));
        await db.SaveChangesAsync(stop);
    }

    /// <summary>Tout ce qui se sert de cet appareil, parmi ce que cette personne peut voir.</summary>
    internal async Task<List<CardUse>> UsesAsync(string id, CancellationToken stop)
    {
        var uses = new List<CardUse>();
        CardUse Add(CardUseKind kind, Guid key, string? name)
        {
            uses.Add(new CardUse(kind, key, name));
            return uses[^1];
        }

        foreach (var rule in await db.AlertRules.AsNoTracking().Where(r => r.DeviceId == id).OrderBy(r => r.Name).ToListAsync(stop))
            Add(CardUseKind.Rule, rule.Id, rule.Name).Watched.Add(rule);
        // Les étapes sont lues ici : elles sont rangées en un bloc dans la base.
        foreach (var scenario in await db.Scenarios.AsNoTracking().OrderBy(s => s.Name).ToListAsync(stop))
        {
            ScenarioStep[] steps = [.. scenario.Steps.Append(scenario.ReturnStep).OfType<ScenarioStep>().Where(s => s.DeviceId == id)];
            ITrigger[] watched = [.. scenario.Conditions.Where(c => c.DeviceId == id), .. scenario.DeviceId == id ? new ITrigger[] { scenario } : []];
            if (steps.Length + watched.Length == 0) continue;
            var use = Add(CardUseKind.Scenario, scenario.Id, scenario.Name);
            use.Steps.AddRange(steps);
            use.Watched.AddRange(watched);
        }
        // Une fin de durée, ou une date passée, n'est pas quelque chose que la personne a préparé.
        foreach (var schedule in await db.Schedules.AsNoTracking()
            .Where(s => s.DeviceId == id && s.Undoes == null && (s.NextAt != null || s.DueAt != null || s.Days != "")).ToListAsync(stop))
            Add(CardUseKind.Schedule, schedule.Id, null).Steps.Add(new(id, schedule.Type, schedule.Data));
        foreach (var scene in await db.Scenes.AsNoTracking().OrderBy(s => s.Name).ToListAsync(stop))
            if (scene.Steps.Where(s => s.DeviceId == id).ToList() is { Count: > 0 } steps) Add(CardUseKind.Scene, scene.Id, scene.Name).Steps.AddRange(steps);
        foreach (var favorite in await db.Favorites.AsNoTracking().Where(f => f.DeviceId == id).ToListAsync(stop))
            Add(CardUseKind.Favorite, favorite.Id, null).Shown.Add((favorite.Type, favorite.Element));
        foreach (var wall in await db.WallScreens.AsNoTracking().OrderBy(w => w.Name).ToListAsync(stop)) Widgets(CardUseKind.Wall, wall.Id, wall.Name, wall.Widgets);
        foreach (var pass in await db.Passes.AsNoTracking().Where(p => p.EndedAt == null && p.EndsAt > clock.GetUtcNow()).OrderBy(p => p.Name).ToListAsync(stop))
            Widgets(CardUseKind.Pass, pass.Id, pass.Name, pass.Things);
        return uses;

        void Widgets(CardUseKind kind, Guid key, string name, List<WallWidget> widgets)
        {
            var mine = widgets.FindAll(w => w.DeviceId == id);
            if (mine.Count > 0) Add(kind, key, name).Shown.AddRange(mine.Where(w => w.Type is not null).Select(w => (w.Type!, w.Element)));
        }
    }

    /// <summary>Ce que la nouvelle carte ne sait pas faire, parmi ce qui lui est demandé.</summary>
    internal async Task<List<BrokenUse>> BrokenAsync(Device device, List<CardUse> uses, CancellationToken stop)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var own = catalog.For(device.Contract);
        // Ce que la nouvelle ne connaît pas n'a plus de nom que chez l'ancienne.
        var before = catalog.For(device.Swap?.Contract is { } text ? DeviceContract.FromJson(text) : null);
        string OrderName(string? code) => (own.FindOrder(code) ?? before.FindOrder(code))?.Name ?? code ?? "";
        var broken = new List<BrokenUse>();
        foreach (var use in uses)
        {
            foreach (var step in use.Steps)
                if (DeviceOrders.Read(device, catalog, step.Type, step.Data, later: true).Error is { } error)
                    broken.Add(new(use.Kind, use.Id, use.Name, OrderName(step.Type), error.Message.ToString()));
            foreach (var (type, element) in use.Shown)
                if (element is not null && !device.Elements.Any(e => e.Id == element && e.Kind == type))
                    broken.Add(new(use.Kind, use.Id, use.Name, DeviceOrders.ElementName(device, $"{type}.", element), T("Cet élément n'existe plus : la carte ne l'annonce pas.").ToString()));
                else if (element is null && !device.Capabilities.Contains(type))
                    broken.Add(new(use.Kind, use.Id, use.Name, OrderName(type), T("Cet appareil ne sait pas exécuter cet ordre.").ToString()));
            foreach (var watched in use.Watched)
                if (Unseen(device, own, watched) is { } why)
                    broken.Add(new(use.Kind, use.Id, use.Name,
                        (own.Find(watched.Signal!, SignalKind.Measure) ?? before.Find(watched.Signal!, SignalKind.Measure)
                            ?? own.Find(watched.Signal!, SignalKind.Event) ?? before.Find(watched.Signal!, SignalKind.Event))?.Name ?? watched.Signal!, why.ToString()));
        }
        return [.. broken.Distinct()];
    }

    private static Text? Unseen(Device device, Catalog own, ITrigger watched)
    {
        if (watched.Signal is not { } signal) return null;
        if (watched.Kind == AlertKind.State)
            return Elements.FindLasting(device.Contract?.Kinds ?? [], signal) is null ? T("La nouvelle carte n'annonce pas cet état.")
                : watched.Element is { } element && !device.Elements.Any(e => e.Id == element) ? T("Cet élément n'existe plus : la carte ne l'annonce pas.") : null;
        if (device.Contract?.Signals.Any(s => s.Code == signal) == true) return null;
        // Un événement du vocabulaire commun n'est connu qu'à son premier passage : son absence ne prouve rien.
        if (watched.Kind == AlertKind.Event) return own.Find(signal, SignalKind.Event) is null ? T("La nouvelle carte n'annonce pas cet événement.") : null;
        if (watched.Kind is not (AlertKind.Measure or AlertKind.Change or AlertKind.Battery)) return null;
        return device.Latest.Any(l => l.At >= device.Swap!.At && (l.Metric == signal || l.Metric.StartsWith(signal + ".", StringComparison.Ordinal)))
            ? null : T("La nouvelle carte n'a pas encore envoyé cette mesure.");
    }

    /// <summary>Les réglages de l'ancienne que la nouvelle accepte, et qu'elle n'a pas déjà.</summary>
    internal async Task<ScenarioStep[]> SettingsAsync(Device device, CancellationToken stop)
    {
        if (device.Swap is not { Ready: true } swap) return [];
        var catalog = await catalogs.GetAsync(stop);
        return [.. swap.Settings.Where(s => DeviceOrders.Read(device, catalog, s.Type, s.Data).Error is null && !SceneSteps.IsNow(device, catalog, s))];
    }
}

public sealed class GetCardSwapHandler(KiwibiDbContext db, CardSwaps swaps) : IQueryHandler<GetCardSwap, CardSwapView?>
{
    public async Task<CardSwapView?> HandleAsync(GetCardSwap query, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().Include(d => d.Latest).SingleOrDefaultAsync(d => d.Id == query.DeviceId, stop) is not { } device) return null;
        var uses = await swaps.UsesAsync(device.Id, stop);
        var ready = device.Swap?.Ready == true;
        return new CardSwapView(uses.CountBy(u => u.Kind).ToDictionary(), device.Swap?.At, ready,
            ready ? await swaps.BrokenAsync(device, uses, stop) : [], await swaps.SettingsAsync(device, stop));
    }
}

public sealed class RestoreSettingsHandler(KiwibiDbContext db, CardSwaps swaps, SceneSender sender) : ICommandHandler<RestoreSettings, List<SceneLine>>
{
    public async Task<Result<List<SceneLine>>> HandleAsync(RestoreSettings command, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device) return Error.NotFound;
        var steps = await swaps.SettingsAsync(device, stop);
        if (steps.Length == 0) return new Error(ErrorKind.Conflict, T("Il n'y a plus rien à remettre."));
        return (await sender.SendAsync(steps, stop)).Lines;
    }
}

public sealed class CloseCardSwapHandler(KiwibiDbContext db, IAccountNotifier notifier) : ICommandHandler<CloseCardSwap, Done>
{
    public async Task<Result<Done>> HandleAsync(CloseCardSwap command, CancellationToken stop)
    {
        if (await db.Devices.SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device) return Error.NotFound;
        device.Swap = null;
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}
