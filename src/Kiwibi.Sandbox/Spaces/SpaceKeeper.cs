using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Sandbox.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Sandbox.Spaces;

/// <summary>Ouvrir, retrouver et effacer les espaces. Kiwibi crée et efface les comptes ; ici, on garde qui a quel espace.</summary>
public sealed class SpaceKeeper(
    SandboxDbContext db, KiwibiLink kiwibi, SpaceCards cards, SpaceReaper reaper, TimeProvider clock, ILogger<SpaceKeeper> logger)
{
    public static readonly Error Full = new(ErrorKind.Conflict,
        T("Le bac à sable est complet pour le moment. Réessayez dans un moment : un espace se libère dès qu'un visiteur efface le sien."));

    /// <summary>
    /// L'espace ouvert de cette adresse, ou un nouveau. Un espace n'est jamais prolongé : celui qui existe garde sa date de fin.
    /// </summary>
    public async Task<Result<Space>> OpenAsync(string email, string language, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (await db.Spaces.SingleOrDefaultAsync(s => s.Email == email, stop) is { } known)
        {
            if (known.ExpiresAt > now) return known;
            await EraseAsync(known.Id, stop);
        }
        if (await kiwibi.CreateAsync(language, stop) is not { } created) return Full;
        var space = new Space { Id = created.Account, Email = email, Language = language, CreatedAt = now, ExpiresAt = created.ExpiresAt };
        db.Spaces.Add(space);
        try
        {
            await db.SaveChangesAsync(stop);
        }
        catch (DbUpdateException)
        {
            // Deux clics sur le même lien au même instant : l'autre a gagné, le compte en trop repart.
            await kiwibi.DeleteAsync(space.Id, stop);
            db.ChangeTracker.Clear();
            return await db.Spaces.AsNoTracking().SingleAsync(s => s.Email == email, stop);
        }
        cards.Start(space);
        reaper.Wake();
        logger.LogInformation("Espace d'essai ouvert");
        return space;
    }

    /// <summary>Null s'il n'existe plus, ou si son heure est passée.</summary>
    public async Task<Space?> FindAsync(Guid id, CancellationToken stop) =>
        await db.Spaces.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, stop) is { } space && space.ExpiresAt > clock.GetUtcNow() ? space : null;

    /// <summary>Le compte d'abord : si Kiwibi ne répond pas, l'espace reste connu et sera effacé au prochain essai.</summary>
    public async Task EraseAsync(Guid id, CancellationToken stop)
    {
        await cards.StopAsync(id);
        await kiwibi.DeleteAsync(id, stop);
        await ForgetAsync(id, stop);
    }

    /// <summary>Kiwibi a déjà effacé le compte (le visiteur l'a fait depuis Kiwibi) : il ne reste qu'à l'oublier ici.</summary>
    public async Task ForgetAsync(Guid id, CancellationToken stop)
    {
        await cards.StopAsync(id);
        if (await db.Spaces.Where(s => s.Id == id).ExecuteDeleteAsync(stop) > 0) logger.LogInformation("Espace d'essai fermé");
    }

    /// <summary>Efface ceux dont l'heure est passée ; rend l'heure du prochain, ou null s'il n'y en a plus.</summary>
    public async Task<DateTimeOffset?> EraseOverdueAsync(CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        foreach (var id in await db.Spaces.Where(s => s.ExpiresAt <= now).Select(s => s.Id).ToListAsync(stop))
            await EraseAsync(id, stop);
        return await db.Spaces.OrderBy(s => s.ExpiresAt).Select(s => (DateTimeOffset?)s.ExpiresAt).FirstOrDefaultAsync(stop);
    }
}

/// <summary>
/// Efface chaque espace à son heure : une attente réglée sur la prochaine fin, recalculée à chaque ouverture et au
/// démarrage (les espaces échus pendant un arrêt partent tout de suite). Jamais de relecture régulière.
/// </summary>
public sealed class SpaceReaper(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SpaceReaper> logger) : BackgroundService
{
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);
    /// <summary>La plus longue attente permise par une minuterie.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromDays(20);

    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Un espace vient de s'ouvrir : sa fin est peut-être la prochaine.</summary>
    public void Wake()
    {
        if (_wake.CurrentCount == 0) try { _wake.Release(); } catch (SemaphoreFullException) { }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var next = await scope.ServiceProvider.GetRequiredService<SpaceKeeper>().EraseOverdueAsync(stoppingToken);
                wait = next is { } at ? Clamp(at - clock.GetUtcNow() + TimeSpan.FromSeconds(1)) : Timeout.InfiniteTimeSpan;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                logger.LogWarning("Espaces d'essai pas effacés : {Reason}", e.Message);
                wait = Retry;
            }
            try { await _wake.WaitAsync(wait, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static TimeSpan Clamp(TimeSpan wait) => wait < TimeSpan.Zero ? TimeSpan.Zero : wait > Longest ? Longest : wait;
}

/// <summary>Kiwibi annonce par le canal « kiwibi_sandbox » qu'un espace a été effacé chez lui : on l'oublie ici.</summary>
public sealed class SpaceListener(DatabaseConnection connection, IServiceScopeFactory scopes, ILogger<SpaceListener> logger)
    : DatabaseListener(connection, DatabaseSignals.Sandbox, logger)
{
    protected override async Task OnSignalAsync(string payload, CancellationToken stop)
    {
        if (!Guid.TryParse(payload, out var id)) return;
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SpaceKeeper>().ForgetAsync(id, stop);
    }

    /// <summary>
    /// Un signal manqué pendant une coupure laisse un espace connu ici : il est effacé à son heure, et Kiwibi répond
    /// qu'il n'existe plus dès qu'on lui demande d'y entrer.
    /// </summary>
    protected override Task CatchUpAsync(CancellationToken stop) => Task.CompletedTask;
}
