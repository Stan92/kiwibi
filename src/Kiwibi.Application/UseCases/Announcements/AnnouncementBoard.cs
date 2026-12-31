using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Announcements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Announcements;

/// <summary>Ce que voit un client : pas l'auteur ni la date de création.</summary>
/// <param name="Version">Change avec l'annonce : un bandeau masqué revient quand elle change.</param>
public sealed record AnnouncementView(Guid Id, AnnouncementKind Kind, string Text, DateTimeOffset EndsAt, bool CanHide, string Version)
{
    public static AnnouncementView Of(Announcement a) => new(a.Id, a.Kind, a.Text, a.EndsAt,
        a.Kind != AnnouncementKind.Incident, $"{a.Id:N}-{a.ChangedAt.ToUnixTimeMilliseconds()}");
}

/// <summary>Montre l'annonce à toutes les pages ouvertes : la nouvelle, ou aucune.</summary>
public interface IAnnouncementNotifier
{
    Task ShowAsync(AnnouncementView? announcement, CancellationToken stop);
}

/// <summary>
/// Les annonces à venir et en cours, gardées en mémoire. La base n'est relue que sur un signal de l'administration
/// (ou au démarrage, ou après une coupure de l'écoute). Le début et la fin d'une annonce arrivent par une minuterie,
/// sans lire la base.
/// </summary>
public sealed class AnnouncementBoard(IServiceScopeFactory scopes, IAnnouncementNotifier notifier, TimeProvider clock,
    ILogger<AnnouncementBoard> logger) : IDisposable
{
    private readonly SemaphoreSlim _changing = new(1);
    private IReadOnlyList<Announcement> _known = [];
    private AnnouncementView? _shown;
    private ITimer? _timer;

    /// <summary>L'annonce à montrer maintenant.</summary>
    public AnnouncementView? Current => _shown;

    public async Task ReloadAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var now = clock.GetUtcNow();
        var known = await db.Announcements.AsNoTracking().Where(a => a.EndsAt > now).ToListAsync(stop);
        await _changing.WaitAsync(stop);
        try
        {
            _known = known;
            await ShowAsync(stop);
        }
        finally { _changing.Release(); }
    }

    /// <summary>Montre l'annonce du moment si elle a changé, puis attend la prochaine échéance.</summary>
    private async Task ShowAsync(CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var current = AnnouncementRules.Current(_known, now) is { } a ? AnnouncementView.Of(a) : null;
        if (current != _shown)
        {
            _shown = current;
            await notifier.ShowAsync(current, stop);
        }
        _timer?.Dispose();
        _timer = AnnouncementRules.NextChange(_known, now) is { } next
            ? clock.CreateTimer(_ => _ = OnTimeAsync(), null, next - now, Timeout.InfiniteTimeSpan)
            : null;
    }

    private async Task OnTimeAsync()
    {
        await _changing.WaitAsync();
        try { await ShowAsync(CancellationToken.None); }
        catch (Exception e) { logger.LogWarning("Annonce pas montrée : {Reason}", e.Message); }
        finally { _changing.Release(); }
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>Relit les annonces quand l'administration en publie, modifie ou termine une.</summary>
public sealed class AnnouncementListener(DatabaseConnection connection, AnnouncementBoard board, ILogger<AnnouncementListener> logger)
    : DatabaseListener(connection, DatabaseSignals.Announcements, logger)
{
    protected override Task OnSignalAsync(string payload, CancellationToken stop) => board.ReloadAsync(stop);

    protected override Task CatchUpAsync(CancellationToken stop) => board.ReloadAsync(stop);
}
