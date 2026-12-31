using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Walls;

/// <summary>Une ambiance de l'écran.</summary>
/// <param name="Index">Le rang de son widget.</param>
/// <param name="BackSeconds">Pendant combien de temps encore elle peut être défaite ; une durée, car l'heure de la tablette peut être fausse.</param>
public sealed record WallSceneView(int Index, Guid Id, string Name, string Icon, int? BackSeconds);

internal static class WallScenes
{
    /// <summary>Celles qui existent encore : une ambiance à la corbeille n'y est plus, son widget le dit.</summary>
    public static async Task<List<WallSceneView>> ViewsAsync(KiwibiDbContext db, WallScreen wall, DateTimeOffset now, CancellationToken stop)
    {
        var widgets = wall.Widgets.Select((w, index) => (w, index)).Where(x => x.w.Kind == WidgetKind.Scene).ToList();
        if (!wall.Commands || widgets.Count == 0) return [];
        var ids = widgets.Select(x => x.w.SceneId!.Value).Distinct().ToList();
        var scenes = await db.Scenes.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, stop);
        return [.. widgets.Where(x => scenes.ContainsKey(x.w.SceneId!.Value)).Select(x =>
        {
            var scene = scenes[x.w.SceneId!.Value];
            return new WallSceneView(x.index, scene.Id, scene.Name, scene.Icon,
                scene.Last?.BackUntil(now) is { } until ? (int)(until - now).TotalSeconds : null);
        })];
    }
}

/// <param name="Sent">Au moins un appareil a reçu quelque chose ; faux si tout était déjà ainsi.</param>
/// <param name="Missed">Les appareils qui n'ont rien reçu, par leur nom.</param>
public sealed record WallSceneResult(bool Sent, string[] Missed);

/// <summary>
/// Une ambiance de l'écran est touchée, pour la lancer ou la défaire. Son identifiant accompagne le rang : si l'écran
/// vient d'être recomposé, une vieille image ne doit pas en lancer une autre.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record PressWallScene(int Index, Guid Scene, bool Undo);

public sealed class PressWallSceneHandler(
    KiwibiDbContext db, CurrentAccount current, ICommandHandler<RunScene, SceneRunView> run, ICommandHandler<UndoScene, SceneRunView> undo)
    : ICommandHandler<PressWallScene, WallSceneResult>
{
    public async Task<Result<WallSceneResult>> HandleAsync(PressWallScene command, CancellationToken stop)
    {
        if (current.Wall is not { Commands: true }) return Error.Forbidden;
        if (await WallWidgetLookup.FindAsync(db, current, command.Index, WidgetKind.Scene, stop) is not { } widget
            || widget.SceneId != command.Scene) return Error.NotFound;
        var result = command.Undo
            ? await undo.HandleAsync(new UndoScene(command.Scene), stop) : await run.HandleAsync(new RunScene(command.Scene), stop);
        if (result.Error is { } error) return error;
        var lines = result.Value!.Lines;
        return new WallSceneResult(lines.Any(l => l.Commands.Length > 0), [.. lines.Where(l => l.Error is not null).Select(l => l.Name)]);
    }
}
