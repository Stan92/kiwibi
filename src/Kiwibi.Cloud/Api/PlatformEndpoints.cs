using System.Security.Cryptography;
using System.Text;
using Kiwibi.Application.Ai;
using Kiwibi.Core.Ai;
using Microsoft.AspNetCore.Mvc;

namespace Kiwibi.Cloud.Api;

public sealed record PlatformKeyRequest(string? Key);

/// <summary>
/// L'adresse interne où l'administration confie ses clés d'IA à Kiwibi, pour Kiwa dans les espaces d'essai et le compte
/// de démonstration. Elle n'existe que si le secret commun est réglé (Kiwibi:InternalSecret), et répond « introuvable » à
/// qui ne le donne pas : nginx ne la sert pas, l'administration la joint par le réseau des conteneurs.
/// </summary>
public static class PlatformEndpoints
{
    public const string Path = "/internal/platform";
    public const string Header = "X-Kiwibi-Internal";
    /// <summary>Un secret plus court ne protège rien : l'adresse n'existe pas.</summary>
    public const int MinimumSecret = 32;

    public static void MapPlatform(this WebApplication app)
    {
        if (app.Configuration["Kiwibi:InternalSecret"] is not { Length: >= MinimumSecret } setting) return;
        var secret = Encoding.UTF8.GetBytes(setting);
        var group = app.MapGroup(Path).AddEndpointFilter(async (context, next) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.HttpContext.Request.Headers[Header].ToString()), secret)
                ? await next(context) : Results.NotFound());

        // La clé a déjà été vérifiée auprès du service par l'administration.
        group.MapPut("/ai-keys/{provider}", async (string provider, PlatformKeyRequest r, [FromServices] PlatformKeyDesk desk, CancellationToken stop) =>
        {
            if (!AiKeys.TryParse(provider, out var known) || r.Key?.Trim() is not { Length: > 0 } key) return Results.BadRequest();
            await desk.KeepAsync(known, key, stop);
            return Results.NoContent();
        });
        group.MapDelete("/ai-keys/{provider}", async (string provider, [FromServices] PlatformKeyDesk desk, CancellationToken stop) =>
        {
            if (!AiKeys.TryParse(provider, out var known)) return Results.NotFound();
            await desk.DropAsync(known, stop);
            return Results.NoContent();
        });
    }
}
