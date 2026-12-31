using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace Kiwibi.Application.Support;

/// <summary>L'accès d'assistance ouvert, tel que le client le voit. Null si aucun ne l'est.</summary>
public sealed record AssistanceView(Guid Id, DateTimeOffset OpenedAt, DateTimeOffset EndsAt, string? Reason, bool Photos, bool Changes);

public sealed record AssistanceEventView(DateTimeOffset At, SupportGrantEventKind Kind, string? By, string? Subject);

/// <summary>Les durées proposées : une heure, un jour, une semaine.</summary>
public static class AssistanceDurations
{
    public static readonly int[] Hours = [1, 24, 168];

    public static bool Allowed(int hours) => Hours.Contains(hours);
}

/// <summary>Ce que le super administrateur voit de l'accès d'assistance de son compte.</summary>
public sealed record GetAssistance;

public sealed class GetAssistanceHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
    : IQueryHandler<GetAssistance, AssistanceView?>
{
    public async Task<AssistanceView?> HandleAsync(GetAssistance query, CancellationToken stop)
    {
        if (current.Role != MemberRole.SuperAdministrator) return null;
        var now = clock.GetUtcNow();
        return await db.SupportGrants.Where(g => g.ClosedAt == null && g.EndsAt > now)
            .Select(g => new AssistanceView(g.Id, g.OpenedAt, g.EndsAt, g.Reason, g.Photos, g.Changes))
            .FirstOrDefaultAsync(stop);
    }
}

/// <summary>Ce qui s'est passé pendant les accès d'assistance du compte, du plus récent au plus ancien.</summary>
public sealed record ListAssistanceEvents(int Page);

public sealed class ListAssistanceEventsHandler(KiwibiDbContext db, CurrentAccount current)
    : IQueryHandler<ListAssistanceEvents, Page<AssistanceEventView>?>
{
    public async Task<Page<AssistanceEventView>?> HandleAsync(ListAssistanceEvents query, CancellationToken stop)
    {
        if (current.Role != MemberRole.SuperAdministrator) return null;
        return await db.SupportGrantEvents.OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new AssistanceEventView(e.At, e.Kind, e.By, e.Subject))
            .ToPageAsync(await db.SupportGrantEvents.CountAsync(stop), query.Page, stop);
    }
}

[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record OpenAssistance(int Hours, string? Reason, bool Photos, bool Changes, string? Password);

/// <summary>Ouvre l'accès. Un seul à la fois : s'il y en a déjà un, il faut le prolonger ou le fermer.</summary>
public sealed class OpenAssistanceHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, TimeProvider clock, AssistanceMails notices,
    AssistanceEnder ender)
    : ICommandHandler<OpenAssistance, AssistanceView>
{
    public async Task<Result<AssistanceView>> HandleAsync(OpenAssistance command, CancellationToken stop)
    {
        if (!AssistanceDurations.Allowed(command.Hours)) return Error.Invalid(T("Choisissez une durée proposée."));
        var reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        if (reason?.Length > SupportGrant.MaxReason) return Error.Invalid(T($"Le motif tient en {SupportGrant.MaxReason} caractères au plus."));
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;

        var now = clock.GetUtcNow();
        if (await db.SupportGrants.AnyAsync(g => g.ClosedAt == null && g.EndsAt > now, stop))
            return new Error(ErrorKind.Conflict, T("Un accès d'assistance est déjà ouvert : prolongez-le ou fermez-le."));
        var grant = new SupportGrant
        {
            AccountId = current.Id!.Value, OpenedBy = user.Id, OpenedAt = now, EndsAt = now.AddHours(command.Hours),
            Reason = reason, Photos = command.Photos, Changes = command.Changes,
        };
        db.SupportGrants.Add(grant);
        AssistanceLog.Add(db, grant, SupportGrantEventKind.Opened, user.DisplayName, AssistanceLog.Rights(grant), now);
        await db.SaveChangesAsync(stop);
        ender.Reschedule();
        await notices.OpenedAsync(grant, stop);
        return AssistanceLog.View(grant);
    }
}

