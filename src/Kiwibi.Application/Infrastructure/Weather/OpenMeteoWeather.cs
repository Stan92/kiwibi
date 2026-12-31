using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Weather;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Weather;

/// <summary>
/// Les prévisions d'Open-Meteo (données sous licence CC BY 4.0). Son offre gratuite est réservée à un usage non
/// commercial : pour un service vendu, l'adresse et la clé de son offre payante se règlent dans <c>Kiwibi:Weather</c>.
/// </summary>
public sealed class OpenMeteoWeather(HttpClient http, OpenMeteoWeather.Guard guard, WeatherSettings settings, TimeProvider clock) : IWeather
{
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(30);
    private const int MaxKept = 2000;

    /// <summary>Gardé d'une demande à l'autre : le coupe-circuit se souvient des échecs, et les réponses servent un moment.</summary>
    public sealed class Guard
    {
        public ResiliencePipeline Pipeline { get; } = Resilience.Control();
        internal ConcurrentDictionary<(double, double), (DateTimeOffset At, Forecast Forecast)> Recent { get; } = [];
    }

    private sealed record Found(Current? Current, Daily? Daily);

    private sealed record Current(
        string? Time,
        [property: JsonPropertyName("weather_code")] int? Code,
        [property: JsonPropertyName("temperature_2m")] double? Temperature,
        [property: JsonPropertyName("relative_humidity_2m")] double? Humidity,
        [property: JsonPropertyName("wind_speed_10m")] double? Wind);

    private sealed record Daily(
        string[]? Time,
        [property: JsonPropertyName("weather_code")] int?[]? Code,
        [property: JsonPropertyName("temperature_2m_min")] double?[]? Min,
        [property: JsonPropertyName("temperature_2m_max")] double?[]? Max,
        [property: JsonPropertyName("precipitation_sum")] double?[]? Rain,
        [property: JsonPropertyName("precipitation_probability_max")] double?[]? RainChance,
        [property: JsonPropertyName("wind_speed_10m_max")] double?[]? Wind);

    public async Task<Forecast> ForecastAsync(double latitude, double longitude, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (guard.Recent.TryGetValue((latitude, longitude), out var kept) && now - kept.At < Kept) return kept.Forecast;
        Forecast forecast;
        try
        {
            forecast = Read(await guard.Pipeline.ExecuteAsync(async token => await AskAsync(latitude, longitude, token), stop));
        }
        catch (Exception e) when (e is BrokenCircuitException or TimeoutRejectedException) { throw Unavailable(); }
        if (guard.Recent.Count >= MaxKept) guard.Recent.Clear();
        guard.Recent[(latitude, longitude)] = (now, forecast);
        return forecast;
    }

    private async Task<Found> AskAsync(double latitude, double longitude, CancellationToken stop)
    {
        var at = string.Create(CultureInfo.InvariantCulture, $"latitude={latitude}&longitude={longitude}");
        var key = string.IsNullOrWhiteSpace(settings.ApiKey) ? "" : $"&apikey={Uri.EscapeDataString(settings.ApiKey.Trim())}";
        try
        {
            return await http.GetFromJsonAsync<Found>(
                $"forecast?{at}&timezone=auto&forecast_days={IWeather.MaxDays}"
                + "&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m"
                + "&daily=weather_code,temperature_2m_min,temperature_2m_max,precipitation_sum,precipitation_probability_max,wind_speed_10m_max"
                + key, stop) ?? throw Unavailable();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException) { throw Unavailable(); }
    }

    private static Forecast Read(Found found)
    {
        var now = found.Current is { } c ? new WeatherNow(c.Time?.Replace('T', ' '), c.Code, c.Temperature, c.Humidity, c.Wind) : null;
        var d = found.Daily;
        var days = new List<WeatherDay>();
        for (var i = 0; i < (d?.Time?.Length ?? 0); i++)
            days.Add(new WeatherDay(d!.Time![i], At(d.Code, i), At(d.Min, i), At(d.Max, i), At(d.Rain, i), At(d.RainChance, i), At(d.Wind, i)));
        return new Forecast(now, days);
    }

    private static T? At<T>(T?[]? values, int index) where T : struct => values is not null && index < values.Length ? values[index] : null;

    private static ServiceUnavailableException Unavailable() => new(T("Le service météo ne répond pas."));
}

/// <param name="Url">Vide : pas de météo.</param>
/// <param name="ApiKey">Celle de l'offre payante, s'il y en a une.</param>
public sealed record WeatherSettings(string? Url = null, string? ApiKey = null);
