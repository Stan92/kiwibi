using Microsoft.AspNetCore.Http;

namespace Kiwibi.Application.Web;

/// <summary>Le résultat d'un cas d'usage, en réponse HTTP. Commun à Kiwibi et à son administration.</summary>
public static class HttpResults
{
    public static IResult ToHttp<T>(this Result<T> result) => result switch
    {
        { Error: { } error } => Results.Problem(error.Message.ToString(), statusCode: error.Kind switch
        {
            ErrorKind.Unauthorized => 401,
            ErrorKind.Forbidden => 403,
            ErrorKind.NotFound => 404,
            ErrorKind.Conflict => 409,
            ErrorKind.TooManyAttempts => 429,
            _ => 400,
        }),
        { Value: Done } => Results.NoContent(),
        _ => Results.Ok(result.Value),
    };
}
