using Kiwibi.Application.History;
using Kiwibi.Core.History;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Webhooks;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Webhooks;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Webhooks;

/// <summary>
/// Envoie les webhooks dus, puis dort jusqu'au prochain envoi prévu ou jusqu'à ce qu'on le réveille (<see cref="WebhookBell"/>) :
/// la base n'est pas relue à intervalle fixe.
/// </summary>
public sealed class WebhookDispatcher(
    IServiceScopeFactory scopes, WebhookBell bell, IHttpClientFactory clients, WebhookSafe safe, TimeProvider clock,
    ILogger<WebhookDispatcher> logger) : BackgroundService
{
    private const int Batch = 50;
    private const int Parallel = 8;
    /// <summary>Au plus long, au cas où un réveil se perdrait (sauvegarde faite par une autre instance).</summary>
    private static readonly TimeSpan LongestSleep = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _running = new(1);
    /// <summary>Les envois de la dernière minute, par webhook : au-delà de 60, on attend.</summary>
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> _recent = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                TimeSpan sleep;
                try { sleep = await RunAsync(stoppingToken); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning("Envoi des webhooks : {Reason}", e.Message);
                    sleep = TimeSpan.FromMinutes(1);
                }
                await bell.WaitAsync(sleep, stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Envoie tout ce qui est dû ; rend le temps à attendre avant le prochain envoi prévu.</summary>
    public async Task<TimeSpan> RunAsync(CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            while (true)
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
                var now = clock.GetUtcNow();
                var due = await db.WebhookDeliveries.IgnoreQueryFilters().AsNoTracking().Include(d => d.Webhook)
                    .Where(d => d.DueAt <= now && d.Webhook!.State == WebhookState.Active)
                    .OrderBy(d => d.DueAt).Take(Batch).ToListAsync(stop);
                if (due.Count == 0)
                {
                    var next = await db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.Webhook!.State == WebhookState.Active)
                        .MinAsync(d => (DateTimeOffset?)d.DueAt, stop);
                    return next is { } at ? Clamp(at - clock.GetUtcNow()) : LongestSleep;
                }
                // Chaque envoi suit ses propres tentatives : l'ordre d'arrivée n'est pas garanti, l'heure « at » le donne.
                await System.Threading.Tasks.Parallel.ForEachAsync(due,
                    new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = stop }, SendAsync);
            }
        }
        finally { _running.Release(); }
    }

    private static TimeSpan Clamp(TimeSpan wait) => wait < TimeSpan.Zero ? TimeSpan.Zero : wait > LongestSleep ? LongestSleep : wait;

    private async ValueTask SendAsync(WebhookDelivery delivery, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var hook = delivery.Webhook!;
        var now = clock.GetUtcNow();

        if (Busy(hook.Id, now) is { } wait)
        {
            await db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.Id == delivery.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.DueAt, wait), stop);
            return;
        }

        var (status, error, retryAfter, duration) = await PostAsync(hook, delivery, now, stop);
        var number = delivery.Attempts + 1;
        var outcome = error is null ? WebhookRetries.Read(status) : WebhookOutcome.Failed;
        var deliveries = db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.Id == delivery.Id);
        var hooks = db.Webhooks.IgnoreQueryFilters().Where(w => w.Id == hook.Id);
        WebhookAttemptResult result;
        WebhookPause? pause = null;
        // L'état du webhook et la ligne du journal se voient ensemble : une page relue entre les deux ne montre pas l'un sans l'autre.
        await using var transaction = await db.Database.BeginTransactionAsync(stop);

        if (outcome == WebhookOutcome.Delivered)
        {
            result = WebhookAttemptResult.Delivered;
            await deliveries.ExecuteDeleteAsync(stop);
            await hooks.ExecuteUpdateAsync(s => s.SetProperty(w => w.LastSuccessAt, now).SetProperty(w => w.FailingSince, (DateTimeOffset?)null), stop);
        }
        else
        {
            var since = hook.FailingSince ?? now;
            if (outcome == WebhookOutcome.Gone) pause = WebhookPause.Gone;
            else if (now - since >= WebhookRetries.PauseAfter) pause = WebhookPause.Failing;

            if (pause is { } why)
            {
                result = WebhookAttemptResult.Paused;
                // En pause, ce qui attendait n'a plus de sens : reprendre repart de zéro.
                await db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.WebhookId == hook.Id).ExecuteDeleteAsync(stop);
                // Une seule fois, même si plusieurs envois échouent en même temps : l'historique dit que Kiwibi l'a mis en pause.
                if (await hooks.Where(w => w.State == WebhookState.Active).ExecuteUpdateAsync(s => s.SetProperty(w => w.State, WebhookState.Paused)
                        .SetProperty(w => w.PausedBecause, why).SetProperty(w => w.FailingSince, since), stop) > 0)
                    await scope.ServiceProvider.GetRequiredService<SettingTrail>().NoteAsync(db, hook, ChangeAction.Updated, stop,
                        new Dictionary<string, object?> { [nameof(Webhook.State)] = WebhookState.Paused });
            }
            else
            {
                await hooks.Where(w => w.FailingSince == null).ExecuteUpdateAsync(s => s.SetProperty(w => w.FailingSince, now), stop);
                if (WebhookRetries.Next(number, retryAfter, Random.Shared.NextDouble()) is { } delay)
                {
                    result = WebhookAttemptResult.Retrying;
                    await deliveries.ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, number).SetProperty(d => d.DueAt, now + delay), stop);
                }
                else
                {
                    result = WebhookAttemptResult.Abandoned;
                    await deliveries.ExecuteDeleteAsync(stop);
                }
            }
        }

        db.WebhookAttempts.Add(new WebhookAttempt
        {
            At = now, WebhookId = hook.Id, DeliveryId = delivery.Id, Kind = delivery.Kind, Number = number, Status = status,
            Error = error, DurationMs = (int)duration.TotalMilliseconds, Result = result, Body = delivery.Body,
        });
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        if (pause is { } paused) await scope.ServiceProvider.GetRequiredService<WebhookMails>().PausedAsync(hook, paused, stop);
        // La page « Intégrations » ouverte se relit : état, attente, journal.
        var notifier = scope.ServiceProvider.GetRequiredService<IAccountNotifier>();
        foreach (var place in hook.PlaceIds.DefaultIfEmpty(Guid.Empty)) await notifier.NotifyAsync(hook.AccountId, place, "webhook", "");
    }

    /// <summary>Quand ce webhook pourra de nouveau envoyer, s'il a atteint sa limite de la minute ; sinon null, et l'envoi est compté.</summary>
    private DateTimeOffset? Busy(Guid hook, DateTimeOffset now)
    {
        var recent = _recent.GetOrAdd(hook, _ => new Queue<DateTimeOffset>());
        lock (recent)
        {
            while (recent.TryPeek(out var at) && now - at >= TimeSpan.FromMinutes(1)) recent.Dequeue();
            if (recent.Count >= WebhookRetries.PerMinute) return recent.Peek() + TimeSpan.FromMinutes(1);
            recent.Enqueue(now);
            return null;
        }
    }

    /// <param name="error">Pourquoi aucune réponse n'est venue, en code court : l'écran le traduit.</param>
    private async Task<(int? Status, string? Error, TimeSpan? RetryAfter, TimeSpan Duration)> PostAsync(
        Webhook hook, WebhookDelivery delivery, DateTimeOffset now, CancellationToken stop)
    {
        if (safe.Open(hook.Secret) is not { } secret) return (null, "secret", null, TimeSpan.Zero);
        var timestamp = now.ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Post, hook.Url)
        {
            Content = new StringContent(delivery.Body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("webhook-id", delivery.Id.ToString());
        request.Headers.Add("webhook-timestamp", timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("webhook-signature", WebhookSignature.Sign(secret, delivery.Id.ToString(), timestamp, delivery.Body));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Kiwibi-Webhooks", WebhookEnvelope.Current.ToString()));
        if (hook.Token is { } closed && safe.Open(closed) is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var watch = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(WebhookRetries.Timeout);
            using var response = await clients.CreateClient(WebhookClient.Name)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var retryAfter = response.Headers.RetryAfter is { } asked
                ? asked.Delta ?? (asked.Date is { } date ? date - now : null)
                : null;
            return ((int)response.StatusCode, null, retryAfter, watch.Elapsed);
        }
        catch (WebhookAddressRefused) { return (null, "address", null, watch.Elapsed); }
        catch (HttpRequestException e) when (e.InnerException is WebhookAddressRefused) { return (null, "address", null, watch.Elapsed); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return (null, "timeout", null, watch.Elapsed); }
        catch (HttpRequestException) { return (null, "connection", null, watch.Elapsed); }
    }
}
