namespace Kiwibi.Core.Service;

public enum HealthLevel { Good, Unknown, Warning, Problem }

/// <summary>Ce qui est surveillé. Gardé en base par son nom.</summary>
public enum HealthSubject { Backups, Disk, Mails, Certificates, Services }

/// <summary>Les sauvegardes d'un jour, telles que les note « backup.sh » : la dernière réussie et la dernière en échec.</summary>
public sealed record BackupMark(DateTimeOffset? DoneAt, DateTimeOffset? FailedAt);

/// <summary>Un certificat présenté à cette adresse. Sans date : l'adresse n'a pas répondu.</summary>
public sealed record CertificateCheck(string Host, DateTimeOffset? EndsAt);

/// <param name="Essential">Sans lui, les clients ne peuvent plus se servir de Kiwibi.</param>
public sealed record ServiceCheck(string Name, bool Answers, bool Essential);

/// <summary>Les envois d'e-mails : des dates, jamais une adresse.</summary>
/// <param name="FailingSince">Le premier échec depuis le dernier envoi réussi.</param>
/// <param name="Connects">Le serveur d'envoi accepte-t-il la connexion en ce moment ? Null : aucun n'est réglé.</param>
public sealed record MailTrack(DateTimeOffset? SentAt, DateTimeOffset? FailedAt, DateTimeOffset? FailingSince, bool? Connects);

/// <summary>Quand un point va bien, mérite un coup d'œil, ou demande une action.</summary>
public static class ServiceHealth
{
    /// <summary>Une par nuit, et deux heures de marge.</summary>
    public static readonly TimeSpan BackupLate = TimeSpan.FromHours(26);
    public static readonly TimeSpan MailsStuck = TimeSpan.FromMinutes(15);
    public const double DiskLow = 0.15, DiskFull = 0.07;
    public const int CertificateSoon = 14, CertificateUrgent = 3;

    /// <param name="days">Vide : « backup.sh » n'a encore rien noté ici, il est peut-être d'une version d'avant.</param>
    public static HealthLevel Backups(IReadOnlyCollection<BackupMark> days, DateTimeOffset now)
    {
        if (days.Count == 0) return HealthLevel.Unknown;
        if (days.Max(d => d.DoneAt) is not { } done || now - done > BackupLate) return HealthLevel.Problem;
        // Une bonne sauvegarde récente, mais la dernière a échoué.
        return days.Max(d => d.FailedAt) > done ? HealthLevel.Warning : HealthLevel.Good;
    }

    /// <summary>Dans combien de jours le disque sera plein, au rythme observé. Null : il ne se remplit pas, ou trop peu de recul.</summary>
    /// <param name="before">La place libre d'il y a <paramref name="days"/> jours.</param>
    public static int? FullInDays(long before, long free, double days) =>
        days >= 7 && before > free ? (int)Math.Min(free / ((before - free) / days), 10_000) : null;

    public static HealthLevel Disk(long free, long total, int? fullInDays = null) => total <= 0 ? HealthLevel.Unknown
        : (double)free / total < DiskFull ? HealthLevel.Problem
        : (double)free / total < DiskLow || fullInDays < 30 ? HealthLevel.Warning : HealthLevel.Good;

    /// <summary>Un message refusé (adresse inconnue) n'est pas une panne : il n'entre pas ici.</summary>
    public static HealthLevel Mails(MailTrack track, DateTimeOffset now)
    {
        if (track.Connects is not { } connects) return HealthLevel.Unknown;
        if (!connects) return HealthLevel.Problem;
        // Il répond, mais les messages échouent : souvent, ou une seule fois.
        if (track.FailingSince is not { } since || now - track.FailedAt > TimeSpan.FromDays(1)) return HealthLevel.Good;
        return track.FailedAt - since >= MailsStuck ? HealthLevel.Problem : HealthLevel.Warning;
    }

    public static HealthLevel Certificates(IReadOnlyCollection<CertificateCheck> checks, DateTimeOffset now)
    {
        if (checks.Count == 0) return HealthLevel.Unknown;
        return checks.Max(c => c.EndsAt is not { } end ? HealthLevel.Warning
            : end - now <= TimeSpan.FromDays(CertificateUrgent) ? HealthLevel.Problem
            : end - now <= TimeSpan.FromDays(CertificateSoon) ? HealthLevel.Warning : HealthLevel.Good);
    }

    public static HealthLevel Services(IReadOnlyCollection<ServiceCheck> checks) => checks.Count == 0 ? HealthLevel.Unknown
        : checks.Max(c => c.Answers ? HealthLevel.Good : c.Essential ? HealthLevel.Problem : HealthLevel.Warning);

    /// <summary>Le pire des deux ; « pas connu » ne cache pas un vrai souci.</summary>
    public static HealthLevel Worst(IEnumerable<HealthLevel> levels) => levels.DefaultIfEmpty(HealthLevel.Unknown).Max();
}

/// <summary>Faut-il écrire aux super administrateurs ? Un e-mail quand un souci se confirme, un par jour, un quand c'est réglé.</summary>
/// <param name="Since">Depuis quand le point demande une action.</param>
/// <param name="ToldAt">Le dernier e-mail de ce souci.</param>
public sealed record HealthIncident(DateTimeOffset Since, DateTimeOffset? ToldAt);

public enum HealthMail { None, Started, Reminder, Over }

public static class HealthIncidents
{
    /// <summary>Une mise à jour coupe un service quelques secondes : elle ne dérange personne.</summary>
    public static readonly TimeSpan Confirmed = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>Le souci tel qu'il est maintenant (null : aucun), et l'e-mail à envoyer.</summary>
    public static (HealthIncident? Now, HealthMail Mail) Next(HealthIncident? open, HealthLevel level, DateTimeOffset now)
    {
        // « Pas connu » ne dit pas que c'est réglé : le souci reste ouvert.
        if (level == HealthLevel.Unknown) return (open, HealthMail.None);
        if (level == HealthLevel.Good) return (null, open?.ToldAt is null ? HealthMail.None : HealthMail.Over);
        open ??= new HealthIncident(now, null);
        if (open.ToldAt is null) return now - open.Since < Confirmed ? (open, HealthMail.None) : (open with { ToldAt = now }, HealthMail.Started);
        return now - open.ToldAt < Every ? (open, HealthMail.None) : (open with { ToldAt = now }, HealthMail.Reminder);
    }
}
