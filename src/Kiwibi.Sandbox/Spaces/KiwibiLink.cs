using System.Net;
using System.Net.Http.Json;

namespace Kiwibi.Sandbox.Spaces;

public sealed record SpaceCreated(Guid Account, DateTimeOffset ExpiresAt);

/// <param name="Code">Null si Kiwibi n'a pas d'adresse publique pour les cartes.</param>
public sealed record MyCard(string Id, string Key, string? Code);

public sealed record MyCardResponse(string Id, string Key, string? Code, IReadOnlyList<JournalLine> Journal);

/// <summary>
/// L'adresse interne de Kiwibi (/internal/sandbox) : c'est Kiwibi qui crée, remplit et efface un espace, jamais le
/// bac à sable directement dans ses tables.
/// </summary>
public sealed class KiwibiLink(HttpClient http)
{
    public const string Header = "X-Kiwibi-Sandbox";

    /// <summary>Null si le bac à sable est complet (limite réglée dans l'administration).</summary>
    public async Task<SpaceCreated?> CreateAsync(string language, CancellationToken stop)
    {
        using var response = await http.PostAsJsonAsync("internal/sandbox/spaces", new { language }, stop);
        if (response.StatusCode == HttpStatusCode.Conflict) return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SpaceCreated>(stop))!;
    }

    /// <summary>Vrai une fois le contenu de départ écrit (ou si l'espace n'existe plus) ; faux si les cartes ne sont pas encore décrites.</summary>
    public async Task<bool> SeedAsync(Guid space, CancellationToken stop)
    {
        using var response = await http.PostAsync($"internal/sandbox/spaces/{space}/seed", null, stop);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        if (response.StatusCode != HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>Le code qui ouvre Kiwibi au nom du visiteur ; null si Kiwibi ne connaît plus l'espace.</summary>
    public async Task<string?> TicketAsync(Guid space, CancellationToken stop)
    {
        using var response = await http.PostAsync($"internal/sandbox/spaces/{space}/ticket", null, stop);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Ticket>(stop))!.Code;
    }

    /// <summary>Null si Kiwibi ne connaît plus l'espace.</summary>
    public async Task<MyCard?> MyCardAsync(Guid space, CancellationToken stop)
    {
        using var response = await http.GetAsync($"internal/sandbox/spaces/{space}/my-card", stop);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<MyCard>(stop);
    }

    public async Task DeleteAsync(Guid space, CancellationToken stop)
    {
        using var response = await http.DeleteAsync($"internal/sandbox/spaces/{space}", stop);
        response.EnsureSuccessStatusCode();
    }

    private sealed record Ticket(string Code);
}
