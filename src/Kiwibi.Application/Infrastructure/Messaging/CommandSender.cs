using Kiwibi.Application;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>
/// Envoie les ordres et suit leur sort. Un ordre est d'abord écrit dans la base : s'il ne peut pas partir,
/// il est retenté jusqu'à son expiration.
/// </summary>
public sealed class CommandSender(
    MqttConnection mqtt, Topics topics, DeviceSecrets secrets, IServiceScopeFactory scopes, IAccountNotifier notifier,
    KiwibiMetrics metrics, CatalogCache catalogs, ILogger<CommandSender> logger)
    : PeriodicService(TimeSpan.FromSeconds(5), "Suivi des ordres remis à plus tard", logger), IDeviceCommandSender
{
    public async Task SendAsync(DeviceCommand command, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = command.AccountId;
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is { } device)
            await SendAsync(db, device, command, topics, secrets, mqtt.PublishAsync, stop);
    }

    /// <summary>Chiffre l'ordre pour sa carte et l'envoie.</summary>
    internal static async Task SendAsync(
        KiwibiDbContext db, Device device, DeviceCommand command, Topics topics, DeviceSecrets secrets,
        MessageStore.Publish publish, CancellationToken stop)
    {
        if (device.Bought)
        {
            // Marquée et confiée d'un seul geste : le suivi peut passer au même moment, et elle partirait deux fois.
            await using var transaction = await db.Database.BeginTransactionAsync(stop);
            if (await MarkSentAsync(db, command.Id, stop) == 1 && await Sensors.HomeOrders.SendAsync(db, command, stop)) await transaction.CommitAsync(stop);
            return;
        }
        var topic = topics.Command(device.Id, command.Id.ToString());
        if (secrets.Close(device, topic, command.ToMessage()) is { } closed && await publish(topic, closed, stop))
            await MarkSentAsync(db, command.Id, stop);
    }

    /// <summary>Seulement s'il attendait encore : la réponse de la carte peut déjà être arrivée.</summary>
    private static Task<int> MarkSentAsync(KiwibiDbContext db, Guid id, CancellationToken stop) =>
        db.Commands.Where(c => c.Id == id && c.Status == CommandStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommandStatus.Sent), stop);

    private async Task ExpireAsync(KiwibiDbContext db, DeviceCommand command, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var expired = await db.Commands
            .Where(c => c.Id == command.Id && (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CommandStatus.Expired), stop);
        if (expired == 0) return;   // la carte a répondu entre-temps
        // Un appareil du commerce parti pour de bon ne viendra jamais la chercher.
        await db.HomeOrders.Where(o => o.Id == command.Id).ExecuteDeleteAsync(stop);
        var contract = await db.Devices.Where(d => d.Id == command.DeviceId).Select(d => d.Contract).SingleOrDefaultAsync(stop);
        var order = (await catalogs.GetAsync(stop)).For(contract).FindOrder(command.Type);
        db.Events.Add(DeviceEvent.Of(command, EventType.CommandExpired, command.ExpiresAt, order));
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        metrics.CommandFinished(command.Type, "expired");
    }

    /// <summary>Marque les ordres expirés, et envoie ceux qui attendent alors que leur carte est en ligne.</summary>
    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        var now = DateTimeOffset.UtcNow;
        List<DeviceCommand> open;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            open = await db.Commands.IgnoreQueryFilters().AsNoTracking()
                .Where(c => (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent)
                            && (c.ExpiresAt <= now || (c.Status == CommandStatus.Pending
                                && db.Devices.Any(d => d.Id == c.DeviceId && d.Online))))
                .OrderBy(c => c.CreatedAt).Take(500).ToListAsync(stop);
        }

        var commands = open.ToLookup(c => c.AccountId);
        await EachAccountAsync(scopes, commands.Select(c => c.Key), async (account, own) =>
        {
            var db = own.GetRequiredService<KiwibiDbContext>();
            var ids = commands[account].Select(c => c.DeviceId).Distinct().ToArray();
            var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
            foreach (var command in commands[account])
            {
                if (!devices.TryGetValue(command.DeviceId, out var device)) continue;   // supprimé entre-temps
                if (command.ExpiresAt <= now) await ExpireAsync(db, command, stop);
                else await SendAsync(db, device, command, topics, secrets, mqtt.PublishAsync, stop);
                await notifier.NotifyAsync(account, device.PlaceId, "command", command.DeviceId);
            }
        });
    }
}
