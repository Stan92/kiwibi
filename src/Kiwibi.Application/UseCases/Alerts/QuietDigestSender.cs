using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Push;
using Kiwibi.Core.Alerts;
using Kiwibi.Application.Notifications;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>
/// À la fin des heures calmes d'une personne, ce qui a été retenu pour elle part en un seul résumé (une notification,
/// un e-mail) dès qu'il y en a au moins deux ; un seul part comme d'habitude, par <see cref="AlertWatcher"/> ou
/// <c>NoticeSender</c>, qui laissent de côté ce qui est à résumer (<see cref="Grouped"/>).
/// </summary>
public sealed class QuietDigestSender(CatalogCache catalogs, AccountMails? mails = null)
{
    private static readonly TimeSpan MailLifetime = TimeSpan.FromDays(1);

    /// <summary>Les personnes à qui sont dus au moins deux envois retenus : ceux-là partent en résumé.</summary>
    public static IQueryable<Guid> Grouped(KiwibiDbContext db, DateTimeOffset now) =>
        db.AlertDeliveries.IgnoreQueryFilters().Where(d => d.Held && d.DueAt <= now).Select(d => d.UserId)
            .Concat(db.Notices.Where(n => n.Held && n.DueAt <= now).Select(n => n.UserId))
            .GroupBy(u => u).Where(g => g.Count() >= 2).Select(g => g.Key);

