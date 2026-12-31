using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>
/// Les droits d'un appareil sont écrits chez Mosquitto quand il est relié. Quand une version de Kiwibi en ajoute,
/// ceux des appareils déjà reliés sont réécrits ici, sans toucher à leur clé : aucune carte n'est à relier de nouveau.
/// </summary>
public sealed class DeviceRights(
    IServiceScopeFactory scopes, IDeviceAccess access, MqttConnection mqtt, ILogger<DeviceRights> logger)
    : PeriodicService(TimeSpan.FromMinutes(1), "Droits des appareils remis à plus tard", logger)
{
    private const int Batch = 100;

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(stop);

    public async Task RunAsync(CancellationToken stop)
    {
        if (!mqtt.IsReady) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var late = await db.Devices.IgnoreQueryFilters()
            .Where(d => d.ProtectedSecret != null && d.Rights < Topics.DeviceRights)
            .OrderBy(d => d.Id).Select(d => d.Id).Take(Batch).ToListAsync(stop);
        foreach (var id in late)
        {
            try { await access.RefreshAsync(id, stop); }
            // Un appareil sans rôle ne se connecte de toute façon plus : une nouvelle clé le lui rendra.
            catch (InvalidOperationException e) { logger.LogWarning("Droits de {Device} non réécrits : {Reason}", id, e.Message); }
            await db.Devices.IgnoreQueryFilters().Where(d => d.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Rights, Topics.DeviceRights), stop);
        }
    }
}
