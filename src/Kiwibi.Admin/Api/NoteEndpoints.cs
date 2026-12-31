using Kiwibi.Application;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;

namespace Kiwibi.Admin.Api;

public sealed record NoteRequest(NoteKind Kind, string? Text, DateOnly? RemindOn = null, bool Pinned = false);

public sealed record NoteMarkRequest(bool? Pinned, bool? Done);

/// <summary>Les notes internes des comptes : tout collaborateur connecté les lit et en écrit.</summary>
public static class NoteEndpoints
{
    public static void MapNotes(this RouteGroupBuilder api)
    {
        api.MapGet("/accounts/{id:guid}/notes", (Guid id, int? page, IQueryHandler<ListNotes, Page<NoteRow>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListNotes(id, page ?? 1), stop));
        api.MapGet("/accounts/{id:guid}/notes/pinned", async (Guid id, IQueryHandler<GetPinnedNote, NoteRow?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetPinnedNote(id), stop) is { } note ? Results.Ok(note) : Results.NoContent());
        api.MapPost("/accounts/{id:guid}/notes", async (Guid id, NoteRequest r, HttpContext http, ICommandHandler<AddNote, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AddNote(id, r.Kind, r.Text, r.RemindOn, r.Pinned, http.Visitor()), stop)).ToHttp());
        api.MapPut("/notes/{id:guid}", async (Guid id, NoteRequest r, HttpContext http, ICommandHandler<EditNote, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new EditNote(id, r.Kind, r.Text, r.RemindOn, http.Visitor()), stop)).ToHttp());
        api.MapPost("/notes/{id:guid}/mark", async (Guid id, NoteMarkRequest r, ICommandHandler<MarkNote, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new MarkNote(id, r.Pinned, r.Done), stop)).ToHttp());
        api.MapPost("/notes/{id:guid}/delete", async (Guid id, HttpContext http, ICommandHandler<DeleteNote, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteNote(id, http.Visitor()), stop)).ToHttp());
        // « today » : le jour du navigateur, pour que « échu » soit le sien.
        api.MapGet("/notes/reminders", (DateOnly today, IQueryHandler<ListMyReminders, List<ReminderRow>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListMyReminders(today), stop));
    }
}