    public async Task SendAsync(KiwibiDbContext db, IPushSender pushes, DateTimeOffset now, CancellationToken stop)
    {
        foreach (var user in await Grouped(db, now).ToListAsync(stop))
        {
            var person = await db.Users.SingleAsync(u => u.Id == user, stop);
            var wish = await db.AlertPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == user, stop) ?? new AlertPreference();
            var deliveries = await db.AlertDeliveries.IgnoreQueryFilters()
                .Include(d => d.Alert!.Rule).Include(d => d.Alert!.Device).Include(d => d.Alert!.Outage)
                .Where(d => d.UserId == user && d.Held && d.DueAt <= now).ToListAsync(stop);
            var notices = await db.Notices.Where(n => n.UserId == user && n.Held && n.DueAt <= now)
                .OrderBy(n => n.DueAt).ThenBy(n => n.Id).ToListAsync(stop);

            // Chaque canal ne dit que ce que la personne veut recevoir par lui.
            var (alerts, automations) = (await db.ChoiceAsync(user, Topic.Alerts, stop), await db.ChoiceAsync(user, Topic.Automations, stop));
            List<AlertDelivery> For(Channel c, List<AlertDelivery> all) => Topics.Wants(alerts, Topic.Alerts, c) ? all : [];
            List<Notice> NoticesFor(Channel c) => Topics.Wants(automations, Topic.Automations, c) ? notices : [];

            var (pushedDeliveries, pushedNotices) = (For(Channel.Push, deliveries), NoticesFor(Channel.Push));
            if (pushedDeliveries.Concat<object>(pushedNotices).Any(NotPushed))
            {
                var (title, lines, page) = await WriteAsync(db, person, wish, pushedDeliveries, pushedNotices, stop);
                await pushes.SendAsync(user, new PushNote(title.In(person.Language),
                    string.Join("\n", lines.Skip(1).Take(2).Select(l => l.In(person.Language))), "/" + page, $"quiet-{now:yyyyMMddHHmm}"), stop);
                deliveries.ForEach(d => d.Pushed = true);
                notices.ForEach(n => n.Pushed = true);
            }
            // Envoyé, pas voulu, ou trop vieux pour être utile : on ne garde rien. Sinon tout repart ensemble plus tard.
            var oldest = deliveries.Select(d => d.DueAt).Concat(notices.Select(n => n.DueAt)).Min();
            var (mailedDeliveries, mailedNotices) = (For(Channel.Email, deliveries), NoticesFor(Channel.Email));
            var mailed = mails is null || mailedDeliveries.Count + mailedNotices.Count == 0
                         || await MailAsync(db, person, wish, mailedDeliveries, mailedNotices, stop);
            if (mailed || now - oldest > MailLifetime)
            {
                db.AlertDeliveries.RemoveRange(deliveries);
                db.Notices.RemoveRange(notices);
            }
            await db.SaveChangesAsync(stop);
        }
    }

    private async Task<bool> MailAsync(
        KiwibiDbContext db, AppUser person, AlertPreference wish, List<AlertDelivery> deliveries, List<Notice> notices, CancellationToken stop)
    {
        var (title, lines, page) = await WriteAsync(db, person, wish, deliveries, notices, stop);
        return await mails!.DigestAsync(person, title, [.. lines], page, deliveries.Count > 0 ? Topic.Alerts : Topic.Automations, stop);
    }

    private static bool NotPushed(object item) => item switch
    {
        AlertDelivery d => !d.Pushed,
        Notice n => !n.Pushed,
        _ => false,
    };

    /// <summary>Le titre, les paragraphes (le premier est le titre lui-même) et la page à ouvrir.</summary>
    private async Task<(Text Title, List<Text> Lines, string Page)> WriteAsync(
        KiwibiDbContext db, AppUser person, AlertPreference wish, List<AlertDelivery> deliveries, List<Notice> notices, CancellationToken stop)
    {
        var zone = LocalTimes.Zone(wish.TimeZone);
        var catalog = await catalogs.GetAsync(person.Language, stop);
        var places = deliveries.Select(d => d.Alert!.Device!.PlaceId).Distinct().ToArray();
        var names = await db.Places.IgnoreQueryFilters().Where(p => places.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var alerts = deliveries.Select(d => d.Alert!).DistinctBy(a => a.Id).ToDictionary(a => a.Id);
        var digest = QuietDigest.Of(
            alerts.Values.Select(a => new HeldAlert(a.Id, a.DeviceId, a.Rule!.Kind, a.Since, AlertTexts.Group(a) is { } o ? o.EndedAt : a.ClosedAt)), notices.Select(n => n.Id));
        var byId = notices.ToDictionary(n => n.Id);
        var fallen = await AlertTexts.NamesAsync(db, alerts.Values, stop);

        Text Where(Alert a) => AlertTexts.Where(a, names.GetValueOrDefault(a.Device!.PlaceId));
        LocalTime Local(DateTimeOffset at) => LocalTimes.Say(at, zone);
        Text Line(DigestLine line)
        {
            var alert = alerts[line.Alert.Id];
            if (AlertTexts.Group(alert) is not null)
            {
                var (heading, facts) = AlertTexts.Say(alert, names.GetValueOrDefault(alert.Device!.PlaceId), fallen, catalog, zone);
                return Join(" — ", [heading, .. facts]);
            }
            if (line.Back is { } back)
                return Join(" — ", Ready(alert.Rule!.Name), Where(alert), T($"Hors ligne du {Local(alert.Since)} au {Local(back.Since)}."));
            var said = AlertTexts.Describe(alert, catalog, zone);
            return AlertTexts.Ending(alert, catalog, zone) is { } ending
                ? Join(" — ", Ready(alert.Rule!.Name), Where(alert), said, ending)
                : Join(" — ", Ready(alert.Rule!.Name), Where(alert), said);
        }

        var alertCount = digest.Alerts > 1 ? T($"{digest.Alerts} alertes") : T($"{digest.Alerts} alerte");
        var noticeCount = digest.Notices.Count > 1 ? T($"{digest.Notices.Count} messages") : T($"{digest.Notices.Count} message");
        var title = (digest.Alerts, digest.Notices.Count) switch
        {
            (_, 0) => T($"Pendant vos heures calmes : {alertCount}"),
            (0, _) => T($"Pendant vos heures calmes : {noticeCount}"),
            _ => T($"Pendant vos heures calmes : {alertCount}, {noticeCount}"),
        };
        List<Text> lines = [title];
        void Add<TItem>(Text heading, DigestPart<TItem> part, Func<TItem, Text> write)
        {
            if (part.Count == 0) return;
            lines.Add(heading);
            lines.AddRange(part.Shown.Select(write));
            if (part.More > 0) lines.Add(part.More > 1 ? T($"… et {part.More} autres.") : T($"… et {part.More} autre."));
        }
        Add(T("Toujours en cours :"), digest.Ongoing, Line);
        Add(T("Terminé pendant vos heures calmes :"), digest.Past, Line);
        Add(T("Messages de Kiwibi :"), digest.Notices, id => Join(" — ", [Ready(byId[id].Title), .. byId[id].Lines.Select(Ready)]));
        return (title, lines, digest.Alerts > 0 ? "alerts" : notices[0].Page);
    }
}
