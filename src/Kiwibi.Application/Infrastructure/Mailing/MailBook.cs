using Kiwibi.Application.Infrastructure.Persistence;
using Npgsql;

namespace Kiwibi.Application.Infrastructure.Mailing;

public enum MailOutcome { Sent, Refused, Failed }

/// <summary>Compte les e-mails partis, refusés et en échec. Ne pas pouvoir compter n'empêche jamais un envoi.</summary>
public sealed class MailBook(DatabaseConnection database, TimeProvider clock, ILogger<MailBook> logger)
{
    public async Task NoteAsync(MailOutcome outcome, CancellationToken stop)
    {
        var (sent, refused, failed) = (outcome == MailOutcome.Sent, outcome == MailOutcome.Refused, outcome == MailOutcome.Failed);
        try
        {
            await using var connection = new NpgsqlConnection(database.Value);
            await connection.OpenAsync(stop);
            await using var command = new NpgsqlCommand("""
                INSERT INTO "MailDays" ("Day", "Sent", "Refused", "Failed", "SentAt", "FailedAt", "FailingSince")
                VALUES (@day, @sent, @refused, @failed, CASE WHEN @sent = 1 THEN @now END, CASE WHEN @failed = 1 THEN @now END, CASE WHEN @failed = 1 THEN @now END)
                ON CONFLICT ("Day") DO UPDATE SET
                    "Sent" = "MailDays"."Sent" + @sent, "Refused" = "MailDays"."Refused" + @refused, "Failed" = "MailDays"."Failed" + @failed,
                    "SentAt" = COALESCE(EXCLUDED."SentAt", "MailDays"."SentAt"), "FailedAt" = COALESCE(EXCLUDED."FailedAt", "MailDays"."FailedAt"),
                    "FailingSince" = CASE WHEN @sent = 1 THEN NULL ELSE COALESCE("MailDays"."FailingSince", EXCLUDED."FailingSince") END
                """, connection);
            var now = clock.GetUtcNow();
            command.Parameters.AddWithValue("day", DateOnly.FromDateTime(now.UtcDateTime));
            command.Parameters.AddWithValue("sent", sent ? 1 : 0);
            command.Parameters.AddWithValue("refused", refused ? 1 : 0);
            command.Parameters.AddWithValue("failed", failed ? 1 : 0);
            command.Parameters.AddWithValue("now", now);
            await command.ExecuteNonQueryAsync(stop);
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            logger.LogWarning("E-mail non compté : {Reason}", e.Message);
        }
    }
}
