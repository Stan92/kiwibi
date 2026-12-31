using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Walls;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Live;

/// <param name="Left">Les secondes restantes : l'heure d'une tablette n'est pas toujours juste.</param>
/// <param name="More">Le direct peut encore être prolongé.</param>
public sealed record WallLiveView(Guid Id, string? Answer, int Left, bool More);

/// <summary>
/// La photo d'un écran mural est touchée. La tablette donne le rang du widget, jamais une caméra : elle ne peut ouvrir que
/// ce qui lui a été permis. Un seul direct à la fois.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record WatchWallLive(int Index, string? Offer);

public sealed class WatchWallLiveHandler(
    KiwibiDbContext db, CurrentAccount current, LiveSettings settings, LiveDesk desk, LiveKeeper keeper, LiveOpening opening, TimeProvider clock)
    : ICommandHandler<WatchWallLive, WallLiveView>
{
    public async Task<Result<WallLiveView>> HandleAsync(WatchWallLive command, CancellationToken stop)
    {
        if (!LiveAccess.OfferedToWall(settings, current)) return Error.NotFound;
        if (await WallWidgetLookup.FindAsync(db, current, command.Index, WidgetKind.Photo, stop) is not { Live: true } widget) return Error.NotFound;
        var user = current.UserId;
        await keeper.EndAllAsync(v => v.User == user, stop);
        var name = await db.WallScreens.Where(w => w.Id == current.Wall!.Id).Select(w => w.Name).SingleAsync(stop);
        var opened = await opening.OpenAsync(widget.DeviceId!, command.Offer, LiveVideo.Light, name, wall: true, stop);
        if (opened.Error is { } refused) return refused;
        // Le temps court à partir de la première image, pas de l'attente.
        desk.Extend(opened.Value!.Viewer);
        return View(opened.Value.Viewer, opened.Value.Answer, clock);
    }

    internal static WallLiveView View(LiveViewer viewer, string? answer, TimeProvider clock) =>
        new(viewer.Id, answer, Math.Max(0, (int)(viewer.Ends - clock.GetUtcNow()).TotalSeconds), viewer.Ends < viewer.Until);
}

/// <summary>Le signe de vie de la tablette, ou « Encore 2 minutes ». Les deux accords, caméra et écran, sont revérifiés.</summary>
[AllowedFor(MemberRole.User)]
public sealed record KeepWallLive(Guid ViewerId, bool More);

public sealed class KeepWallLiveHandler(KiwibiDbContext db, CurrentAccount current, LiveDesk desk, LiveKeeper keeper, TimeProvider clock)
    : ICommandHandler<KeepWallLive, WallLiveView>
{
    public async Task<Result<WallLiveView>> HandleAsync(KeepWallLive command, CancellationToken stop)
    {
        if (current.Wall is not { } session || desk.Seen(command.ViewerId, current.UserId) is not { } viewer) return Error.NotFound;
        var device = viewer.Stream.Device;
        var widgets = await db.WallScreens.AsNoTracking().Where(w => w.Id == session.Id).Select(w => w.Widgets).SingleAsync(stop);
        if (!WallWidgets.Shows(widgets, device) || !await db.Devices.AnyAsync(d => d.Id == device && d.LiveAllowed, stop))
        {
            await keeper.EndAsync(viewer, stop);
            return Error.NotFound;
        }
        if (command.More) desk.Extend(viewer);
        return WatchWallLiveHandler.View(viewer, null, clock);
    }
}
