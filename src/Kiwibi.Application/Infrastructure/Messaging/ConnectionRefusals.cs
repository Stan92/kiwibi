using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>
/// Compte les connexions refusées par Mosquitto, carte par carte et heure par heure, et les écrit toutes les
/// 30 secondes. Un identifiant qui n'est pas celui d'un appareil est écarté par la base ; la mémoire est bornée,
/// pour qu'un inconnu qui essaie des milliers d'identifiants ne la remplisse pas.
/// </summary>
public sealed class ConnectionRefusals(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ConnectionRefusals> logger)
    : PeriodicService(TimeSpan.FromSeconds(30), "Connexions refusées non notées", logger)
{
    private const int MaxPending = 10_000, MaxId = 20;

    private sealed class Tally(DateTimeOffset at)
    {
        public int Count;
        public DateTimeOffset First = at, Last = at;
    }

    // Un seul verrou pour noter et pour vider : sans lui, un refus noté pendant que le compteur part vers la base
    // pouvait tomber dans l'ancien, déjà relu, et se perdre.
    private readonly Lock _gate = new();
    private Dictionary<(string Device, DateTimeOffset Hour), Tally> _pending = new();

    /// <summary>Une connexion refusée, lue dans le journal de Mosquitto.</summary>
    public void Note(string client)
    {
        if (client.Length > MaxId) return;
        var now = clock.GetUtcNow();
        var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        lock (_gate)
        {
            if (!_pending.TryGetValue((client, hour), out var tally))
            {
                if (_pending.Count >= MaxPending) return;
                _pending[(client, hour)] = tally = new Tally(now);
            }
            tally.Count++;
            tally.Last = now;
        }
    }

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        Dictionary<(string Device, DateTimeOffset Hour), Tally> taken;
        lock (_gate)
        {
            if (_pending.Count == 0) return;
            (taken, _pending) = (_pending, new());
        }
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        foreach (var ((device, hour), tally) in taken)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "ConnectionRefusals" ("DeviceId", "At", "Count", "FirstAt", "LastAt")
                SELECT {device}, {hour}, {tally.Count}, {tally.First}, {tally.Last}
                WHERE EXISTS (SELECT 1 FROM "Devices" WHERE "Id" = {device})
                ON CONFLICT ("DeviceId", "At") DO UPDATE SET
                    "Count" = "ConnectionRefusals"."Count" + EXCLUDED."Count",
                    "LastAt" = GREATEST("ConnectionRefusals"."LastAt", EXCLUDED."LastAt")
                """, stop);
    }
}
