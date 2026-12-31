using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Help;
using Kiwibi.Core.Languages;
using Microsoft.AspNetCore.Mvc;

namespace Kiwibi.Cloud.Api;

/// <param name="Image">Un JPEG en base64, déjà réduit par le navigateur.</param>
public sealed record HelpRequest(HelpSubject Subject, string? DeviceId, string? Text, byte[]? Image, string? Page, bool Assistance, string? Password);

public sealed record HelpWriteRequest(string? Text, byte[]? Image);

/// <summary>
/// Écrire au support depuis Kiwibi : ses demandes, chacune avec son fil. Pas en assistance ni sur un écran mural (ces
/// adresses ne sont pas marquées pour eux).
/// </summary>
public static class HelpEndpoints
{
    /// <summary>Le message, la capture d'écran en base64 et la marge du JSON.</summary>
    private const long MaxBody = HelpMessage.MaxImage * 2;

    public static void MapHelp(this IEndpointRouteBuilder api)
    {
        api.MapGet("/help", (IQueryHandler<ListHelpThreads, Page<HelpThreadRow>> handler, CancellationToken stop, int page = 1) =>
            handler.HandleAsync(new ListHelpThreads(page), stop));
        api.MapGet("/help/context", async (
            HttpContext http, IQueryHandler<PreviewHelpContext, HelpContext?> handler, CancellationToken stop, string? device = null, string? page = null) =>
            await handler.HandleAsync(new PreviewHelpContext(device, http.Visitor().Browser, page, Language.Current), stop) is { } found
                ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/help/{id:guid}", async (Guid id, IQueryHandler<GetHelpThread, HelpThreadView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetHelpThread(id), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/help/images/{id:guid}", async (
            Guid id, IQueryHandler<GetHelpImage, byte[]?> handler, HttpResponse response, CancellationToken stop) =>
            PhotoEndpoints.ToImage(await handler.HandleAsync(new GetHelpImage(id), stop), response));
        api.MapPost("/help", async (HttpContext http, HelpRequest r, ICommandHandler<AskHelp, HelpThreadView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AskHelp(
                r.Subject, r.DeviceId, r.Text, r.Image, r.Page, http.Visitor().Browser, Language.Current, r.Assistance, r.Password), stop)).ToHttp())
            .WithMetadata(new RequestSizeLimitAttribute(MaxBody));
        api.MapPost("/help/{id:guid}/messages", async (
            Guid id, HelpWriteRequest r, ICommandHandler<WriteHelp, HelpThreadView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new WriteHelp(id, r.Text, r.Image), stop)).ToHttp())
            .WithMetadata(new RequestSizeLimitAttribute(MaxBody));
        api.MapPost("/help/{id:guid}/close", async (Guid id, ICommandHandler<CloseHelp, HelpThreadView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CloseHelp(id), stop)).ToHttp());
    }
}
