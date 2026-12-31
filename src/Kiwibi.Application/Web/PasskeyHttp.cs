using System.Text.Json;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.AspNetCore.Http;

namespace Kiwibi.Application.Web;

/// <summary>La réponse du navigateur (<c>PublicKeyCredential.toJSON()</c>), l'état reçu avec les options, et le nom d'une clé créée.</summary>
public sealed record PasskeyRequest(JsonElement? Credential, string? State, string? Name = null)
{
    public string? CredentialJson => Credential?.GetRawText();
}

public sealed record PasskeyNameRequest(string? Name);

/// <summary>Commun à Kiwibi et à l'administration.</summary>
public static class PasskeyHttp
{
    /// <summary>Les options en JSON tel quel, pour <c>PublicKeyCredential.parse…FromJSON</c>, et l'état à rendre.</summary>
    public static IResult ToChallenge(this Result<PasskeyChallenge> result, HttpContext http)
    {
        if (result.Error is not null) return result.ToHttp();
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new { options = JsonDocument.Parse(result.Value!.Options).RootElement, state = result.Value.State });
    }
}
