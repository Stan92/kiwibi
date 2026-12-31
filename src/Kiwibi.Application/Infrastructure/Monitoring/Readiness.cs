using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Kiwibi.Application.Infrastructure.Monitoring;

/// <summary>Kiwibi peut-il travailler ? Il lui faut la base et Mosquitto.</summary>
public sealed class Readiness(KiwibiDbContext db, MqttConnection mqtt) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!mqtt.IsReady) return HealthCheckResult.Unhealthy("Mosquitto ne répond pas.");
        return await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("La base ne répond pas.");
    }
}

/// <summary>Redis répond-il ? Sans lui, Kiwibi marche : « Degraded », et non une erreur.</summary>
public sealed class SharedMemoryCheck(IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await cache.GetAsync("kiwibi:health", cancellationToken);   // une exception vaut « Degraded » : voir son inscription
        return HealthCheckResult.Healthy();
    }
}
