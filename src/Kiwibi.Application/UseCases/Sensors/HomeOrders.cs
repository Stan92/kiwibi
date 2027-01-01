using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>Confie à la porte une commande pour un appareil Zigbee, dans les mots de Zigbee2MQTT.</summary>
internal static class HomeOrders
{
    /// <summary>Faux : rien n'est parti, la commande attend jusqu'à son expiration.</summary>
    public static async Task<bool> SendAsync(KiwibiDbContext db, DeviceCommand command, CancellationToken stop)
    {
        if (await db.ZigbeeThings.AsNoTracking().SingleOrDefaultAsync(t => t.DeviceId == command.DeviceId && !t.Gone, stop) is not { } thing
            || await db.Sensors.Where(s => s.Id == thing.HomeId && !s.Suspended).Select(s => s.HomeTopic).SingleOrDefaultAsync(stop) is not { } root
            || Target(thing.Said, command) is not var (target, code)
            || ZigbeeWords.Write(target, code, command.Data.GetValueOrDefault("value") ?? "") is not { } payload) return false;
        // Renvoyée par le suivi : une seule ligne par commande.
        if (await db.HomeOrders.AnyAsync(o => o.Id == command.Id, stop)) return true;
        db.HomeOrders.Add(new HomeOrder
        {
            Id = command.Id, AccountId = command.AccountId, HomeId = thing.HomeId, ExpiresAt = command.ExpiresAt, Payload = payload,
            // Par son adresse Zigbee, vérifiée à la lecture de la liste : un nom pourrait contenir « /../ » ou « + ».
            Topic = $"{root}/{thing.Ieee}/set",
        });
        await db.SaveChangesAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, SensorChannels.Orders, [thing.HomeId], stop);
        return true;
    }

    /// <summary>L'ampoule ou la prise visée, et le réglage : « light.brightness » pour « light_1 ».</summary>
    public static (ZigbeeSwitch Target, string Code)? Target(ZigbeeDevice said, DeviceCommand command)
    {
        if (Elements.Split(command.Type) is not var (_, code)) return null;
        var id = command.Data.GetValueOrDefault(Elements.DataKey);
        return ZigbeeWords.Named(said.Switches).FirstOrDefault(s => s.Id == id).Switch is { } target ? (target, code) : null;
    }
}
