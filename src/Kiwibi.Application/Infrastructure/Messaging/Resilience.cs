using Npgsql;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>Comment réagir quand PostgreSQL, Mosquitto ou un autre service ne répond pas.</summary>
public static class Resilience
{
    /// <summary>
    /// Ranger des messages : on réessaie sans limite, de moins en moins souvent. Pas de coupe-circuit ici :
    /// abandonner ferait perdre des mesures, alors qu'attendre ne fait que les retarder.
    /// </summary>
    public static ResiliencePipeline Storage(ILogger logger, TimeSpan? delay = null) => Forever(
        logger, "La base ne répond pas", new PredicateBuilder().Handle<Exception>(IsTemporary), delay);

    /// <summary>Se relier à Mosquitto : sans limite non plus.</summary>
    public static ResiliencePipeline Connection(ILogger logger) => Forever(
        logger, "Liaison MQTT impossible", new PredicateBuilder().Handle<Exception>(e => e is not OperationCanceledException), null);

    /// <summary>
    /// Demander quelque chose à Mosquitto ou à Nominatim, pendant qu'un utilisateur attend. Après
    /// plusieurs échecs, le circuit s'ouvre : on refuse tout de suite pendant 15 secondes.
    /// </summary>
    public static ResiliencePipeline Control(TimeProvider? clock = null) =>
        new ResiliencePipelineBuilder { TimeProvider = clock }
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5, MinimumThroughput = 3,
                SamplingDuration = TimeSpan.FromSeconds(60), BreakDuration = TimeSpan.FromSeconds(15),
                ShouldHandle = new PredicateBuilder().Handle<ServiceUnavailableException>().Handle<TimeoutRejectedException>(),
            })
            .AddTimeout(TimeSpan.FromSeconds(6))
            .Build();

    public static bool IsTemporary(Exception e)
    {
        for (var cause = e; cause is not null; cause = cause.InnerException)
            if (cause is NpgsqlException { IsTransient: true }) return true;
        return false;
    }

    private static ResiliencePipeline Forever(ILogger logger, string what, PredicateBuilder<object> handled, TimeSpan? delay) =>
        new ResiliencePipelineBuilder().AddRetry(new RetryStrategyOptions
        {
            ShouldHandle = handled,
            MaxRetryAttempts = int.MaxValue,
            Delay = delay ?? TimeSpan.FromSeconds(1),
            BackoffType = DelayBackoffType.Exponential,
            MaxDelay = TimeSpan.FromSeconds(30),
            UseJitter = true,   // une part de hasard : tout le monde ne revient pas au même instant
            OnRetry = attempt =>
            {
                logger.LogWarning("{What}, nouvel essai dans {Delay:0.0} s : {Reason}",
                    what, attempt.RetryDelay.TotalSeconds, attempt.Outcome.Exception?.Message);
                return default;
            },
        }).Build();
}
