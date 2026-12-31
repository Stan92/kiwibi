using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Kiwibi.Application.Infrastructure.Webhooks;

/// <summary>Réveille l'envoyeur des webhooks : un envoi vient d'être enregistré. Plusieurs coups rapprochés n'en font qu'un.</summary>
public sealed class WebhookBell
{
    private readonly SemaphoreSlim _rung = new(0, 1);

    public void Ring()
    {
        try { _rung.Release(); }
        catch (SemaphoreFullException) { }
    }

    /// <summary>Attend un coup, ou la fin du délai.</summary>
    public Task WaitAsync(TimeSpan timeout, CancellationToken stop) => _rung.WaitAsync(timeout, stop);
}

/// <summary>Sonne la cloche après chaque sauvegarde qui ajoute un envoi : pas de relecture régulière de la base.</summary>
public sealed class WebhookSignal(WebhookBell bell) : SaveChangesInterceptor
{
    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Ring(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Ring(eventData.Context);
        return ValueTask.FromResult(result);
    }

    /// <summary>Après la sauvegarde, les envois ajoutés sont « Unchanged » : on les reconnaît à leur première tentative à venir.</summary>
    private void Ring(DbContext? context)
    {
        if (context?.ChangeTracker.Entries<WebhookDelivery>().Any(e => e.Entity.Attempts == 0) == true) bell.Ring();
    }
}
