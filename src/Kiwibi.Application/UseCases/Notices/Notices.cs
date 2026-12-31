using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Push;
using Kiwibi.Application.Scenarios;
using Kiwibi.Core.Alerts;
using Kiwibi.Application.Notifications;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Notices;

internal static class NoticePlan
{
    /// <summary>Prévoit de prévenir cette personne selon ses réglages, après ses heures calmes. À enregistrer ensuite.</summary>
    /// <param name="page">La page où aller voir : « devices/… ».</param>
    /// <returns>Faux : elle ne veut plus recevoir ces messages, ni par e-mail ni sur son téléphone.</returns>
    /// <remarks>Écrit tout de suite dans la langue de la personne : c'est ainsi qu'il est gardé.</remarks>
    internal static async Task<bool> AddNoticeAsync(
        this KiwibiDbContext db, Guid user, Text title, Text[] lines, string page, DateTimeOffset now, CancellationToken stop)
    {
        if (!await db.ReachableAsync(user, Topic.Automations, stop)) return false;
        var language = await db.Users.Where(u => u.Id == user).Select(u => u.Language).SingleOrDefaultAsync(stop);
        var due = await db.NextAllowedAsync(user, now, stop);
        db.Notices.Add(new Notice
        {
            UserId = user, Title = Short(title.In(language)), Lines = [.. lines.Select(l => l.In(language))], Page = page,
            DueAt = due, Held = due > now,
        });
        return true;
    }

    /// <summary>Une question fait le titre : avec le nom d'un appareil, elle peut dépasser la place prévue.</summary>
    private static string Short(string title) => title.Length <= 200 ? title : title[..199] + "…";

    /// <summary>Peut-on lui poser une question maintenant ? Pendant ses heures calmes, elle la verrait trop tard.</summary>
    internal static async Task<bool> CanAskAsync(this KiwibiDbContext db, Guid user, DateTimeOffset now, CancellationToken stop) =>
        await db.ReachableAsync(user, Topic.Automations, stop) && await db.NextAllowedAsync(user, now, stop) <= now;

    private static async Task<DateTimeOffset> NextAllowedAsync(this KiwibiDbContext db, Guid user, DateTimeOffset now, CancellationToken stop)
    {
        var wish = await db.AlertPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == user, stop) ?? new AlertPreference();
        return QuietHours.NextAllowed(now, wish.QuietFrom, wish.QuietTo, LocalTimes.Zone(wish.TimeZone)).ToUniversalTime();
    }
}

/// <summary>Envoie les messages prévus, par notification et par e-mail. Un e-mail manqué est refait pendant un jour.</summary>
public sealed class NoticeSender(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<NoticeSender> logger, AccountMails? mails = null)
    : PeriodicService(TimeSpan.FromSeconds(10), "Messages remis à plus tard", logger)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);
    private const int Batch = 50;
    private readonly SemaphoreSlim _running = new(1);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            var pushes = scope.ServiceProvider.GetRequiredService<IPushSender>();
            // Par paquets, jusqu'au dernier : un e-mail en échec, gardé pour plus tard, ne bloque pas les suivants.
            var tried = new List<Guid>();
            // Ce qui part dans un résumé n'est pas envoyé ici (QuietDigestSender).
            var grouped = Alerts.QuietDigestSender.Grouped(db, now);
            while (await db.Notices.Include(n => n.User).Where(n => n.DueAt <= now && !tried.Contains(n.Id) && !(n.Held && grouped.Contains(n.UserId)))
                       .OrderBy(n => n.DueAt).ThenBy(n => n.Id).Take(Batch).ToListAsync(stop) is { Count: > 0 } batch)
            {
                foreach (var notice in batch)
                {
                    tried.Add(notice.Id);
                    var choice = await db.ChoiceAsync(notice.UserId, Topic.Automations, stop);
                    if (!notice.Pushed && Topics.Wants(choice, Topic.Automations, Channel.Push))
                    {
                        await pushes.SendAsync(notice.UserId, new PushNote(notice.Title, string.Join("\n", notice.Lines), "/" + notice.Page, Questions.Tag(notice.Page) ?? notice.Id.ToString()), stop);
                        notice.Pushed = true;
                    }
                    var wanted = mails is not null && Topics.Wants(choice, Topic.Automations, Channel.Email);
                    if (!wanted || await mails!.NoticeAsync(notice.User!, notice.Title, notice.Lines, notice.Page, stop) || now - notice.DueAt > Lifetime)
                        db.Notices.Remove(notice);
                    // Un par un : si le suivant échoue, celui-ci ne repart pas.
                    await db.SaveChangesAsync(stop);
                }
            }
        }
        finally { _running.Release(); }
    }
}
