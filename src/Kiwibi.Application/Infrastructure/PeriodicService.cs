namespace Kiwibi.Application.Infrastructure;

/// <summary>Une tâche répétée en arrière-plan. Un échec est noté, et la tâche est refaite au tour suivant.</summary>
/// <param name="failure">Ce qui est écrit dans les journaux en cas d'échec.</param>
public abstract class PeriodicService(TimeSpan period, string failure, ILogger logger) : BackgroundService
{
    protected abstract Task RunOnceAsync(CancellationToken stop);

    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Fait le tour suivant sans attendre. Plusieurs demandes rapprochées n'en font qu'un.</summary>
    public void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
    }

    /// <summary>
    /// Un compte à la fois, chacun avec sa base : elle refuse d'écrire pour un autre que le compte courant. Un compte en
    /// panne est noté, et ne retient pas les suivants.
    /// </summary>
    protected async Task EachAccountAsync(IServiceScopeFactory scopes, IEnumerable<Guid> accounts, Func<Guid, IServiceProvider, Task> work)
    {
        foreach (var account in accounts)
        {
            try
            {
                await using var own = scopes.CreateAsyncScope();
                own.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account;
                await work(account, own.ServiceProvider);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning("{What}, compte {Account} : {Reason}", failure, account, e.Message);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await _wake.WaitAsync(period, stoppingToken);
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning("{What} : {Reason}", failure, e.Message);
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
