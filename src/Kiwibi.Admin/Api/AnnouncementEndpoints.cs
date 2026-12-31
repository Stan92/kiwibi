using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Web;
using Kiwibi.Core.Announcements;

namespace Kiwibi.Admin.Api;

/// <summary>Ce que l'équipe annonce à tous les clients.</summary>
public static class AnnouncementEndpoints
{
    public sealed record AnnouncementForm(AnnouncementKind Kind, string Text, DateTimeOffset? StartsAt, DateTimeOffset EndsAt);

    public static void MapAnnouncements(this RouteGroupBuilder api)
    {
        var announcements = api.MapGroup("/announcements");
        announcements.MapGet("", async (int? page, IQueryHandler<ListAnnouncements, Page<AnnouncementRow>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListAnnouncements(page ?? 1), stop));
        announcements.MapPost("", async (AnnouncementForm form, HttpContext http, ICommandHandler<SaveAnnouncement, AnnouncementRow> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveAnnouncement(null, form.Kind, form.Text, form.StartsAt, form.EndsAt, http.Visitor()), stop)).ToHttp());
        announcements.MapPut("/{id:guid}", async (Guid id, AnnouncementForm form, HttpContext http, ICommandHandler<SaveAnnouncement, AnnouncementRow> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveAnnouncement(id, form.Kind, form.Text, form.StartsAt, form.EndsAt, http.Visitor()), stop)).ToHttp());
        announcements.MapPost("/{id:guid}/end", async (Guid id, HttpContext http, ICommandHandler<EndAnnouncement, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new EndAnnouncement(id, http.Visitor()), stop)).ToHttp());
    }
}
