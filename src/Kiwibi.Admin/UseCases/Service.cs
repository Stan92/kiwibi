using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Core.Service;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

public sealed record BackupDayView(DateOnly Day, bool Done, bool Failed);
public sealed record BackupsView(HealthLevel Level, DateTimeOffset? DoneAt, DateTimeOffset? FailedAt, long? Bytes, long? TotalBytes, List<BackupDayView> Days);
public sealed record DiskView(HealthLevel Level, long Free, long Total, int? FullInDays, long DatabaseBytes, long? MemoryUsed, long? MemoryTotal, DateTimeOffset? UpSince);
public sealed record MailCount(int Sent, int Refused, int Failed);
/// <param name="Connects">Null : aucun serveur d'envoi n'est réglé.</param>
public sealed record MailsView(HealthLevel Level, bool? Connects, DateTimeOffset? SentAt, DateTimeOffset? FailedAt, MailCount Today, MailCount Week);
public sealed record CertificatesView(HealthLevel Level, List<CertificateCheck> Items);
public sealed record ServicesView(HealthLevel Level, List<ServiceCheck> Items);
public sealed record IncidentView(HealthSubject Subject, DateTimeOffset Since, bool Told, DateTimeOffset? EndedAt);

/// <param name="Level">Le pire des points.</param>
public sealed record ServiceView(
    DateTimeOffset At, HealthLevel Level, BackupsView Backups, DiskView Disk, MailsView Mails, CertificatesView Certificates, ServicesView Services,
    List<IncidentView> Incidents);

