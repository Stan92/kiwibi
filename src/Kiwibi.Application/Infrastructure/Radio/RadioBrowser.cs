using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Radio;
using Kiwibi.Core.Catalog;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Radio;

/// <summary>L'annuaire radio-browser.info, tenu par des bénévoles. N'importe qui peut y écrire : tout est vérifié.</summary>
public sealed class RadioBrowser(HttpClient http, RadioBrowser.Guard guard) : IRadioDirectory
{
    private const int MaxResults = 40;

    /// <summary>Gardé d'une demande à l'autre, pour que le coupe-circuit se souvienne des échecs.</summary>
    public sealed class Guard
    {
        public ResiliencePipeline Pipeline { get; } = Resilience.Control();
    }

    private sealed record Found(
        string? Name, [property: JsonPropertyName("url_resolved")] string? Url, string? Codec, int Bitrate, int Hls);

    public async Task<List<StationView>> SearchAsync(StationSearch search, CancellationToken stop)
    {
        try
        {
            var found = await guard.Pipeline.ExecuteAsync(async token => await AskAsync(search, token), stop);
            return [.. found.Select(Read).OfType<StationView>().DistinctBy(s => s.Url).Take(MaxResults)];
        }
        catch (Exception e) when (e is BrokenCircuitException or TimeoutRejectedException) { throw Unavailable(); }
    }

    private async Task<Found[]> AskAsync(StationSearch search, CancellationToken stop)
    {
        // Les plus écoutées d'abord ; l'annuaire écarte lui-même celles qui sont en panne.
        var query = new StringBuilder("json/stations/search?hidebroken=true&order=clickcount&reverse=true&limit=80");
        if (!string.IsNullOrEmpty(search.Name)) query.Append("&name=").Append(Uri.EscapeDataString(search.Name));
        else if (!string.IsNullOrEmpty(search.Genre)) query.Append("&tag=").Append(Uri.EscapeDataString(search.Genre));
        if (search.FrenchOnly) query.Append("&countrycode=FR");
        try
        {
            return await http.GetFromJsonAsync<Found[]>(query.ToString(), stop) ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException) { throw Unavailable(); }
    }

    /// <summary>Null si une carte ne saurait pas la lire : elles lisent le MP3 et l'AAC, en flux direct (pas de HLS).</summary>
    private static StationView? Read(Found found)
    {
        if (found is not { Name: { } name, Url: { } url, Codec: "MP3" or "AAC" or "AAC+", Hls: 0 }) return null;
        name = Shorten(string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        return Stations.IsValid($"{name}\t{url}") ? new StationView(name, url, found.Codec, found.Bitrate) : null;
    }

    private static string Shorten(string name)
    {
        while (Encoding.UTF8.GetByteCount(name) > Stations.MaxNameBytes)
            name = name[..^(char.IsLowSurrogate(name[^1]) && name.Length > 1 ? 2 : 1)];
        return name.TrimEnd();
    }

    private static ServiceUnavailableException Unavailable() => new(T("L'annuaire des stations ne répond pas."));
}
