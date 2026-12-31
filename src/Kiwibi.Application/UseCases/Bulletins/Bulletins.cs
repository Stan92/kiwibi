using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Bulletins;

/// <summary>À quel rythme une personne reçoit son bulletin.</summary>
public enum BulletinRhythm { Never, Daily, Weekly }

/// <param name="Day">De 1 (lundi) à 7 (dimanche), pour un bulletin hebdomadaire.</param>
/// <param name="NextAt">Null : aucun n'est prévu.</param>
public sealed record BulletinView(BulletinRhythm Rhythm, int Day, string Time, DateTimeOffset? NextAt);

public sealed record GetBulletin;

public sealed class GetBulletinHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetBulletin, BulletinView>
{
    public async Task<BulletinView> HandleAsync(GetBulletin query, CancellationToken stop) =>
        await db.BulletinPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == current.UserId, stop) is { } mine
            ? new(mine.Weekly ? BulletinRhythm.Weekly : BulletinRhythm.Daily, mine.Day, $"{mine.Time:HH\\:mm}", mine.NextAt)
            : new(BulletinRhythm.Never, 1, "08:00", null);
}

[AllowedFor(MemberRole.User)]
public sealed record SetBulletin(BulletinRhythm Rhythm, int Day, string? Time, string? TimeZone);

public sealed class SetBulletinHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<SetBulletin, Done>
{
    public async Task<Result<Done>> HandleAsync(SetBulletin command, CancellationToken stop)
    {
        var mine = await db.BulletinPreferences.SingleOrDefaultAsync(p => p.UserId == current.UserId, stop);
        if (command.Rhythm == BulletinRhythm.Never)
        {
            if (mine is not null) db.BulletinPreferences.Remove(mine);
            await db.SaveChangesAsync(stop);
            return new Done();
        }
        if (!Enum.IsDefined(command.Rhythm) || command.Day is < 1 or > 7) return Error.Invalid(T("Choisissez un jour de la semaine."));
        var (timetable, wrong) = Timetable.Read(null, $"{command.Day}", command.Time);
        if (timetable is null) return Error.Invalid(wrong!);
        if (command.TimeZone is not { Length: > 0 and <= 64 } name || !TimeZoneInfo.TryFindSystemTimeZoneById(name, out _))
            return Error.Invalid(T("Ce fuseau horaire n'existe pas."));

        if (mine is null) db.BulletinPreferences.Add(mine = new BulletinPreference { UserId = current.UserId });
        (mine.Weekly, mine.Day, mine.Time, mine.TimeZone) = (command.Rhythm == BulletinRhythm.Weekly, command.Day, timetable.Time, name);
        (mine.NextAt, mine.DueAt) = (mine.After(clock.GetUtcNow()), null);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Le bulletin d'aujourd'hui, tout de suite, à la personne qui le demande. Part même s'il n'y a rien à dire.</summary>
[AllowedFor(MemberRole.User)]
public sealed record SendBulletinSample(BulletinRhythm Rhythm);

public sealed class SendBulletinSampleHandler(
    KiwibiDbContext db, CurrentAccount current, BulletinWriter writer, TimeProvider clock, AccountMails? mails = null)
    : ICommandHandler<SendBulletinSample, Done>
{
    public async Task<Result<Done>> HandleAsync(SendBulletinSample command, CancellationToken stop)
    {
        if (mails is null) return new Error(ErrorKind.Conflict, T("L'envoi d'e-mails n'est pas réglé sur ce serveur."));
        var bulletin = await writer.ReadAsync(command.Rhythm != BulletinRhythm.Daily, clock.GetUtcNow(), stop);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == current.UserId, stop);
        return await mails.BulletinAsync(user, await writer.WriteAsync(bulletin, true, stop), limited: true, stop)
            ? new Done() : new Error(ErrorKind.Conflict, T("L'e-mail n'est pas parti. Réessayez dans un quart d'heure."));
    }
}

/// <summary>Envoie les bulletins à leur heure. La fois suivante est enregistrée d'abord : jamais deux fois le même.</summary>
public sealed class BulletinSender(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<BulletinSender> logger, AccountMails? mails = null)
    : PeriodicService(TimeSpan.FromSeconds(30), "Bulletins remis à plus tard", logger)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);
    /// <summary>Après ce retard, le suivant suffira.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromHours(12);
    private readonly SemaphoreSlim _running = new(1);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        if (mails is null) return;
        await _running.WaitAsync(stop);
        try
        {
            List<Guid> people;
            await using (var scope = scopes.CreateAsyncScope())
                people = await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().BulletinPreferences
                    .Where(p => p.NextAt <= now).OrderBy(p => p.NextAt).Select(p => p.UserId).ToListAsync(stop);
            foreach (var person in people)
            {
                try { await SendAsync(person, mails, now, stop); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Le bulletin d'une personne en panne ne retient pas ceux des autres.
                    logger.LogWarning("Bulletin non envoyé : {Reason}", e.Message);
                }
            }
        }
        finally { _running.Release(); }
    }

    private async Task SendAsync(Guid person, AccountMails mails, DateTimeOffset now, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var mine = await db.BulletinPreferences.Include(p => p.User).SingleAsync(p => p.UserId == person, stop);
        var (due, retried) = (mine.DueAt ?? mine.NextAt, mine.DueAt is not null);
        (mine.NextAt, mine.DueAt) = (mine.After(now), null);
        await db.SaveChangesAsync(stop);
        if (now - due > Patience) return;

        // Avec ses droits du moment : un lieu retiré hier n'est plus dans le bulletin d'aujourd'hui.
        if (await db.FindMemberAsync(person, stop) is not { Suspended: false } member) return;
        member.Enter(scope.ServiceProvider.GetRequiredService<CurrentAccount>());
        var writer = scope.ServiceProvider.GetRequiredService<BulletinWriter>();
        var bulletin = await writer.ReadAsync(mine.Weekly, due, stop);
        // Sans nouvelles, celui du jour ne part pas. Celui de la semaine, si : son absence inquiéterait.
        if (!mine.Weekly && !bulletin.HasNews) return;
        // Un nouvel essai n'appelle pas l'IA une seconde fois.
        if (await mails.BulletinAsync(mine.User!, await writer.WriteAsync(bulletin, !retried, stop), limited: false, stop)) return;
        (mine.NextAt, mine.DueAt) = (now + Pause, due);
        await db.SaveChangesAsync(stop);
    }
}
