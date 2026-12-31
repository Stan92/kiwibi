using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Devices;

/// <summary>Un élément de la même carte et de la même sorte, qui peut prendre la place d'un autre.</summary>
/// <param name="Uses">Combien de choses s'en servent déjà ; zéro pour une ampoule neuve.</param>
/// <param name="Broken">Ce qui ne marchera plus s'il prend la place : une couleur demandée à une ampoule blanche.</param>
public sealed record ElementCandidate(string Id, string Name, int Uses, List<BrokenUse> Broken);

/// <param name="Room">L'élément à remplacer a sa propre pièce.</param>
public sealed record ElementSwapView(Dictionary<CardUseKind, int> Uses, bool Room, List<ElementCandidate> Candidates);

public sealed record GetElementSwap(string DeviceId, string Element);

/// <param name="Renamed">Le nom de l'ancien part vers la carte, qui le donnera au nouveau.</param>
public sealed record ElementSwapped(bool Renamed);

/// <summary>Le nouvel élément prend la place de l'ancien partout où il est cité : tout d'un coup, ou rien.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SwapElement(string DeviceId, string Old, string? New);

public sealed class ElementSwaps(KiwibiDbContext db, CardSwaps cards, TimeProvider clock)
{
    /// <summary>Ce qui, dans cet usage, vise cet élément. Null : rien.</summary>
    internal static CardUse? Of(CardUse use, string element)
    {
        var only = use with
        {
            Steps = use.Steps.FindAll(s => SceneSteps.ElementOf(s) == element),
            Watched = use.Watched.FindAll(w => w.Element == element),
            Shown = use.Shown.FindAll(s => s.Element == element),
        };
        return only.Steps.Count + only.Watched.Count + only.Shown.Count == 0 ? null : only;
    }

    private static CardUse To(CardUse use, string element) => use with
    {
        Steps = use.Steps.ConvertAll(s => Aim(s, SceneSteps.ElementOf(s)!, element)),
        Watched = [], // la même sorte : elle annonce les mêmes états
        Shown = [],
    };

    internal async Task<ElementSwapView> LookAsync(Device device, Element old, CancellationToken stop)
    {
        var uses = await cards.UsesAsync(device.Id, stop);
        var mine = uses.Select(u => Of(u, old.Id)).OfType<CardUse>().ToList();
        var candidates = new List<ElementCandidate>();
        foreach (var other in device.Elements.Where(e => e.Kind == old.Kind && e.Id != old.Id))
            candidates.Add(new(other.Id, DeviceOrders.ElementName(device, $"{other.Kind}.", other.Id), uses.Count(u => Of(u, other.Id) is not null),
                await cards.BrokenAsync(device, mine.ConvertAll(u => To(u, other.Id)), stop)));
        return new ElementSwapView(mine.CountBy(u => u.Kind).ToDictionary(),
            await db.ElementRooms.AnyAsync(r => r.DeviceId == device.Id && r.Element == old.Id, stop), [.. candidates.OrderBy(c => c.Uses)]);
    }

