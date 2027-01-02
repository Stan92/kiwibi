using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>La chaîne de connexion de l'application à la base, mot de passe compris : de quoi écouter un canal.</summary>
public sealed record DatabaseConnection(string Value);

/// <summary>
/// Kiwibi, son administration et son bac à sable se préviennent par des canaux de PostgreSQL : celui qui enregistre envoie un signal
/// après sa sauvegarde, l'autre l'écoute (<see cref="DatabaseListener"/>). Aucun des deux ne relit la base pour
/// savoir si quelque chose a changé.
/// </summary>
public static class DatabaseSignals
{
    /// <summary>Kiwibi prévient l'administration qu'un compte a changé (identifiant du compte, ou vide).</summary>
    public const string Support = "kiwibi_support";
    /// <summary>L'administration prévient Kiwibi qu'une annonce a changé (identifiant de l'annonce).</summary>
    public const string Announcements = "kiwibi_announcements";
    /// <summary>L'administration prévient Kiwibi qu'une demande attend (identifiant de la demande).</summary>
    public const string SupportRequests = "kiwibi_support_requests";
    /// <summary>L'administration prévient Kiwibi que le catalogue a changé (code changé).</summary>
    public const string Catalog = "kiwibi_catalog";
    /// <summary>L'administration prévient Kiwibi que les seuils de l'état du parc ont changé.</summary>
    public const string Fleet = "kiwibi_fleet";
    /// <summary>L'administration prévient Kiwibi que la liste des appareils compatibles a changé.</summary>
    public const string Compatible = "kiwibi_compatible";
    /// <summary>Kiwibi prévient le bac à sable qu'un de ses espaces a été effacé depuis Kiwibi (identifiant du compte).</summary>
    public const string Sandbox = "kiwibi_sandbox";

    public static Task SendAsync(DatabaseFacade database, string channel, IEnumerable<string> payloads, CancellationToken stop) =>
        database.ExecuteSqlAsync(Sql(channel, payloads), stop);

    public static void Send(DatabaseFacade database, string channel, IEnumerable<string> payloads) =>
        database.ExecuteSql(Sql(channel, payloads));

    private static FormattableString Sql(string channel, IEnumerable<string> payloads) =>
        $"SELECT pg_notify({channel}, payload) FROM unnest({payloads.ToArray()}) AS payload";
}

/// <summary>
/// Écoute un canal de <see cref="DatabaseSignals"/>, et se reconnecte seule si la base est coupée. Après chaque
/// (re)connexion, <see cref="CatchUpAsync"/> rattrape ce qui a pu être manqué pendant la coupure.
/// </summary>
public abstract class DatabaseListener(DatabaseConnection connection, string channel, ILogger logger) : BackgroundService
{
    /// <summary>Un signal reçu. Appelé un par un, dans l'ordre d'arrivée.</summary>
    protected abstract Task OnSignalAsync(string payload, CancellationToken stop);

    protected abstract Task CatchUpAsync(CancellationToken stop);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var link = new NpgsqlConnection(connection.Value);
                var received = new System.Collections.Concurrent.ConcurrentQueue<string>();
                link.Notification += (_, e) => received.Enqueue(e.Payload);
                await link.OpenAsync(stoppingToken);
                await using (var listen = new NpgsqlCommand($"LISTEN {channel}", link)) await listen.ExecuteNonQueryAsync(stoppingToken);
                await CatchUpAsync(stoppingToken);
                while (true)
                {
                    // Les signaux arrivent pendant l'attente, sur ce même fil : ils sont traités ensuite, hors de Npgsql.
                    await link.WaitAsync(stoppingToken);
                    while (received.TryDequeue(out var payload)) await OnSignalAsync(payload, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception e)
            {
                logger.LogWarning("Écoute du canal {Channel} coupée : {Reason}", channel, e.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { });
            }
        }
    }
}
