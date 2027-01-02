using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Web;
using Kiwibi.Core.Compatibility;

namespace Kiwibi.Admin.Api;

/// <summary>La liste des appareils du commerce compatibles : ce qui change, mise en service, retour en arrière.</summary>
public static class CompatibleEndpoints
{
    public static void MapCompatible(this RouteGroupBuilder group)
    {
        group.MapGet("", async (IQueryHandler<GetCompatibleLists, CompatibleListsView> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetCompatibleLists(), stop));
        group.MapGet("/changes", async (string? sort, string? search, int? page, IQueryHandler<ListCompatibleChanges, Page<ChangeView>> handler, CancellationToken stop) =>
            QueryEnum.TryRead<ChangeSort>(sort, out var asked)
                ? Results.Ok(await handler.HandleAsync(new ListCompatibleChanges(asked ?? ChangeSort.Added, search, page ?? 1), stop)) : Results.BadRequest());
        group.MapPost("/check", async (HttpContext http, ICommandHandler<CheckCompatible, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CheckCompatible(http.Visitor()), stop)).ToHttp());
        group.MapPost("/serve", async (ServeBody body, HttpContext http, ICommandHandler<ServeCompatible, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ServeCompatible(body.Id, http.Visitor()), stop)).ToHttp());
        group.MapPost("/{id:guid}/ignore", async (Guid id, HttpContext http, ICommandHandler<IgnoreCompatible, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new IgnoreCompatible(id, http.Visitor()), stop)).ToHttp());
    }
}

/// <param name="Id">Null : revenir à la liste livrée avec Kiwibi.</param>
public sealed record ServeBody(Guid? Id);
