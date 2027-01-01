using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Announcements;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

public sealed record AnnouncementRow(Announcement Announcement, AnnouncementState State);

/// <summary>Les annonces, les plus récentes d'abord ; terminées comprises, pour l'historique.</summary>
public sealed record ListAnnouncements(int Page);

public sealed class ListAnnouncementsHandler(AdminDbContext db, TimeProvider clock) : IQueryHandler<ListAnnouncements, Page<AnnouncementRow>>
{
    public async Task<Page<AnnouncementRow>> HandleAsync(ListAnnouncements query, CancellationToken stop)
    {
        var found = db.Announcements.AsNoTracking();
        var page = await found.OrderByDescending(a => a.StartsAt).ToPageAsync(await found.CountAsync(stop), query.Page, stop);
        var now = clock.GetUtcNow();
        return new Page<AnnouncementRow>([.. page.Items.Select(a => new AnnouncementRow(a, a.StateAt(now)))], page.Total, page.Number, page.Size);
    }
}

/// <summary>
/// Publie une annonce, ou change le texte et la fin d'une autre (« Id » vide : nouvelle). Début vide ou passé : tout
/// de suite. Kiwibi est prévenu après la sauvegarde et la montre aussitôt à ses pages ouvertes.
/// </summary>
public sealed record SaveAnnouncement(Guid? Id, AnnouncementKind Kind, string Text, DateTimeOffset? StartsAt, DateTimeOffset EndsAt, Visitor Visitor);

public sealed class SaveAnnouncementHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock, PublicStatusBoard status)
    : ICommandHandler<SaveAnnouncement, AnnouncementRow>
{
    public async Task<Result<AnnouncementRow>> HandleAsync(SaveAnnouncement command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var before = command.Id is { } id ? await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, stop) : null;
        if (command.Id is not null && before is null) return Error.NotFound;
        var text = command.Text?.Trim() ?? "";
        var announcement = before is null
            ? new Announcement
            {
                Id = Guid.NewGuid(), Kind = command.Kind, Text = text, CreatedAt = now, ChangedAt = now,
                StartsAt = command.StartsAt is { } start && start > now ? start : now, EndsAt = command.EndsAt,
            }
            : before with { Text = text, EndsAt = command.EndsAt, ChangedAt = now };
        var others = await db.Announcements.AsNoTracking().Where(a => a.EndsAt > now).ToListAsync(stop);
        if (AnnouncementRules.Check(announcement, before, others, now) is { } error) return Error.Invalid(error);

        journal.Note(current, before is null ? ActionKinds.AnnouncementAdded : ActionKinds.AnnouncementChanged, command.Visitor,
            Target(announcement), before is null ? Describe(announcement) : $"{Describe(before)} → {Describe(announcement)}");
        if (before is null) db.Announcements.Add(announcement);
        else db.Entry(before).CurrentValues.SetValues(announcement);
        await db.SaveChangesAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Announcements, [announcement.Id.ToString()], stop);
        await status.ChangedAsync(stop);
        return new AnnouncementRow(announcement, announcement.StateAt(now));
    }

    internal static string Target(Announcement a) => $"annonce du {a.StartsAt:dd/MM/yyyy HH:mm} (UTC)";

    internal static string Describe(Announcement a) =>
        $"{a.Kind}, jusqu'au {a.EndsAt:dd/MM/yyyy HH:mm} (UTC) : « {a.Text} »";
}

/// <summary>Termine une annonce tout de suite : elle disparaît des pages ouvertes.</summary>
public sealed record EndAnnouncement(Guid Id, Visitor Visitor);

public sealed class EndAnnouncementHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock, PublicStatusBoard status)
    : ICommandHandler<EndAnnouncement, Done>
{
    public async Task<Result<Done>> HandleAsync(EndAnnouncement command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (await db.Announcements.SingleOrDefaultAsync(a => a.Id == command.Id, stop) is not { } announcement) return Error.NotFound;
        if (announcement.StateAt(now) == AnnouncementState.Ended) return Error.Invalid(T("Cette annonce est déjà terminée."));

        journal.Note(current, ActionKinds.AnnouncementEnded, command.Visitor,
            SaveAnnouncementHandler.Target(announcement), SaveAnnouncementHandler.Describe(announcement));
        db.Entry(announcement).CurrentValues.SetValues(announcement with { EndsAt = now, ChangedAt = now });
        await db.SaveChangesAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Announcements, [command.Id.ToString()], stop);
        await status.ChangedAsync(stop);
        return new Done();
    }
}
