using Npgsql;

namespace Kiwibi.Simulator;

/// <summary>
/// Met au repos ce qu'une série d'essais a laissé dans sa base : chaque parcours crée son compte et ne le retire pas ;
/// sans cela, le serveur surveille à chaque passage des centaines d'anciennes règles, et les alertes attendues arrivent tard.
/// </summary>
public static class TestDatabase
{
    private static readonly string[] Watched = ["AlertRules", "Scenarios", "Schedules"];

    public static async Task<int> RestAsync(string host, int port, string user, string password, string database, CancellationToken stop = default)
    {
        if (!database.EndsWith("e2e", StringComparison.Ordinal)) throw new ArgumentException($"« {database} » n'est pas une base d'essai.", nameof(database));
        await using var source = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
        {
            Host = host, Port = port, Username = user, Password = password, Database = database,
        });
        var rested = 0;
        foreach (var table in Watched)
        {
            await using var rest = source.CreateCommand($"""UPDATE "{table}" SET "Enabled" = false WHERE "Enabled" """);
            rested += await rest.ExecuteNonQueryAsync(stop);
        }
        return rested;
    }
}
