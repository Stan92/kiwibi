using System.Security.Cryptography;
using System.Text;
using Kiwibi.Core.Sensors;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Kiwibi.Intake;

/// <summary>
/// Les accès et les messages, dans la base de Kiwibi. Le rôle de la porte n'y a que deux droits : lire la vue des accès, et
/// appeler la fonction qui garde un message.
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

    /// <summary>Les commandes qui attendent pour cet accès. Elles sont effacées : ce qui n'est pas écrit maintenant est perdu.</summary>
    public async Task<List<(string Topic, byte[] Payload)>> TakeOrdersAsync(string access, CancellationToken stop)
    {
        await using var take = database.CreateCommand("SELECT topic, payload FROM intake.take_orders($1)");
        take.Parameters.AddWithValue(access);
        await using var rows = await take.ExecuteReaderAsync(stop);
        var orders = new List<(string, byte[])>();
        while (await rows.ReadAsync(stop)) orders.Add((rows.GetString(0), Encoding.UTF8.GetBytes(rows.GetString(1))));
        return orders;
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
    public async Task RunAsync(CancellationToken stop)
    {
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
        try
        {
            foreach (var (topic, payload) in await desk.TakeOrdersAsync(access, stop))
                if (!await door.SendAsync(access, topic, payload, stop)) logger.LogInformation("Commande perdue : l'accès {Access} n'écoute pas", access);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { logger.LogWarning("Commandes de l'accès {Access} pas parties : {Reason}", access, e.Message); }
        catch (OperationCanceledException) { }
    }
}
