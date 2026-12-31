using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Admin.UseCases;

namespace Kiwibi.Admin.Api;

public sealed record HelpAnswerRequest(string? Text);

public sealed record HelpMailsRequest(bool Enabled);

/// <summary>Les demandes d'aide des clients : tout collaborateur connecté les lit et y répond.</summary>
public static class HelpEndpoints
{
    public static void MapHelp(this RouteGroupBuilder api)
    {
        // « ?filter=waiting » : en minuscules, comme le reste de l'API ; une valeur inconnue est une erreur.
        api.MapGet("/help", async (
            string? filter, string? subject, bool? mine, Guid? account, int? page, IQueryHandler<ListHelp, Page<HelpRow>> handler, CancellationToken stop) =>
            QueryEnum.TryRead<HelpFilter>(filter, out var chosen) && QueryEnum.TryRead<HelpSubject>(subject, out var about)
                ? Results.Ok(await handler.HandleAsync(new ListHelp(chosen ?? HelpFilter.Open, about, mine ?? false, account, page ?? 1), stop))
                : Results.BadRequest());
        api.MapGet("/help/waiting", (IQueryHandler<CountWaitingHelp, int> handler, CancellationToken stop) =>
            handler.HandleAsync(new CountWaitingHelp(), stop));
        api.MapGet("/help/{id:guid}", async (Guid id, IQueryHandler<GetHelp, HelpDetail?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetHelp(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/help/images/{id:guid}", async (Guid id, HttpResponse response, IQueryHandler<GetHelpImage, byte[]?> handler, CancellationToken stop) =>
        {
            if (await handler.HandleAsync(new GetHelpImage(id), stop) is not { } jpeg) return Results.NotFound();
            response.Headers.CacheControl = "private, no-store";   // l'écran d'un client
            return Results.File(jpeg, "image/jpeg");
        });
        api.MapPost("/help/{id:guid}/reply", async (Guid id, HelpAnswerRequest r, HttpContext http, ICommandHandler<AnswerHelp, RequestView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AnswerHelp(id, SupportKind.HelpReply, r.Text, http.Visitor()), stop)).ToHttp());
        api.MapPost("/help/{id:guid}/close", async (Guid id, HttpContext http, ICommandHandler<AnswerHelp, RequestView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AnswerHelp(id, SupportKind.HelpClose, null, http.Visitor()), stop)).ToHttp());
        api.MapPost("/help/{id:guid}/take", async (Guid id, HttpContext http, ICommandHandler<AssignHelp, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AssignHelp(id, true, http.Visitor()), stop)).ToHttp());
        api.MapPost("/help/{id:guid}/leave", async (Guid id, HttpContext http, ICommandHandler<AssignHelp, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AssignHelp(id, false, http.Visitor()), stop)).ToHttp());
        api.MapPut("/me/help-mails", async (HelpMailsRequest r, ICommandHandler<SetMyHelpMails, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetMyHelpMails(r.Enabled), stop)).ToHttp());
    }
}
