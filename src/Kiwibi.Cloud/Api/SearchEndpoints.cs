using Kiwibi.Application;
using Kiwibi.Application.Search;

namespace Kiwibi.Cloud.Api;

public static class SearchEndpoints
{
    /// <summary>La recherche globale : appelée par la fenêtre de recherche 250 ms après la dernière touche.</summary>
    public static void MapSearch(this IEndpointRouteBuilder api) =>
        api.MapGet("/search", (string? q, IQueryHandler<SearchAccount, List<SearchResult>> handler, CancellationToken stop) =>
            handler.HandleAsync(new SearchAccount(q), stop)).ForAssistance(AssistanceUse.Read);
}
