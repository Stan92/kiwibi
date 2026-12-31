namespace Kiwibi.Application.Weather;

/// <summary>Le temps qu'il fait et qu'il fera à une position, à l'heure de l'endroit.</summary>
public sealed record Forecast(WeatherNow? Now, List<WeatherDay> Days);

public sealed record WeatherNow(string? At, int? Code, double? Temperature, double? Humidity, double? Wind);

/// <param name="Rain">En millimètres sur la journée.</param>
/// <param name="RainChance">En pour cent, au plus haut de la journée.</param>
/// <param name="Wind">En km/h, au plus fort de la journée.</param>
public sealed record WeatherDay(string Day, int? Code, double? Min, double? Max, double? Rain, double? RainChance, double? Wind);

/// <summary>Un service de prévisions. Il ne reçoit qu'une position déjà arrondie.</summary>
public interface IWeather
{
    public const int MaxDays = 10;

    /// <summary>Lève <see cref="ServiceUnavailableException"/> si le service ne répond pas.</summary>
    Task<Forecast> ForecastAsync(double latitude, double longitude, CancellationToken stop);
}