/// <summary>
/// Regarde chaque minute si le serveur va bien, et écrit aux super administrateurs quand un point se dégrade puis quand il
/// est réglé. Le certificat et le serveur d'envoi sont interrogés moins souvent : ils ne changent pas, et sont à d'autres.
/// </summary>
public sealed class ServiceWatcher(IServiceScopeFactory scopes, IServiceProbes probes, TimeProvider clock, ILogger<ServiceWatcher> logger)
    : Kiwibi.Application.Infrastructure.PeriodicService(TimeSpan.FromMinutes(1), "État du service non vérifié", logger)
{
    private static readonly TimeSpan MailsEvery = TimeSpan.FromMinutes(15), CertificatesEvery = TimeSpan.FromHours(1);
    /// <summary>Un service facultatif qui ne répond plus depuis si longtemps a été retiré : il n'est plus surveillé.</summary>
    private static readonly TimeSpan Forgotten = TimeSpan.FromDays(7);
    public const int ShownDays = 14;

    private readonly SemaphoreSlim _one = new(1, 1);
    private (DateTimeOffset At, bool? Connects)? _mails;
    private (DateTimeOffset At, List<CertificateCheck> Items)? _certificates;
    private ServiceView? _last;
    private DateTimeOffset _retryAt;

    protected override Task RunOnceAsync(CancellationToken stop) => LookAsync(clock.GetUtcNow(), stop);

    /// <summary>Le dernier état connu ; vérifié tout de suite s'il n'y en a pas encore.</summary>
    public async Task<ServiceView> LatestAsync(CancellationToken stop) => _last ?? await LookAsync(clock.GetUtcNow(), stop);

    /// <param name="now">L'heure, que les essais font avancer.</param>
    public async Task<ServiceView> LookAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var seen = await db.ServicesSeen.ToDictionaryAsync(s => s.Name, stop);

            var services = Task.WhenAll(probes.Targets.Select(async t => (Target: t, Answers: await probes.AnswersAsync(t, stop))));
            // Ensemble : ce qui ne répond pas fait attendre quelques secondes, une seule fois.
            var mails = _mails is { } m && now - m.At < MailsEvery ? null : probes.MailServerAnswersAsync(stop);
            var certificates = _certificates is { } c && now - c.At < CertificatesEvery ? null
                : Task.WhenAll(probes.Certificates.Select(async a => new CertificateCheck(a.Name, await probes.CertificateEndAsync(a.Host, a.Port, stop))));
            if (certificates is not null) _certificates = (now, [.. await certificates]);
            if (mails is not null) _mails = (now, await mails);

            // La base répond, puisqu'on vient de la lire.
            List<ServiceCheck> checks = [new("database", true, true)];
            foreach (var (target, answers) in await services)
                if (Known(target.Name, answers, target.Essential)) checks.Add(new(target.Name, answers, target.Essential));
            List<CertificateCheck> dates = _certificates!.Value.Items.FindAll(c => Known($"tls:{c.Host}", c.EndsAt is not null, true));

            bool Known(string name, bool answers, bool essential)
            {
                var before = seen.GetValueOrDefault(name);
                if (answers && before is null) db.ServicesSeen.Add(seen[name] = new ServiceSeen { Name = name, At = now });
                else if (answers && now - before!.At > TimeSpan.FromHours(1)) before.At = now;
                return answers || (before is not null && (essential || now - before.At < Forgotten));
            }

            var view = new ServiceView(now, HealthLevel.Unknown,
                await BackupsAsync(db, now, stop), await DiskAsync(db, now, stop), await MailsAsync(db, now, stop),
                new(ServiceHealth.Certificates(dates, now), dates), new(ServiceHealth.Services(checks), checks), []);
            view = view with
            {
                Level = ServiceHealth.Worst([view.Backups.Level, view.Disk.Level, view.Mails.Level, view.Certificates.Level, view.Services.Level]),
            };
            await db.SaveChangesAsync(stop);
            await FollowAsync(scope.ServiceProvider, db, view, now, stop);
            return _last = view with
            {
                Incidents = await db.ServiceIncidents.AsNoTracking().Where(i => i.EndedAt == null || i.EndedAt - i.Since >= HealthIncidents.Confirmed)
                    .OrderByDescending(i => i.Since).Take(10).Select(i => new IncidentView(i.Subject, i.Since, i.ToldAt != null, i.EndedAt)).ToListAsync(stop),
            };
        }
        finally { _one.Release(); }
    }

    private static async Task<BackupsView> BackupsAsync(AdminDbContext db, DateTimeOffset now, CancellationToken stop)
    {
        var last = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);   // l'heure du serveur peut être en avance
        var days = await db.BackupDays.Where(d => d.Day > last.AddDays(-ShownDays - 2)).OrderBy(d => d.Day).ToListAsync(stop);
        // Aucune ces deux dernières semaines, mais il y en a déjà eu : elles se sont arrêtées.
        if (days.Count == 0) days = await db.BackupDays.OrderByDescending(d => d.Day).Take(1).ToListAsync(stop);
        var done = days.Where(d => d.DoneAt is not null).MaxBy(d => d.DoneAt);
        var shown = new List<BackupDayView>();
        if (days.Count > 0)
            for (var day = days[^1].Day > last.AddDays(-1) ? last : last.AddDays(-1); shown.Count < ShownDays && day >= days[0].Day; day = day.AddDays(-1))
                shown.Insert(0, new(day, days.Exists(d => d.Day == day && d.DoneAt is not null), days.Exists(d => d.Day == day && d.FailedAt is not null)));
        return new(ServiceHealth.Backups(days.ConvertAll(d => new BackupMark(d.DoneAt, d.FailedAt)), now),
            done?.DoneAt, days.Max(d => d.FailedAt), done?.Bytes, done?.TotalBytes, shown);
    }

    private async Task<DiskView> DiskAsync(AdminDbContext db, DateTimeOffset now, CancellationToken stop)
    {
        var machine = probes.Machine(now);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var days = await db.DiskDays.Where(d => d.Day >= today.AddDays(-30)).OrderBy(d => d.Day).ToListAsync(stop);
        if (days.Find(d => d.Day == today) is { } same) same.Free = machine.Free;
        else
        {
            await db.DiskDays.Where(d => d.Day < today.AddDays(-60)).ExecuteDeleteAsync(stop);
            db.DiskDays.Add(new DiskDay { Day = today, Free = machine.Free });
        }
        var full = days.Count == 0 ? null : ServiceHealth.FullInDays(days[0].Free, machine.Free, today.DayNumber - days[0].Day.DayNumber);
        var size = await db.Database.SqlQuery<long>($"""SELECT pg_database_size(current_database()) AS "Value" """).SingleAsync(stop);
        return new(ServiceHealth.Disk(machine.Free, machine.Total, full), machine.Free, machine.Total, full, size, machine.MemoryUsed, machine.MemoryTotal, machine.UpSince);
    }

    private async Task<MailsView> MailsAsync(AdminDbContext db, DateTimeOffset now, CancellationToken stop)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var days = await db.MailDays.Where(d => d.Day > today.AddDays(-7)).OrderByDescending(d => d.Day).ToListAsync(stop);
        var connects = _mails!.Value.Connects;
        // Des échecs peuvent durer d'un jour à l'autre : jusqu'au dernier jour où un e-mail est parti après eux.
        DateTimeOffset? failing = null;
        foreach (var day in days)
        {
            if (day.FailingSince is { } since) failing = since;
            if (day.SentAt is not null) break;
        }
        var (sent, failed) = (days.Max(d => d.SentAt), days.Max(d => d.FailedAt));
        MailCount Count(IEnumerable<Kiwibi.Application.Domain.MailDay> some) => new(some.Sum(d => d.Sent), some.Sum(d => d.Refused), some.Sum(d => d.Failed));
        return new(ServiceHealth.Mails(new(sent, failed, failing, connects), now), connects, sent, failed, Count(days.Where(d => d.Day == today)), Count(days));
    }

    /// <summary>Ouvre, rappelle ou ferme les soucis, et prévient. Un e-mail qui ne part pas sera réessayé au passage suivant.</summary>
    private async Task FollowAsync(IServiceProvider services, AdminDbContext db, ServiceView view, DateTimeOffset now, CancellationToken stop)
    {
        var open = await db.ServiceIncidents.Where(i => i.EndedAt == null).ToListAsync(stop);
        foreach (var (subject, level) in new[]
                 {
                     (HealthSubject.Backups, view.Backups.Level), (HealthSubject.Disk, view.Disk.Level), (HealthSubject.Certificates, view.Certificates.Level),
                     (HealthSubject.Services, view.Services.Level),
                     // Un seul e-mail en échec se lit sur la page, sans déranger personne.
                     (HealthSubject.Mails, view.Mails.Level == HealthLevel.Warning ? HealthLevel.Good : view.Mails.Level),
                 })
        {
            var row = open.Find(i => i.Subject == subject);
            var (next, mail) = HealthIncidents.Next(row is null ? null : new(row.Since, row.ToldAt), level, now);
            // Personne n'a pu l'apprendre tant que les e-mails ne partaient pas : on le dit une fois rétabli.
            if (subject == HealthSubject.Mails && next is null && row is not null && now - row.Since >= HealthIncidents.Confirmed) mail = HealthMail.Over;
            if (next is not null && row is null) db.ServiceIncidents.Add(row = new ServiceIncident { Subject = subject, Since = next.Since });
            if (next is null && row is not null) row.EndedAt = now;
            await db.SaveChangesAsync(stop);
            // Le serveur d'envoi ne répond pas : inutile d'essayer. Il refuse : pas plus d'un essai tous les quarts d'heure.
            if (mail == HealthMail.None || view.Mails.Connects != true || now < _retryAt) continue;
            if (!await TellAsync(services, db, mail, subject, stop))
            {
                _retryAt = now + MailsEvery;
                continue;
            }
            row!.ToldAt = now;
            await db.SaveChangesAsync(stop);
        }
    }

    private static async Task<bool> TellAsync(IServiceProvider services, AdminDbContext db, HealthMail mail, HealthSubject subject, CancellationToken stop)
    {
        if (services.GetService<OperatorMails>() is not { } mails) return false;
        var told = false;
        var people = await db.Users.AsNoTracking().Where(o => o.Role == OperatorRole.SuperAdministrator && o.TwoFactorChosen).ToListAsync(stop);
        // Tous l'ont coupé : il n'y a personne à prévenir, donc rien à réessayer.
        if (people.Count > 0 && !people.Exists(p => p.ServiceMails)) return true;
        foreach (var person in people.Where(p => p.ServiceMails))
            told |= await mails.ServiceAsync(person, mail, subject, stop);
        return told;
    }
}

/// <summary>Un e-mail d'essai à soi-même.</summary>
public sealed record TryMail;

public sealed class TryMailHandler(AdminDbContext db, CurrentOperator current, IServiceProvider services) : ICommandHandler<TryMail, Done>
{
    public async Task<Result<Done>> HandleAsync(TryMail command, CancellationToken stop)
    {
        if (services.GetService<OperatorMails>() is not { } mails) return Error.Invalid(T("Aucun serveur d'envoi d'e-mails n'est réglé."));
        var person = await db.Users.AsNoTracking().SingleAsync(o => o.Id == current.Id, stop);
        return await mails.TryAsync(person, stop) ? new Done() : Error.Invalid(T("L'e-mail d'essai n'est pas parti : le serveur d'envoi ne l'a pas accepté."));
    }
}