    /// <summary>
    /// Tous les endroits où un élément est cité. Sans les filtres de la personne : ce qui est dans la corbeille, ou dans un
    /// lieu qu'elle ne voit pas, le cite aussi. Les journaux n'y sont pas : ils disent ce qui s'est passé. À enregistrer ensuite.
    /// </summary>
    internal async Task RewriteAsync(Device device, string old, string next, CancellationToken stop)
    {
        var (account, id, now) = (device.AccountId, device.Id, clock.GetUtcNow());
        ScenarioStep[]? Steps(ScenarioStep[] steps) => steps.Any(Cites) ? [.. steps.Select(s => Cites(s) ? Aim(s, old, next) : s)] : null;
        bool Cites(ScenarioStep step) => step.DeviceId == id && SceneSteps.ElementOf(step) == old;

        // Sa pièce : celle de l'ancien l'emporte, et l'ancien n'est plus rangé.
        var rooms = await db.ElementRooms.IgnoreQueryFilters().Where(r => r.DeviceId == id && (r.Element == old || r.Element == next)).ToListAsync(stop);
        if (rooms.Find(r => r.Element == old) is { } room)
        {
            db.ElementRooms.Remove(room);
            if (rooms.Find(r => r.Element == next) is { } own) own.RoomId = room.RoomId;
            else db.ElementRooms.Add(new ElementRoom { AccountId = account, DeviceId = id, Element = next, RoomId = room.RoomId });
        }

        var favorites = await db.Favorites.IgnoreQueryFilters().Where(f => f.DeviceId == id && (f.Element == old || f.Element == next)).ToListAsync(stop);
        foreach (var favorite in favorites.FindAll(f => f.Element == old))
        {
            // Cette personne avait déjà gardé le nouveau : un seul suffit.
            if (favorites.Exists(f => f.Element == next && f.UserId == favorite.UserId && f.Type == favorite.Type)) db.Favorites.Remove(favorite);
            else favorite.Element = next;
        }

        foreach (var schedule in await db.Schedules.IgnoreQueryFilters().Where(s => s.AccountId == account && s.DeviceId == id).ToListAsync(stop))
        {
            if (schedule.Data.GetValueOrDefault(Elements.DataKey) != old) continue;
            // Une fin de durée remettait l'ancien comme avant : elle n'a plus d'objet.
            if (schedule.Undoes is not null) db.Schedules.Remove(schedule);
            else schedule.Data = new(schedule.Data) { [Elements.DataKey] = next };
        }

        foreach (var scene in await db.Scenes.IgnoreQueryFilters().Where(s => s.AccountId == account).ToListAsync(stop))
        {
            if (Steps(scene.Steps) is not { } steps) continue;
            scene.Steps = steps;
            // Son dernier lancement réglait l'ancien : il ne se défait plus.
            scene.Last = null;
        }

        foreach (var scenario in await db.Scenarios.IgnoreQueryFilters().Where(s => s.AccountId == account).ToListAsync(stop))
        {
            var changed = false;
            if (Steps(scenario.Steps) is { } steps) (scenario.Steps, changed) = (steps, true);
            if (scenario.ReturnStep is { } back && Cites(back)) (scenario.ReturnStep, changed) = (Aim(back, old, next), true);
            if (scenario.Conditions.Any(c => c.DeviceId == id && c.Element == old))
                (scenario.Conditions, changed) = ([.. scenario.Conditions.Select(c => c.DeviceId == id && c.Element == old ? c with { Element = next } : c)], true);
            if (scenario.DeviceId == id && scenario.Element == old)
            {
                // Ce qu'il surveillait n'est plus le même objet : il repart de maintenant.
                scenario.Element = next;
                var suspended = scenario.Suspended;
                scenario.Restart(scenario.CreatedBy, now);
                scenario.Suspended = suspended;
            }
            else if (changed) scenario.Revision++;
        }
        foreach (var run in await db.ScenarioRuns.IgnoreQueryFilters().Where(r => r.AccountId == account && r.Rest != null).ToListAsync(stop))
            if (Steps(run.Rest!.Steps) is { } steps) run.Rest = run.Rest with { Steps = steps };

        foreach (var rule in await db.AlertRules.IgnoreQueryFilters().Where(r => r.AccountId == account).ToListAsync(stop))
        {
            var watched = rule.DeviceId == id && rule.Element == old;
            var signs = rule.Silence?.Signs.Select(k => Sign.Parse(k) is { } sign && sign.Device == id && sign.Element == old ? (sign with { Element = next }).Key : k).Distinct().ToArray();
            var counted = signs is not null && !signs.SequenceEqual(rule.Silence!.Signs);
            if (watched)
            {
                rule.Element = next;
                await db.Alerts.IgnoreQueryFilters().Where(a => a.RuleId == rule.Id && a.OpenedAt == null).ExecuteDeleteAsync(stop);
                await db.Alerts.IgnoreQueryFilters().Where(a => a.RuleId == rule.Id && a.ClosedAt == null).ExecuteUpdateAsync(s => s.SetProperty(a => a.ClosedAt, now), stop);
            }
            if (counted) rule.Silence = rule.Silence! with { Signs = signs! };
        }

        foreach (var wall in await db.WallScreens.IgnoreQueryFilters().Where(w => w.AccountId == account).ToListAsync(stop)) wall.Widgets = Widgets(wall.Widgets);
        foreach (var pass in await db.Passes.IgnoreQueryFilters().Where(p => p.AccountId == account && p.EndedAt == null).ToListAsync(stop)) pass.Things = Widgets(pass.Things);

        List<WallWidget> Widgets(List<WallWidget> all) => all.ConvertAll(w => w.DeviceId == id && w.Element == old ? w with { Element = next } : w);
    }

    private static ScenarioStep Aim(ScenarioStep step, string old, string next) =>
        step.Data!.GetValueOrDefault(Elements.DataKey) == old ? step with { Data = new(step.Data!) { [Elements.DataKey] = next } } : step;
}

public sealed class GetElementSwapHandler(KiwibiDbContext db, ElementSwaps swaps) : IQueryHandler<GetElementSwap, ElementSwapView?>
{
    public async Task<ElementSwapView?> HandleAsync(GetElementSwap query, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().Include(d => d.Latest).SingleOrDefaultAsync(d => d.Id == query.DeviceId, stop) is not { } device
            || device.Elements.Find(e => e.Id == query.Element) is not { } old) return null;
        return await swaps.LookAsync(device, old, stop);
    }
}

public sealed class SwapElementHandler(KiwibiDbContext db, ElementSwaps swaps, SendDeviceCommandHandler send, IAccountNotifier notifier)
    : ICommandHandler<SwapElement, ElementSwapped>
{
    /// <summary>L'ordre qui donne son nom à un élément, si la carte l'a.</summary>
    private const string Name = "name";

    public async Task<Result<ElementSwapped>> HandleAsync(SwapElement command, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device) return Error.NotFound;
        if (device.Elements.Find(e => e.Id == command.Old) is not { } old) return Error.NotFound;
        if (device.Elements.Find(e => e.Id == command.New) is not { } next || next.Id == old.Id || next.Kind != old.Kind)
            return Error.Invalid(T("Choisissez un autre élément de la même sorte, derrière la même carte."));

        await using (var transaction = await db.Database.BeginTransactionAsync(stop))
        {
            await swaps.RewriteAsync(device, old.Id, next.Id, stop);
            await db.SaveChangesAsync(stop);
            await transaction.CommitAsync(stop);
        }
        // Le nom vit dans la carte. Refusé, le remplacement reste fait : la personne le renommera.
        var renamed = old.Name.Length > 0 && (await send.HandleAsync(new SendDeviceCommand(device.Id, Elements.OrderCode(next.Kind, Name),
            new() { ["value"] = old.Name, [Elements.DataKey] = next.Id }), stop)).Error is null;
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new ElementSwapped(renamed);
    }
}
