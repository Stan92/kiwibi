using System.Text.Json;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Ai;

/// <summary>Un dessin composé par une IA d'après une description. Rien n'est envoyé à la carte : la personne le voit d'abord.</summary>
/// <param name="Previous">Le dessin affiché, à retoucher. Null : une feuille blanche.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record ComposeDrawing(string DeviceId, string? Description, string? Previous);

/// <param name="Caption">La légende, si la personne en a demandé une.</param>
public sealed record DrawingDraft(string Drawing, string? Caption);

public sealed class ComposeDrawingHandler(
    KiwibiDbContext db, CatalogCache catalogs, AiRouter router, AiCaller caller, Sandbox.SandboxQuota quota, ILogger<ComposeDrawingHandler> logger)
    : ICommandHandler<ComposeDrawing, DrawingDraft>
{
    public const int MaxDescription = 500;
    private const int MaxTokens = 8000;
    // nginx abandonne une demande restée une minute sans réponse.
    private static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(50);
    private static readonly Error Interrupted = new(ErrorKind.Conflict, T("Le dessin n'a pas abouti. Réessayez, ou simplifiez la description."));

    private const string Instructions = """
        Tu composes un petit dessin au trait, affiché sur l'écran sombre d'une carte électronique et redessiné trait par trait. Le sujet doit se reconnaître au premier regard, sans légende.

        La feuille est un carré : x va de 0 à gauche à 255 à droite, y va de 0 en haut à 255 en bas. Occupe-la largement, en laissant une marge de 15. Réserve d'abord à chaque sujet sa propre zone : deux sujets côte à côte ne se chevauchent pas. Place ensuite les grandes masses, puis ajoute les quelques détails qui font reconnaître le sujet : chaque chose demandée doit être présente et à sa place.

        Chaque forme est un trait, sans remplissage :
        - « line » : des segments entre les points ; pour fermer un contour, répète le premier point ; un seul point fait une pastille, utile pour un œil ;
        - « curve » : une courbe douce qui passe par tous les points ; à préférer pour les corps, les queues, la fumée ;
        - « ellipse » : deux points, les coins opposés de son cadre.

        Les points s'écrivent « x,y x,y ». Les traits qui se rejoignent partagent exactement le même point. Encres : 0 blanc, 1 bleu, 2 jaune, 3 vert, 4 rouge, 5 violet. Au plus 60 formes, et une dizaine de points par forme suffit.

        N'écris jamais de lettres dans le dessin. Si la personne demande d'écrire quelque chose (« avec écrit bonne fête »), mets ces mots dans « caption », en 60 caractères au plus : la carte les affiche sous le dessin. Sinon, laisse-la vide.

        Si un dessin existant est donné, retouche-le comme demandé et rends-le en entier ; garde ce qui n'est pas concerné. Si la demande décrit un tout autre sujet, recommence.
        """;

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(JsonElement.Parse("""
        {"type":"object","additionalProperties":false,"required":["shapes","caption"],"properties":{
          "shapes":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["kind","ink","points"],"properties":{
            "kind":{"type":"string","enum":["line","curve","ellipse"]},
            "ink":{"type":"integer","enum":[0,1,2,3,4,5]},
            "points":{"type":"string"}}}},
          "caption":{"type":"string"}}}
        """), "drawing");

    public async Task<Result<DrawingDraft>> HandleAsync(ComposeDrawing command, CancellationToken stop)
    {
        // Tout est vérifié avant l'appel, qui se paie.
        var description = command.Description?.Replace("\0", "").Trim();
        if (description is not { Length: > 0 and <= MaxDescription }) return Error.Invalid(T($"Décrivez le dessin en 1 à {MaxDescription} caractères."));
        var previous = string.IsNullOrEmpty(command.Previous) ? null : command.Previous;
        if (previous is not null && !Drawing.IsValid(previous)) return Error.Invalid(T("Le dessin à retoucher est illisible."));
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device) return Error.NotFound;
        var catalog = (await catalogs.GetAsync(stop)).For(device.Contract);
        if (!device.Capabilities.Any(c => catalog.FindOrder(c) is { Internal: false } o && o.Parameters.Any(p => p.Kind == ParameterKind.Drawing)))
            return Error.Invalid(T("Cet appareil n'affiche pas de dessin."));
        var models = await router.ModelsAsync(AiNeed.Drawing, stop);
        if (models.Count == 0) return new Error(ErrorKind.Conflict, T("Ce compte n'a pas de clé d'IA valable."));
        if (await quota.TakeAsync(stop) is { } spent) return spent;

        var asked = previous is null ? description
            : $"Dessin existant :\n{JsonSerializer.Serialize(Sketch.Of(previous).Shapes, JsonSerializerOptions.Web)}\n\nDemande :\n{description}";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(MaxDuration);
        try
        {
            var reply = await caller.CallAsync(AiNeed.Drawing, [new ChatMessage(ChatRole.User, asked)], new ChatOptions
            {
                Instructions = Instructions, MaxOutputTokens = MaxTokens, ResponseFormat = Format,
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Medium },
            }, models, null, limit.Token);
            if (reply.FinishReason == ChatFinishReason.ContentFilter)
                return new Error(ErrorKind.Conflict, T("Le service d'IA a refusé de dessiner cela."));
            var sketch = JsonSerializer.Deserialize<Sketch>(reply.Text, JsonSerializerOptions.Web);
            return sketch?.ToDrawing() is { } drawing ? new DrawingDraft(drawing, CaptionOf(sketch)) : Interrupted;
        }
        catch (AiStoppedException e) { return new Error(ErrorKind.Conflict, e.Reason); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return Interrupted; }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Sans son message : celui d'un service d'IA peut contenir un bout de la description ou de la clé.
            logger.LogWarning("Dessin interrompu : {Kind}", e.GetType().Name);
            return Interrupted;
        }
    }

    private static string? CaptionOf(Sketch sketch)
    {
        var caption = string.Join(' ', (sketch.Caption ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return caption.Length == 0 ? null : caption[..Math.Min(caption.Length, Sketch.MaxCaption)];
    }
}
