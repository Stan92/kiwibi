using Kiwibi.Application;
using Kiwibi.Application.Radio;

namespace Kiwibi.Cloud.Api;

public static class RadioEndpoints
{
    public static void MapRadio(this IEndpointRouteBuilder api) =>
        api.MapGet("/radio/stations", async (
            string? name, string? genre, bool? french, IQueryHandler<StationSearch, Result<List<StationView>>> handler,
            CancellationToken stop) =>
            (await handler.HandleAsync(new StationSearch(name, genre, french ?? false), stop)).ToHttp()).ForAssistance(AssistanceUse.Read);
}
