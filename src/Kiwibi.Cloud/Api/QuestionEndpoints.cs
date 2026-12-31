using Kiwibi.Application;
using Kiwibi.Application.Scenarios;

namespace Kiwibi.Cloud.Api;

public sealed record AnswerRequest(bool Yes);

/// <summary>
/// Les questions des scénarios. Elles s'adressent à des personnes de la maison : aucune de ces adresses n'est ouverte à
/// l'assistance (pas de <c>ForAssistance</c>, à dessein).
/// </summary>
public static class QuestionEndpoints
{
    public static void MapQuestions(this IEndpointRouteBuilder api)
    {
        api.MapGet("/questions", (IQueryHandler<ListQuestions, List<QuestionView>> handler, CancellationToken stop) => handler.HandleAsync(new ListQuestions(), stop));
        api.MapGet("/questions/{id:guid}", async (Guid id, IQueryHandler<GetQuestion, QuestionView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetQuestion(id), stop) is { } question ? Results.Ok(question) : Results.NotFound());
        api.MapPost("/questions/{id:guid}/answer", async (Guid id, AnswerRequest r, ICommandHandler<AnswerQuestion, QuestionView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AnswerQuestion(id, r.Yes), stop)).ToHttp());
    }
}
