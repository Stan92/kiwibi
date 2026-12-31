using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Modes;
using Kiwibi.Core.Modes;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Walls;

/// <summary>Le mode d'un lieu de l'écran.</summary>
/// <param name="Index">Le rang de son widget.</param>
public sealed record WallModeView(int Index, Guid PlaceId, string PlaceName, HouseMode Mode);

internal static class WallModes
{
    /// <summary>Ceux des lieux qui se servent encore des modes ; pour les autres, leur widget le dit.</summary>
    public static async Task<List<WallModeView>> ViewsAsync(KiwibiDbContext db, WallScreen wall, CancellationToken stop)
    {
        var widgets = wall.Widgets.Select((w, index) => (w, index)).Where(x => x.w.Kind == WidgetKind.Mode).ToList();
        if (!wall.Commands || widgets.Count == 0) return [];
        var ids = widgets.Select(x => x.w.PlaceId!.Value).Distinct().ToList();
        var modes = await (from mode in db.PlaceModes join place in db.Places on mode.PlaceId equals place.Id
            where mode.Enabled && ids.Contains(place.Id) select new { place.Id, place.Name, mode.Mode }).ToDictionaryAsync(m => m.Id, stop);
        return [.. widgets.Where(x => modes.ContainsKey(x.w.PlaceId!.Value))
            .Select(x => modes[x.w.PlaceId!.Value] is var m ? new WallModeView(x.index, m.Id, m.Name, m.Mode) : null!)];
    }
}

/// <summary>
/// Un mode est touché sur l'écran. Le lieu accompagne le rang : si l'écran vient d'être recomposé, une vieille image ne
/// doit pas changer le mode d'une autre maison.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record PressWallMode(int Index, Guid PlaceId, HouseMode Mode);

public sealed class PressWallModeHandler(KiwibiDbContext db, CurrentAccount current, ICommandHandler<ChangeMode, ModeChanged> change)
    : ICommandHandler<PressWallMode, WallSceneResult>
{
    public async Task<Result<WallSceneResult>> HandleAsync(PressWallMode command, CancellationToken stop)
    {
        if (current.Wall is not { Commands: true }) return Error.Forbidden;
        if (await WallWidgetLookup.FindAsync(db, current, command.Index, WidgetKind.Mode, stop) is not { } widget
            || widget.PlaceId != command.PlaceId) return Error.NotFound;
        var result = await change.HandleAsync(new ChangeMode(command.PlaceId, command.Mode, null), stop);
        if (result.Error is { } error) return error;
        return new WallSceneResult(true, [.. (result.Value!.Run?.Lines ?? []).Where(l => l.Error is not null).Select(l => l.Name)]);
    }
}
