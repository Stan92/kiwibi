using System.Diagnostics;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Core.Announcements;
using Kiwibi.Core.Service;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="Level">Null : rien n'a été vérifié ce jour-là.</param>
public sealed record StatusDayView(DateOnly Day, StatusLevel? Level, double? Uptime);
public sealed record PublicServiceView(PublicService Service, StatusLevel Level, double? Uptime, List<StatusDayView> Days);
public sealed record StatusNotice(AnnouncementKind Kind, AnnouncementState State, string Text, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Tout ce que dit la page d'état publique : rien sur les clients, ni sur le serveur.</summary>
/// <param name="At">La dernière vérification ; null juste après un démarrage.</param>
public sealed record PublicStatusView(DateTimeOffset? At, StatusLevel Level, List<PublicServiceView> Services, List<StatusNotice> Notices);

/// <summary>
/// La page d'état publique : vérifie chaque minute ce dont les clients se servent, et en compte les pannes par jour. Tout
/// est gardé en mémoire, et la base n'en est qu'une copie : la page répond encore quand la base ne répond plus.
/// </summary>
public sealed class PublicStatusBoard(IServiceScopeFactory scopes, IServiceProbes probes, TimeProvider clock, ILogger<PublicStatusBoard> logger)
    : Kiwibi.Application.Infrastructure.PeriodicService(TimeSpan.FromMinutes(1), "Page d'état non vérifiée", logger)
{
    public const int ShownDays = 90;
    private static readonly TimeSpan NoticesKept = TimeSpan.FromDays(30);
    /// <summary>Le serveur d'envoi est à un autre : il verrait mal une connexion par minute. En panne, il est suivi de plus près.</summary>
    private static readonly TimeSpan MailsEvery = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<PublicService, List<StatusCheck>> _checks = [];
    private readonly HashSet<StatusDay> _unsaved = [];
    private Dictionary<(PublicService Service, DateOnly Day), StatusDay>? _days;
    private StatusRules _rules = StatusRules.Default;
    private List<Announcement> _notices = [];
    private volatile bool _stale = true;
    private DateTimeOffset _mailsAt = DateTimeOffset.MinValue;
    private volatile PublicStatusView _view = new(null, StatusLevel.Good, [], []);

    /// <summary>La dernière vérification : en mémoire, sans rien demander à personne.</summary>
    public PublicStatusView Latest => _view;

    /// <summary>Une annonce ou les seuils ont changé : ils sont relus, et la page le dit tout de suite.</summary>
    public async Task ChangedAsync(CancellationToken stop)
    {
        _stale = true;
        await _one.WaitAsync(stop);
        try
        {
            await ReadAsync(clock.GetUtcNow(), stop);
            _view = View(_view.At, clock.GetUtcNow());
        }
        finally { _one.Release(); }
    }

    /// <summary>Dès le démarrage : la page ne reste pas une minute sans rien dire.</summary>
    public override Task StartAsync(CancellationToken stop)
    {
        Wake();
        return base.StartAsync(stop);
    }

    protected override Task RunOnceAsync(CancellationToken stop) => LookAsync(clock.GetUtcNow(), stop);

    /// <param name="now">L'heure, que les essais font avancer.</param>
    public async Task<PublicStatusView> LookAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        try
        {
            var site = CheckAsync(SiteAsync(stop));
            var cards = CheckAsync(CardsAsync(stop));
            var mailsDue = now - _mailsAt >= MailsEvery || _checks.GetValueOrDefault(PublicService.Mails) is [.., { Answers: false }];
            var mails = mailsDue ? CheckAsync(probes.MailServerAnswersAsync(stop)) : Task.FromResult<StatusCheck?>(null);
            if (mailsDue) _mailsAt = now;
            await Task.WhenAll(site, cards, mails);

            await ReadAsync(now, stop);
            Note(PublicService.Site, await site, now);
            Note(PublicService.Cards, await cards, now);
            Note(PublicService.Mails, await mails, now);
            _view = View(now, now);
            await SaveAsync(now, stop);
            return _view;
        }
        finally { _one.Release(); }
    }

    private async Task<bool?> SiteAsync(CancellationToken stop) =>
        probes.Targets.FirstOrDefault(t => t.Name == "kiwibi") is { } site ? await probes.AnswersAsync(site, stop) : null;

    /// <summary>Une vraie poignée de main sur le port des cartes, sans aucun message.</summary>
    private async Task<bool?> CardsAsync(CancellationToken stop) =>
        probes.Certificates.FirstOrDefault(c => c.Name == "cards") is { Host: not null } cards
            ? await probes.CertificateEndAsync(cards.Host, cards.Port, stop) is not null : null;

    /// <param name="answers">Null : ce service n'est pas réglé ici.</param>
    private static async Task<StatusCheck?> CheckAsync(Task<bool?> answers)
    {
        var watch = Stopwatch.StartNew();
        return await answers is { } yes ? new(yes, watch.Elapsed) : null;
    }

    private bool Maintenance(DateTimeOffset now) => _notices.Exists(n => n.Kind == AnnouncementKind.Maintenance && n.StateAt(now) == AnnouncementState.Current);

    private void Note(PublicService service, StatusCheck? found, DateTimeOffset now)
    {
        if (found is not { } check || _days is not { } days) return;
        // Ce qui n'a jamais répondu n'est pas installé ici : la page n'en parle pas.
        if (!check.Answers && !_checks.ContainsKey(service) && !days.Keys.Any(k => k.Service == service)) return;
        if (!_checks.TryGetValue(service, out var last)) _checks[service] = last = [];
        last.Add(check);
        if (last.Count > StatusRules.MaxFailures) last.RemoveAt(0);

        var day = DateOnly.FromDateTime(now.UtcDateTime);
        if (!days.TryGetValue((service, day), out var row)) days[(service, day)] = row = new StatusDay { Service = service, Day = day };
        row.Checks++;
        // Une maintenance annoncée n'est pas une panne.
        if (!check.Answers && !Maintenance(now)) row.Failed++;
        var level = _rules.Judge(last, Maintenance(now));
        if (level > row.Worst) row.Worst = level;
        _unsaved.Add(row);
    }

    private PublicStatusView View(DateTimeOffset? at, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var services = new List<PublicServiceView>();
        foreach (var service in Enum.GetValues<PublicService>())
        {
            if (!_checks.TryGetValue(service, out var last) || _days is null) continue;
            var days = Enumerable.Range(0, ShownDays).Select(i => today.AddDays(i + 1 - ShownDays))
                .Select(d => (Day: d, Row: _days.GetValueOrDefault((service, d)))).ToList();
            services.Add(new(service, _rules.Judge(last, Maintenance(now)),
                StatusRules.Uptime(days.Sum(d => d.Row?.Checks ?? 0), days.Sum(d => d.Row?.Failed ?? 0)),
                days.ConvertAll(d => new StatusDayView(d.Day, d.Row?.Worst, d.Row is { } row ? StatusRules.Uptime(row.Checks, row.Failed) : null))));
        }
        // En cours, puis à venir, puis les plus récentes des terminées.
        var notices = _notices.Where(n => n.EndsAt > now - NoticesKept)
            .Select(n => new StatusNotice(n.Kind, n.StateAt(now), n.Text, n.StartsAt, n.EndsAt))
            .OrderBy(n => n.State switch { AnnouncementState.Current => 0, AnnouncementState.Coming => 1, _ => 2 })
            .ThenBy(n => n.State == AnnouncementState.Ended ? -n.EndsAt.UtcTicks : n.StartsAt.UtcTicks).ToList();
        return new(at, services.Select(s => s.Level).DefaultIfEmpty(StatusLevel.Good).Max(), services, notices);
    }

    /// <summary>Les jours une fois, au démarrage ; les annonces et les seuils quand ils changent.</summary>
    private async Task ReadAsync(DateTimeOffset now, CancellationToken stop)
    {
        if (_days is not null && !_stale) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var first = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1 - ShownDays);
            _days ??= await db.StatusDays.AsNoTracking().Where(d => d.Day >= first).ToDictionaryAsync(d => (d.Service, d.Day), stop);
            _stale = false;
            _rules = (await db.StatusSettings.AsNoTracking().SingleOrDefaultAsync(stop))?.Rules ?? StatusRules.Default;
            _notices = await db.Announcements.AsNoTracking()
                .Where(a => a.Kind != AnnouncementKind.Information && a.EndsAt > now - NoticesKept).ToListAsync(stop);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _stale = true;
            logger.LogWarning("Page d'état : la base ne répond pas ({Reason})", e.Message);
        }
    }

    /// <summary>Ce qui ne s'écrit pas maintenant reste en mémoire, et s'écrira au passage suivant.</summary>
    private async Task SaveAsync(DateTimeOffset now, CancellationToken stop)
    {
        if (_unsaved.Count == 0 || _days is null) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            foreach (var row in _unsaved)
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO admin."StatusDays" ("Service", "Day", "Checks", "Failed", "Worst")
                    VALUES ({row.Service.ToString()}, {row.Day}, {row.Checks}, {row.Failed}, {row.Worst.ToString()})
                    ON CONFLICT ("Service", "Day") DO UPDATE SET "Checks" = excluded."Checks", "Failed" = excluded."Failed", "Worst" = excluded."Worst"
                    """, stop);
            _unsaved.Clear();
            var first = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1 - ShownDays);
            var old = _days.Keys.Where(k => k.Day < first).ToList();
            if (old.Count == 0) return;
            await db.StatusDays.Where(d => d.Day < first).ExecuteDeleteAsync(stop);
            old.ForEach(k => _days.Remove(k));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Page d'état : compte du jour pas encore gardé ({Reason})", e.Message);
        }
    }
}

public sealed record GetStatusRules;

public sealed class GetStatusRulesHandler(AdminDbContext db) : IQueryHandler<GetStatusRules, StatusRules>
{
    public async Task<StatusRules> HandleAsync(GetStatusRules query, CancellationToken stop) =>
        (await db.StatusSettings.AsNoTracking().SingleOrDefaultAsync(stop))?.Rules ?? StatusRules.Default;
}

/// <summary>Les seuils de la page d'état publique.</summary>
public sealed record SetStatusRules(StatusRules Rules, Visitor Visitor);

public sealed class SetStatusRulesHandler(AdminDbContext db, CurrentOperator current, Journal journal, PublicStatusBoard board) : ICommandHandler<SetStatusRules, Done>
{
    public async Task<Result<Done>> HandleAsync(SetStatusRules command, CancellationToken stop)
    {
        var wanted = command.Rules;
        if (!wanted.IsValid)
            return Error.Invalid(T($"Réponse lente : de 1 à {StatusRules.MaxSlowSeconds} secondes ; panne : de {StatusRules.MinFailures} à {StatusRules.MaxFailures} vérifications."));
        var row = await db.StatusSettings.SingleOrDefaultAsync(stop);
        var before = row?.Rules ?? StatusRules.Default;
        if (before == wanted) return new Done();
        if (row is null) db.StatusSettings.Add(row = new StatusSettings());
        (row.SlowSeconds, row.Failures) = (wanted.SlowSeconds, wanted.Failures);
        journal.Note(current, ActionKinds.StatusRulesChanged, command.Visitor, detail: $"{before.SlowSeconds} s/{before.Failures} → {wanted.SlowSeconds} s/{wanted.Failures}");
        await db.SaveChangesAsync(stop);
        await board.ChangedAsync(stop);
        return new Done();
    }
}

/// <summary>Recevoir ou non un e-mail quand un point du serveur demande une action.</summary>
public sealed record SetMyServiceMails(bool Enabled);

public sealed class SetMyServiceMailsHandler(AdminDbContext db, CurrentOperator current) : ICommandHandler<SetMyServiceMails, Done>
{
    public async Task<Result<Done>> HandleAsync(SetMyServiceMails command, CancellationToken stop)
    {
        await db.Users.Where(o => o.Id == current.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.ServiceMails, command.Enabled), stop);
        return new Done();
    }
}
