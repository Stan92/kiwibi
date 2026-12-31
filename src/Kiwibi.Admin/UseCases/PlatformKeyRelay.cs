using System.Net.Http.Json;
using Kiwibi.Admin.Persistence;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>
/// Confie les clés d'IA de l'administration à Kiwibi, pour Kiwa dans les espaces d'essai et le compte de démonstration :
/// Kiwibi ne peut pas lire celles-ci, chiffrées avec les clés de l'administration. Par son adresse interne, jamais par
/// Internet. Sans réglages (Kiwibi:Admin:KiwibiInternalUrl, Kiwibi:InternalSecret), rien n'est envoyé.
/// </summary>
public sealed class PlatformKeyRelay(HttpClient http, ILogger<PlatformKeyRelay> logger)
{
    public const string Header = "X-Kiwibi-Internal";

    public bool Enabled => http.BaseAddress is not null;

    /// <summary>Vrai si Kiwibi l'a reçue. Un échec est noté au journal, sans la clé.</summary>
    public async Task<bool> SendAsync(AiProvider provider, string key, CancellationToken stop) =>
        await TryAsync(provider, () => http.PutAsJsonAsync($"internal/platform/ai-keys/{AiKeys.Code(provider)}", new { key }, stop));

    public async Task<bool> DropAsync(AiProvider provider, CancellationToken stop) =>
        await TryAsync(provider, () => http.DeleteAsync($"internal/platform/ai-keys/{AiKeys.Code(provider)}", stop));

    private async Task<bool> TryAsync(AiProvider provider, Func<Task<HttpResponseMessage>> send)
    {
        if (!Enabled) return true;
        try
        {
            using var response = await send();
            if (response.IsSuccessStatusCode) return true;
            logger.LogWarning("Kiwibi a refusé la clé {Provider} de l'administration : {Status}", provider, (int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Kiwibi injoignable pour la clé {Provider} de l'administration : {Kind}", provider, e.GetType().Name);
        }
        return false;
    }
}

/// <summary>
/// Au démarrage, confie de nouveau toutes les clés à Kiwibi : il a pu être remis à neuf, ou démarrer après. Réessaie
/// chaque minute jusqu'à ce qu'il les ait toutes reçues.
/// </summary>
public sealed class PlatformKeyStartup(IServiceScopeFactory scopes, PlatformKeyRelayOptions options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!options.Enabled) return;
        while (!stop.IsCancellationRequested)
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
                var safe = scope.ServiceProvider.GetRequiredService<AiKeySafe>();
                var relay = scope.ServiceProvider.GetRequiredService<PlatformKeyRelay>();
                var keys = await db.AiKeys.AsNoTracking().Where(k => k.RefusedAt == null).ToListAsync(stop);
                var sent = true;
                foreach (var key in keys)
                    if (safe.Open(key.Content) is { } plain) sent &= await relay.SendAsync(key.Provider, plain, stop);
                if (sent) return;
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stop);
        }
    }
}

/// <summary>Les réglages lus une fois : l'adresse interne de Kiwibi et le secret commun.</summary>
public sealed record PlatformKeyRelayOptions(Uri? KiwibiUrl, string Secret)
{
    public const int MinimumSecret = 32;
    public bool Enabled => KiwibiUrl is not null && Secret.Length >= MinimumSecret;

    public static PlatformKeyRelayOptions From(IConfiguration configuration) => new(
        Uri.TryCreate(configuration["Kiwibi:Admin:KiwibiInternalUrl"]?.TrimEnd('/') + "/", UriKind.Absolute, out var url)
            && url.Scheme is "http" or "https" ? url : null,
        configuration["Kiwibi:InternalSecret"] ?? "");
}
