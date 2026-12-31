using System.Text.Json;
using Kiwibi.Application.Ai;
using Microsoft.AspNetCore.Http;

namespace Kiwibi.Application.Web;

/// <summary>La réponse d'un assistant, de Kiwibi ou de l'administration, telle que la page la lit.</summary>
public static class AssistantStream
{
    /// <summary>Un objet JSON par ligne, envoyé dès qu'il existe : la page écrit la réponse à mesure.</summary>
    public static async Task WriteAsync(AssistantAnswer answer, HttpContext http, JsonSerializerOptions json)
    {
        http.Response.ContentType = "application/x-ndjson";
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Accel-Buffering"] = "no";   // sinon, nginx attend d'en avoir assez pour l'envoyer
        await answer.RunAsync(async step =>
        {
            if (http.RequestAborted.IsCancellationRequested) return;   // la page est partie, la réponse continue pour l'historique
            object line = step switch
            {
                AssistantEvent.Reading e => new { type = "reading", e.Tool },
                AssistantEvent.Text e => new { type = "text", text = e.Value },
                AssistantEvent.Completed e => new { type = "done", conversation = e.ConversationId, e.Title, e.Provider, e.Sources, e.Proposals, e.Outputs },
                AssistantEvent.Failed e => new { type = "error", e.Message },
                _ => throw new InvalidOperationException(),
            };
            try
            {
                await http.Response.Body.WriteAsync((byte[])[.. JsonSerializer.SerializeToUtf8Bytes(line, json), (byte)'\n'], http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException) { }
        });
    }
}