/// <summary>
/// Change la durée ou ce qui est permis. Donner plus (plus de temps, les photos, les modifications) redemande le mot de
/// passe ; en retirer, non.
/// </summary>
/// <param name="Hours">La nouvelle durée, comptée à partir de maintenant ; null : inchangée.</param>
[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record ChangeAssistance(int? Hours, bool Photos, bool Changes, string? Password);

public sealed class ChangeAssistanceHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, TimeProvider clock, AssistanceEnder ender)
    : ICommandHandler<ChangeAssistance, AssistanceView>
{
    public async Task<Result<AssistanceView>> HandleAsync(ChangeAssistance command, CancellationToken stop)
    {
        if (command.Hours is { } hours && !AssistanceDurations.Allowed(hours)) return Error.Invalid(T("Choisissez une durée proposée."));
        var now = clock.GetUtcNow();
        if (await db.SupportGrants.FirstOrDefaultAsync(g => g.ClosedAt == null && g.EndsAt > now, stop) is not { } grant)
            return Error.NotFound;
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        var ends = command.Hours is { } chosen ? now.AddHours(chosen) : grant.EndsAt;
        var more = ends > grant.EndsAt || (command.Photos && !grant.Photos) || (command.Changes && !grant.Changes);
        if (more && await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;

        var longer = ends != grant.EndsAt;
        var rights = command.Photos != grant.Photos || command.Changes != grant.Changes;
        (grant.EndsAt, grant.Photos, grant.Changes) = (ends, command.Photos, command.Changes);
        if (longer) AssistanceLog.Add(db, grant, SupportGrantEventKind.Extended, user.DisplayName, null, now);
        if (rights) AssistanceLog.Add(db, grant, SupportGrantEventKind.Changed, user.DisplayName, AssistanceLog.Rights(grant), now);
        await db.SaveChangesAsync(stop);
        if (longer) ender.Reschedule();
        return AssistanceLog.View(grant);
    }
}

[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record CloseAssistance;

/// <summary>Ferme l'accès tout de suite : les sessions d'assistance ouvertes s'arrêtent à leur demande suivante.</summary>
public sealed class CloseAssistanceHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, TimeProvider clock, AssistanceMails notices)
    : ICommandHandler<CloseAssistance, Done>
{
    public async Task<Result<Done>> HandleAsync(CloseAssistance command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (await db.SupportGrants.FirstOrDefaultAsync(g => g.ClosedAt == null && g.EndsAt > now, stop) is not { } grant)
            return Error.NotFound;
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        grant.ClosedAt = now;
        grant.EndNoticedAt = now;
        AssistanceLog.Add(db, grant, SupportGrantEventKind.Closed, user.DisplayName, null, now);
        await db.Sessions.Where(s => s.GrantId == grant.Id && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
        await db.SaveChangesAsync(stop);
        await notices.EndedAsync(grant, closed: true, stop);
        return new Done();
    }
}

/// <summary>Les traces des accès d'assistance.</summary>
public static class AssistanceLog
{
    public static void Add(KiwibiDbContext db, SupportGrant grant, SupportGrantEventKind kind, string? by, string? subject, DateTimeOffset at) =>
        db.SupportGrantEvents.Add(new SupportGrantEvent
        {
            At = at, AccountId = grant.AccountId, GrantId = grant.Id, Kind = kind,
            By = by?[..Math.Min(by.Length, 256)], Subject = subject?[..Math.Min(subject.Length, SupportGrantEvent.MaxSubject)],
        });

    /// <summary>« Lecture seule, sans les photos » : gardé en français, comme les autres traces, et traduit à l'affichage.</summary>
    public static string Rights(SupportGrant grant) => (grant.Changes, grant.Photos) switch
    {
        (true, true) => "modifications, photos",
        (true, false) => "modifications",
        (false, true) => "lecture seule, photos",
        _ => "lecture seule",
    };

    public static AssistanceView View(SupportGrant g) => new(g.Id, g.OpenedAt, g.EndsAt, g.Reason, g.Photos, g.Changes);
}

/// <summary>
/// Les e-mails au super administrateur du compte : ouverture, première session, première modification, fin. Rien si
/// l'envoi d'e-mails n'est pas réglé.
/// </summary>
public sealed class AssistanceMails(KiwibiDbContext db, AccountMails? mails = null)
{
    public async Task OpenedAsync(SupportGrant grant, CancellationToken stop)
    {
        if (await OwnerAsync(grant.AccountId, stop) is { } to)
            mails!.AssistanceOpened(to.User, to.Account, LocalTimes.Say(grant.EndsAt, to.Zone), grant.Changes, grant.Photos);
    }

    public async Task EndedAsync(SupportGrant grant, bool closed, CancellationToken stop)
    {
        if (await OwnerAsync(grant.AccountId, stop) is { } to) mails!.AssistanceEnded(to.User, to.Account, closed);
    }

    public async Task SessionAsync(SupportGrant grant, string by, CancellationToken stop)
    {
        if (await OwnerAsync(grant.AccountId, stop) is { } to) mails!.AssistanceStarted(to.User, to.Account, by, grant.Changes);
    }

    public async Task ChangeAsync(SupportGrant grant, string by, string what, CancellationToken stop)
    {
        if (await OwnerAsync(grant.AccountId, stop) is { } to) mails!.AssistanceChanged(to.User, to.Account, by, what);
    }

    public async Task AskedAsync(Guid account, string by, string? reason, CancellationToken stop)
    {
        if (await OwnerAsync(account, stop) is { } to) mails!.AssistanceAsked(to.User, to.Account, by, reason);
    }

    private Task<AccountOwner?> OwnerAsync(Guid account, CancellationToken stop) =>
        mails is null ? Task.FromResult<AccountOwner?>(null) : AccountOwner.FindAsync(db, account, stop);
}

/// <summary>
/// La fin d'un accès arrivé à son terme : notée et annoncée au client. Une minuterie en mémoire attend la prochaine
/// échéance ; la base n'est lue qu'au démarrage, à cette échéance, et quand un accès est ouvert ou prolongé.
/// </summary>
public sealed class AssistanceEnder(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AssistanceEnder> logger)
    : IHostedService, IDisposable
{
    private readonly SemaphoreSlim _running = new(1);
    private ITimer? _timer;

    public Task StartAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public Task StopAsync(CancellationToken stop)
    {
        _timer?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Un accès vient d'être ouvert ou prolongé : la prochaine échéance a pu changer.</summary>
    public void Reschedule() => _ = OnTimeAsync();

    /// <summary>Note les accès échus à cette heure, puis attend le prochain.</summary>
    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            var waiting = db.SupportGrants.IgnoreQueryFilters().Where(g => g.ClosedAt == null && g.EndNoticedAt == null);
            foreach (var found in await waiting.Where(g => g.EndsAt <= now).Select(g => new { g.Id, g.AccountId }).ToListAsync(stop))
            {
                // Un compte à la fois : la base refuse d'écrire pour un autre que le compte courant.
                await using var own = scopes.CreateAsyncScope();
                own.ServiceProvider.GetRequiredService<CurrentAccount>().Id = found.AccountId;
                var ownDb = own.ServiceProvider.GetRequiredService<KiwibiDbContext>();
                var grant = await ownDb.SupportGrants.SingleAsync(g => g.Id == found.Id, stop);
                grant.EndNoticedAt = now;
                AssistanceLog.Add(ownDb, grant, SupportGrantEventKind.Ended, null, null, now);
                await ownDb.SaveChangesAsync(stop);
                await own.ServiceProvider.GetRequiredService<AssistanceMails>().EndedAsync(grant, closed: false, stop);
            }
            var next = await waiting.Where(g => g.EndsAt > now).MinAsync(g => (DateTimeOffset?)g.EndsAt, stop);
            _timer?.Dispose();
            _timer = next is { } due ? clock.CreateTimer(_ => _ = OnTimeAsync(), null, due - now, Timeout.InfiniteTimeSpan) : null;
        }
        finally { _running.Release(); }
    }

    private async Task OnTimeAsync()
    {
        try { await RunAsync(clock.GetUtcNow(), CancellationToken.None); }
        catch (Exception e) { logger.LogWarning("Fin des accès d'assistance remise à plus tard : {Reason}", e.Message); }
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>
/// Ce qu'un collaborateur fait pendant une assistance, noté pour le client : chaque modification réussie, et chaque
/// appareil consulté (une fois par quart d'heure). La première modification lui est aussi annoncée par e-mail.
/// </summary>
public sealed class AssistanceTrail(KiwibiDbContext db, TimeProvider clock, AssistanceMails notices)
{
    private static readonly TimeSpan ViewHold = TimeSpan.FromMinutes(15);

    public async Task ViewedAsync(AssistanceSession assistance, string deviceId, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (await db.Devices.Where(d => d.Id == deviceId).Select(d => d.Name).FirstOrDefaultAsync(stop) is not { } name) return;
        var since = now - ViewHold;
        if (await db.SupportGrantEvents.AnyAsync(e => e.GrantId == assistance.GrantId && e.Kind == SupportGrantEventKind.Viewed
                && e.Subject == name && e.At > since, stop)) return;
        var grant = await db.SupportGrants.SingleAsync(g => g.Id == assistance.GrantId, stop);
        AssistanceLog.Add(db, grant, SupportGrantEventKind.Viewed, assistance.Operator, name, now);
        await db.SaveChangesAsync(stop);
    }

    public async Task ModifiedAsync(AssistanceSession assistance, string words, string? deviceId, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var grant = await db.SupportGrants.SingleAsync(g => g.Id == assistance.GrantId, stop);
        var what = deviceId is not null && await NameAsync(grant.AccountId, deviceId, stop) is { } name ? $"{words} · {name}" : words;
        AssistanceLog.Add(db, grant, SupportGrantEventKind.Modified, assistance.Operator, what, now);
        var first = grant.FirstChangeAt is null;
        grant.FirstChangeAt ??= now;
        await db.SaveChangesAsync(stop);
        if (first) await notices.ChangeAsync(grant, assistance.Operator, what, stop);
    }

    /// <summary>Sans filtre : un appareil qui vient d'aller à la corbeille garde son nom dans la trace.</summary>
    private Task<string?> NameAsync(Guid account, string deviceId, CancellationToken stop) =>
        db.Devices.IgnoreQueryFilters().Where(d => d.Id == deviceId && d.AccountId == account).Select(d => d.Name).FirstOrDefaultAsync(stop);
}
