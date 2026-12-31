using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kiwibi.Application.Domain;

/// <summary>Les e-mails d'un jour (UTC), Kiwibi et l'administration ensemble. Des nombres, jamais une adresse.</summary>
public sealed class MailDay
{
    public DateOnly Day { get; set; }
    public int Sent { get; set; }
    /// <summary>Que le serveur d'envoi n'acceptera jamais : une adresse inconnue, pas une panne.</summary>
    public int Refused { get; set; }
    public int Failed { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    /// <summary>Le premier échec depuis le dernier envoi réussi de ce jour ; null si le dernier a réussi.</summary>
    public DateTimeOffset? FailingSince { get; set; }
}

/// <summary>Les sauvegardes d'un jour (à l'heure du serveur), écrites par « deploy/backup.sh ».</summary>
public sealed class BackupDay
{
    public DateOnly Day { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    /// <summary>La dernière réussie, et toutes celles qui sont gardées, en octets.</summary>
    public long? Bytes { get; set; }
    public long? TotalBytes { get; set; }
}

/// <summary>Une ligne par jour : ce ne sont pas des journaux, il n'y a rien à découper par mois.</summary>
public static class ServiceDays
{
    public static void Map(EntityTypeBuilder<MailDay> e) => e.ToTable("MailDays").HasKey(d => d.Day);
    public static void Map(EntityTypeBuilder<BackupDay> e) => e.ToTable("BackupDays").HasKey(d => d.Day);
}
