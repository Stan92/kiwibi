using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Maps;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Geocoding;

/// <summary>Cherche les adresses sur un serveur Nominatim, celui d'OpenStreetMap ou le sien.</summary>
public sealed class NominatimGeocoder(HttpClient http, NominatimGeocoder.Guard guard) : IGeocoder
{
    private const int MaxResults = 5;

    /// <summary>Gardé d'une demande à l'autre, pour que le coupe-circuit se souvienne des échecs.</summary>
    public sealed class Guard
    {
        public ResiliencePipeline Pipeline { get; } = Resilience.Control();
    }

    // Les coordonnées arrivent sous forme de texte, avec un point décimal.
    private sealed record Found([property: JsonPropertyName("display_name")] string? Name, string? Lat, string? Lon);

    public async Task<List<AddressView>> SearchAsync(string text, CancellationToken stop)
    {
        try
        {
            var found = await guard.Pipeline.ExecuteAsync(async token => await AskAsync(text, token), stop);
            return [.. found.Select(Read).OfType<AddressView>()];
        }
        catch (Exception e) when (e is BrokenCircuitException or TimeoutRejectedException) { throw Unavailable(); }
    }

    private async Task<Found[]> AskAsync(string text, CancellationToken stop)
    {
        try
        {
            return await http.GetFromJsonAsync<Found[]>(
                $"search?format=jsonv2&accept-language=fr&limit={MaxResults}&q={Uri.EscapeDataString(text)}", stop) ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException) { throw Unavailable(); }
    }

    private static AddressView? Read(Found found) =>
        double.TryParse(found.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
        && double.TryParse(found.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
        && found.Name is { Length: > 0 } name
        && new Position(latitude, longitude) is { IsValid: true } position
            ? new AddressView(name, position) : null;

    private static ServiceUnavailableException Unavailable() => new(T("La recherche d'adresse ne répond pas."));
}
