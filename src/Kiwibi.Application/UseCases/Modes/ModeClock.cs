using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Modes;

/// <summary>
/// Change les modes à l'heure : « Nuit de 23 h à 7 h », « Vacances jusqu'à samedi ». L'heure est relue dans la base à chaque
/// passage : après un arrêt, seul le mode qui convient maintenant est mis.
/// </summary>
public sealed class ModeClock(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ModeClock> logger)
    : PeriodicService(TimeSpan.FromSeconds(10), "Modes de la maison remis à plus tard", logger)
{
    private readonly SemaphoreSlim _running = new(1);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            List<Guid> accounts;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
                accounts = await db.PlaceModes.IgnoreQueryFilters().Where(m => m.Enabled && (m.NightFrom != null || m.Until != null)
                        && db.Accounts.Any(a => a.Id == m.AccountId && a.SuspendedAt == null)).Select(m => m.AccountId).Distinct().ToListAsync(stop);
            }
            await EachAccountAsync(scopes, accounts, async (account, own) =>
            {
                var db = own.GetRequiredService<KiwibiDbContext>();
                foreach (var known in await db.PlaceModes.AsNoTracking().Where(m => m.Enabled).OrderBy(m => m.PlaceId).ToListAsync(stop))
                {
                    var since = known.Since > known.SettledAt ? known.Since : known.SettledAt;
                    if (HouseModes.Next(known.Mode, since, known.Until, known.Night, now) is not { } next) continue;
                    var origin = known.Until is null ? ModeOrigin.Hours : ModeOrigin.End;
                    if (await own.GetRequiredService<ModeChanger>().ChangeAsync(known, next, null, origin, now, stop)
                        && known.Scenes.TryGetValue(next, out var scene)) await LaunchAsync(db, account, known, scene, now, stop);
                }
            });
        }
        finally { _running.Release(); }
    }

    /// <summary>L'ambiance du mode, au nom de la personne qui l'a réglé et avec ses droits du moment.</summary>
    private async Task LaunchAsync(KiwibiDbContext db, Guid account, PlaceMode mode, Guid scene, DateTimeOffset now, CancellationToken stop)
    {
        var author = await db.FindMemberAsync(mode.SettledBy, stop);
        if (author?.Account != account)
        {
            logger.LogInformation("Ambiance du mode de {Place} pas lancée : la personne qui l'a réglé n'est plus dans ce compte", mode.PlaceId);
            return;
        }
        await using var scope = scopes.CreateAsyncScope();
        author.Enter(scope.ServiceProvider.GetRequiredService<CurrentAccount>());
        var ran = await scope.ServiceProvider.GetRequiredService<ICommandHandler<RunScene, SceneRunView>>().HandleAsync(new RunScene(scene, Scheduled: true), stop);
        // Personne ne regardait l'écran : ce qui n'est pas parti se dit.
        Text[] missed = ran.Value is { } view ? [.. view.Lines.Where(l => l.Error is not null).Select(l => Join(" : ", Ready(l.Name), Ready(l.Error!)))]
            : [T("L'ambiance de ce mode n'existe plus, ou vous n'avez plus accès à ce lieu.")];
        if (missed.Length == 0) return;
        var place = await db.Places.Where(p => p.Id == mode.PlaceId).Select(p => p.Name).SingleAsync(stop);
        await db.AddNoticeAsync(author.User, T($"Mode de la maison : {place}"), missed, "dashboard", now, stop);
        await db.SaveChangesAsync(stop);
    }
}
