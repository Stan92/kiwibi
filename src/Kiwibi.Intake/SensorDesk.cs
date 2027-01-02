using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Kiwibi.Core.Sensors;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Kiwibi.Intake;

/// <summary>Une commande à écrire à un appareil du commerce.</summary>
public sealed record SensorOrder(Guid Id, string Topic, byte[] Payload, DateTimeOffset ExpiresAt);

/// <summary>
/// Les accès et les messages, dans la base de Kiwibi. Le rôle de la porte n'a aucun droit sur les tables : il lit la vue des
/// accès, et appelle quelques fonctions.
/// </summary>
public sealed class SensorDesk(NpgsqlDataSource database) : ISensorAccesses, IRawMessages
{
    public async Task<SensorAccess?> FindAsync(string name, byte[] password, CancellationToken stop)
    {
        if (name.Contains('\0')) return null;   // PostgreSQL refuse ce caractère
        await using var find = database.CreateCommand("""SELECT "Id", "PasswordHash", "Home", "Commanded", "Relay" FROM intake."SensorAccess" WHERE "UserName" = $1""");
        find.Parameters.AddWithValue(name);
        await using var row = await find.ExecuteReaderAsync(stop);
        if (!await row.ReadAsync(stop)) return null;
        var hash = row.GetFieldValue<byte[]>(1);
        if (!CryptographicOperations.FixedTimeEquals(SensorCredentials.Hash(password), hash)) return null;
        var (home, commanded) = (row.GetBoolean(2), row.GetBoolean(3));
        // Une seule liaison par maison : les commandes ne vont qu'à elle.
        return new SensorAccess(row.GetString(0), home ? 1 : 3, Stamp(hash, commanded), home, commanded, row.GetBoolean(4));
    }

    /// <summary>Cherchée par son empreinte : rien de la clé ne se devine au temps de réponse.</summary>
    public async Task<SensorAccess?> FindByKeyAsync(string key, CancellationToken stop)
    {
        await using var find = database.CreateCommand("""SELECT "Id" FROM intake."SensorAccess" WHERE "KeyHash" = $1 AND NOT "Home" AND NOT "Relay" """);
        find.Parameters.AddWithValue(SensorCredentials.Hash(key));
        return await find.ExecuteScalarAsync(stop) is string id ? new SensorAccess(id) : null;
    }

    public async Task<IReadOnlyDictionary<string, string>> StampsAsync(IReadOnlyCollection<string> ids, CancellationToken stop)
    {
        await using var read = database.CreateCommand("""SELECT "Id", "PasswordHash", "Commanded" FROM intake."SensorAccess" WHERE "Id" = ANY($1)""");
        read.Parameters.AddWithValue(ids.ToArray());
        await using var rows = await read.ExecuteReaderAsync(stop);
        var stamps = new Dictionary<string, string>();
        while (await rows.ReadAsync(stop)) stamps[rows.GetString(0)] = Stamp(rows.GetFieldValue<byte[]>(1), rows.GetBoolean(2));
        return stamps;
    }

    private static string Stamp(byte[] hash, bool commanded) => $"{Convert.ToHexString(hash)}/{commanded}";

    /// <summary>
    /// Réserve les commandes encore valables qui attendent pour cet accès. Réservée, une commande ne sera plus donnée à personne :
    /// si ce programme s'arrête là, nul ne sait si elle est partie, et elle expire.
    /// </summary>
    public async Task<List<SensorOrder>> ClaimOrdersAsync(string access, CancellationToken stop)
    {
        await using var claim = database.CreateCommand("SELECT id, topic, payload, expires FROM intake.claim_orders($1)");
        claim.Parameters.AddWithValue(access);
        await using var rows = await claim.ExecuteReaderAsync(stop);
        var orders = new List<SensorOrder>();
        while (await rows.ReadAsync(stop)) orders.Add(new(rows.GetGuid(0), rows.GetString(1), Encoding.UTF8.GetBytes(rows.GetString(2)), rows.GetFieldValue<DateTimeOffset>(3)));
        return orders;
    }

    /// <summary>Efface une commande réservée ou, si rien n'est parti, la remet en attente.</summary>
    public async Task SettleOrderAsync(string access, Guid order, bool over, CancellationToken stop)
    {
        await using var settle = database.CreateCommand("SELECT intake.settle_order($1, $2, $3)");
        settle.Parameters.AddWithValue(access);
        settle.Parameters.AddWithValue(order);
        settle.Parameters.AddWithValue(over);
        await settle.ExecuteNonQueryAsync(stop);
    }

