using System.Security.Cryptography;
using System.Text;
using Kiwibi.Application.Sandbox;

namespace Kiwibi.Cloud.Api;

public sealed record SpaceRequest(string? Language);

/// <summary>
/// L'adresse interne où le bac à sable (Kiwibi.Sandbox) fait créer, remplir et effacer ses espaces. Elle n'existe que si
/// le secret commun est réglé, et répond « introuvable » à qui ne le donne pas : nginx ne la sert pas, le bac à sable la
/// joint par le réseau des conteneurs.
/// </summary>
public static class SandboxEndpoints
{
    public const string Path = "/internal/sandbox";
    public const string Header = "X-Kiwibi-Sandbox";

    public static void MapSandbox(this WebApplication app)
    {
        if (app.Services.GetService<SandboxSettings>() is not { } settings) return;
        var secret = Encoding.UTF8.GetBytes(settings.Secret);
        var group = app.MapGroup(Path).AddEndpointFilter(async (context, next) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.HttpContext.Request.Headers[Header].ToString()), secret)
                ? await next(context) : Results.NotFound());

        // 409 : le bac à sable est complet.
        group.MapPost("/spaces", async (SpaceRequest r, SandboxSpaces spaces, CancellationToken stop) =>
            await spaces.CreateAsync(r.Language, stop) is { } created ? Results.Ok(created) : Results.Conflict());
        // 409 : les cartes ne se sont pas encore toutes décrites, le bac à sable redemande un peu plus tard.
        group.MapPost("/spaces/{space:guid}/seed", async (Guid space, SandboxSpaces spaces, CancellationToken stop) =>
            await spaces.SeedAsync(space, stop) switch { null => Results.NotFound(), false => Results.Conflict(), true => Results.NoContent() });
        group.MapGet("/spaces/{space:guid}/my-card", async (Guid space, SandboxSpaces spaces, CancellationToken stop) =>
            await spaces.MyCardAsync(space, stop) is { } card ? Results.Ok(card) : Results.NotFound());
        group.MapPost("/spaces/{space:guid}/ticket", async (Guid space, SandboxSpaces spaces, CancellationToken stop) =>
            await spaces.TicketAsync(space, stop) is { } code ? Results.Ok(new { code }) : Results.NotFound());
        // Effacer un espace qui ne l'est déjà plus n'est pas une erreur.
        group.MapDelete("/spaces/{space:guid}", async (Guid space, SandboxSpaces spaces, CancellationToken stop) =>
        {
            await spaces.DeleteAsync(space, stop);
            return Results.NoContent();
        });
    }
}
