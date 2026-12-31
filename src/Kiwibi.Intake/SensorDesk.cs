using System.Security.Cryptography;
using Kiwibi.Core.Sensors;
using Microsoft.Extensions.Logging;
using Npgsql;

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
        await using var find = database.CreateCommand("""SELECT "Id", "PasswordHash" FROM intake."SensorAccess" WHERE "UserName" = $1""");
        find.Parameters.AddWithValue(name);
        await using var row = await find.ExecuteReaderAsync(stop);
        if (!await row.ReadAsync(stop)) return null;
        var hash = row.GetFieldValue<byte[]>(1);
        return CryptographicOperations.FixedTimeEquals(SensorCredentials.Hash(password), hash)
            ? new SensorAccess(row.GetString(0), Stamp: Convert.ToHexString(hash)) : null;
    }

    public async Task<IReadOnlyDictionary<string, string>> StampsAsync(IReadOnlyCollection<string> ids, CancellationToken stop)
    {
        await using var read = database.CreateCommand("""SELECT "Id", "PasswordHash" FROM intake."SensorAccess" WHERE "Id" = ANY($1)""");
        read.Parameters.AddWithValue(ids.ToArray());
        await using var rows = await read.ExecuteReaderAsync(stop);
        var stamps = new Dictionary<string, string>();
        while (await rows.ReadAsync(stop)) stamps[rows.GetString(0)] = Convert.ToHexString(rows.GetFieldValue<byte[]>(1));
        return stamps;
    }

    public async Task KeepAsync(RawMessage message, CancellationToken stop)
    {
        await using var keep = database.CreateCommand("SELECT intake.keep_message($1, $2, $3, $4, $5)");
        keep.Parameters.AddWithValue(message.AccessId);
        keep.Parameters.AddWithValue(message.ReceivedAt);
        keep.Parameters.AddWithValue(message.ClientName.Replace('\0', '?'));
        keep.Parameters.AddWithValue(message.Topic.Replace('\0', '?'));
        keep.Parameters.AddWithValue(message.Payload);
        if (await keep.ExecuteScalarAsync(stop) is not true) throw new InvalidOperationException("Cet accès n'existe plus.");
    }
}

/// <summary>Écoute les changements d'accès annoncés par Kiwibi, et les fait revérifier à la porte.</summary>
public sealed class AccessWatcher(NpgsqlDataSource database, SensorDoor door, ILogger<AccessWatcher> logger)
{
    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var link = await database.OpenConnectionAsync(stop);
                var changed = new Queue<string>();
                link.Notification += (_, e) => changed.Enqueue(e.Payload);
                await using (var listen = new NpgsqlCommand($"LISTEN {SensorChannels.Access}", link)) await listen.ExecuteNonQueryAsync(stop);
                // Ce qui a changé pendant une coupure n'a été annoncé à personne.
                await door.RecheckAsync(null, stop);
                while (true)
                {
                    await link.WaitAsync(stop);
                    while (changed.TryDequeue(out var id)) await door.RecheckAsync(id.Length == 0 ? null : id, stop);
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
}
