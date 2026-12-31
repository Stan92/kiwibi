using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Web;
using Kiwibi.Core.Catalog;

namespace Kiwibi.Admin.Api;

/// <summary>Le vocabulaire commun : mesures, événements et ordres.</summary>
public static class CatalogEndpoints
{
    public static void MapCatalog(this RouteGroupBuilder api)
    {
        var catalog = api.MapGroup("/catalog");
        catalog.MapGet("/counts", async (IQueryHandler<GetCatalogCounts, CatalogCounts> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetCatalogCounts(), stop));

        foreach (var (path, kind) in new[] { ("measures", SignalKind.Measure), ("events", SignalKind.Event) })
        {
            catalog.MapGet($"/{path}", async (string? search, int? page, IQueryHandler<ListSignals, Page<SignalRow>> handler, CancellationToken stop) =>
                await handler.HandleAsync(new ListSignals(kind, search, page ?? 1), stop));
            catalog.MapPost($"/{path}", async (SignalBody body, HttpContext http, ICommandHandler<SaveSignal, SignalRow> handler, CancellationToken stop) =>
                (await handler.HandleAsync(new SaveSignal(body.Signal with { Kind = kind }, body.English, true, http.Visitor()), stop)).ToHttp());
            catalog.MapPut($"/{path}/{{code}}", async (string code, SignalBody body, HttpContext http, ICommandHandler<SaveSignal, SignalRow> handler, CancellationToken stop) =>
                (await handler.HandleAsync(new SaveSignal(body.Signal with { Code = code, Kind = kind }, body.English, false, http.Visitor()), stop)).ToHttp());
            catalog.MapDelete($"/{path}/{{code}}", async (string code, HttpContext http, ICommandHandler<RemoveCatalogEntry, Done> handler, CancellationToken stop) =>
                (await handler.HandleAsync(new RemoveCatalogEntry(CatalogUses.Signal, code, http.Visitor()), stop)).ToHttp());
        }

        catalog.MapGet("/orders", async (string? search, int? page, IQueryHandler<ListOrders, Page<OrderRow>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListOrders(search, page ?? 1), stop));
        catalog.MapPost("/orders", async (OrderBody body, HttpContext http, ICommandHandler<SaveOrder, OrderRow> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveOrder(body.Order, body.English, true, http.Visitor()), stop)).ToHttp());
        catalog.MapPut("/orders/{code}", async (string code, OrderBody body, HttpContext http, ICommandHandler<SaveOrder, OrderRow> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SaveOrder(body.Order with { Code = code }, body.English, false, http.Visitor()), stop)).ToHttp());
        catalog.MapDelete("/orders/{code}", async (string code, HttpContext http, ICommandHandler<RemoveCatalogEntry, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveCatalogEntry(CatalogUses.Order, code, http.Visitor()), stop)).ToHttp());
    }
}

/// <summary>Une entrée du catalogue et son nom en anglais.</summary>
public sealed record SignalBody(Signal Signal, string? English);

public sealed record OrderBody(Order Order, OrderNames? English);
