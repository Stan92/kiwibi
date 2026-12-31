using System.Runtime.CompilerServices;
using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>
/// Prévient l'administration qu'un compte a changé, par le canal <see cref="DatabaseSignals.Support"/> : elle relit alors
/// ce qu'elle affiche. Le signal ne porte que l'identifiant du compte, ou rien pour un changement sans compte (une
/// connexion). Envoyé dans la transaction de l'enregistrement, il n'arrive que si celui-ci est validé.
/// </summary>
public sealed class SupportSignal : SaveChangesInterceptor
{
    public static readonly SupportSignal Instance = new();

    /// <summary>Changent à chaque message d'une carte : ils ne valent pas un signal.</summary>
    private static readonly HashSet<string> Noise =
        [nameof(Device.LastSeenAt), nameof(Device.FirstSeenAt), nameof(Device.WifiSignal), nameof(Device.LowestHeap), nameof(Device.StartedAt),
        nameof(Device.LastErrorCode), nameof(Device.LastErrorCount), nameof(Device.LastErrorAt)];

    private readonly ConditionalWeakTable<DbContext, string[]> _pending = [];

    private SupportSignal() { }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Remember(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Remember(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (Take(eventData.Context) is { } signal) DatabaseSignals.Send(signal.Database, DatabaseSignals.Support, signal.Accounts);
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (Take(eventData.Context) is { } signal) await NotifyAsync(signal.Database, signal.Accounts, cancellationToken);
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Take(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Take(eventData.Context);
        return Task.CompletedTask;
    }

    /// <summary>Pour un changement fait sans passer par l'enregistrement d'entités (effacement en bloc).</summary>
    public static Task NotifyAsync(DatabaseFacade database, string[] accounts, CancellationToken stop) =>
        DatabaseSignals.SendAsync(database, DatabaseSignals.Support, accounts, stop);

    private void Remember(DbContext? db)
    {
        if (db is null) return;
        var accounts = db.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Deleted
                || (e.State == EntityState.Modified && e.Properties.Any(p => p.IsModified && !Noise.Contains(p.Metadata.Name))))
            .Select(e => e.Entity switch
            {
                Account a => a.Id.ToString(),
                Device d => d.AccountId.ToString(),
                Place p => p.AccountId.ToString(),
                Membership m => m.AccountId.ToString(),
                SupportRequest r => r.AccountId.ToString(),
                SupportGrant g => g.AccountId.ToString(),
                SupportGrantEvent v => v.AccountId.ToString(),
                HelpThread t => t.AccountId.ToString(),
                HelpMessage m => m.AccountId.ToString(),
                AppUser => "",
                _ => null,
            })
            .OfType<string>().Distinct().ToArray();
        if (accounts.Length > 0) _pending.AddOrUpdate(db, accounts);
    }

    private (DatabaseFacade Database, string[] Accounts)? Take(DbContext? db) =>
        db is not null && _pending.TryGetValue(db, out var accounts) && _pending.Remove(db) ? (db.Database, accounts) : null;
}