    public async Task<KeptAs[]> KeepAsync(IReadOnlyList<RawMessage> messages, CancellationToken stop)
    {
        if (messages.Count == 0) return [];
        await using var link = await database.OpenConnectionAsync(stop);
        // Un paquet Npgsql sans transaction ouverte en est une à lui seul : tout est écrit, ou rien.
        await using var all = new NpgsqlBatch(link);
        foreach (var message in messages)
            all.BatchCommands.Add(new NpgsqlBatchCommand("SELECT intake.keep($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)")
            {
                Parameters =
                {
                    new() { Value = message.AccessId }, new() { Value = message.ReceivedAt }, Text(message.ClientName), Text(message.Topic), new() { Value = message.Payload },
                    new() { Value = (object?)message.MeasuredAt?.ToUniversalTime() ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz },
                    Text(message.SendNumber), Text(message.Number), Text(message.Name), Text(message.Model),
                },
            });
        var kept = new List<KeptAs>(messages.Count);
        await using var rows = await all.ExecuteReaderAsync(stop);
        do
        {
            await rows.ReadAsync(stop);
            kept.Add(Enum.Parse<KeptAs>(rows.GetString(0), ignoreCase: true));
        }
        while (await rows.NextResultAsync(stop));
        return [.. kept];
    }

    /// <summary>PostgreSQL refuse le caractère nul.</summary>
    private static NpgsqlParameter Text(string? value) => new() { Value = (object?)value?.Replace('\0', '?') ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };
}

/// <summary>Écoute ce qu'annonce Kiwibi : un accès changé, que la porte revérifie, et des commandes pour une maison ou une prise, qu'elle lui écrit.</summary>
public sealed class AccessWatcher(NpgsqlDataSource database, SensorDesk desk, SensorDoor door, ILogger<AccessWatcher> logger)
{
    /// <summary>Par accès : « allumer » puis « éteindre » partent dans cet ordre.</summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _delivering = [];
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    public async Task RunAsync(CancellationToken stop)
    {
        // Revenu après une coupure : ce qui l'attend, et qui vaut encore.
        door.Listening = access => _ = DeliverAsync(access, stop);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var link = await database.OpenConnectionAsync(stop);
                var changed = new Queue<(string Channel, string Id)>();
                link.Notification += (_, e) => changed.Enqueue((e.Channel, e.Payload));
                await using (var listen = new NpgsqlCommand($"LISTEN {SensorChannels.Access}; LISTEN {SensorChannels.Orders}", link)) await listen.ExecuteNonQueryAsync(stop);
                // Ce qui a changé pendant une coupure n'a été annoncé à personne.
                await door.RecheckAsync(null, stop);
                foreach (var access in door.Listeners()) _ = DeliverAsync(access, stop);
                while (true)
                {
                    await link.WaitAsync(stop);
                    while (changed.TryDequeue(out var change))
                    {
                        if (change.Channel == SensorChannels.Access) await door.RecheckAsync(change.Id.Length == 0 ? null : change.Id, stop);
                        // Sans attendre : une maison lente ne retarde pas les autres.
                        else _ = DeliverAsync(change.Id, stop);
                    }
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
            catch (Exception e)
            {
                logger.LogWarning("Les changements d'accès ne sont plus suivis : {Reason}", e.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), stop).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
    }

    private async Task DeliverAsync(string access, CancellationToken stop)
    {
        var turn = _delivering.GetOrAdd(access, _ => new SemaphoreSlim(1));
        var mine = false;
        try
        {
            await turn.WaitAsync(stop);
            mine = true;
            var absent = false;
            foreach (var order in await desk.ClaimOrdersAsync(access, stop))
            {
                // La précédente a pu prendre son temps : celle-ci ne vaut peut-être plus rien.
                var over = order.ExpiresAt <= DateTimeOffset.UtcNow;
                // Une seule pas partie, et les suivantes attendent avec elle : « éteindre » ne doit pas passer avant « allumer ».
                if (!over && !absent)
                {
                    absent = await door.SendAsync(access, order.Topic, order.Payload, stop) == Delivery.Absent;
                    if (absent) logger.LogInformation("Commande remise en attente : l'accès {Access} n'écoute pas", access);
                }
                // Même pendant l'arrêt : c'est ce qui dit à la prochaine porte si elle peut l'envoyer.
                using var wait = new CancellationTokenSource(Patience);
                await desk.SettleOrderAsync(access, order.Id, over || !absent, wait.Token);
            }
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { logger.LogWarning("Commandes de l'accès {Access} pas parties : {Reason}", access, e.Message); }
        catch (Exception) { /* arrêt demandé */ }
        finally { if (mine) turn.Release(); }
    }
}
