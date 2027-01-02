using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Weather;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Weather;

internal static class PlaceForecasts
{
    /// <summary>Le temps du premier de ces lieux qui est placé, position arrondie à 1 km. Null s'il n'y en a pas.</summary>
    public static async Task<Forecast?> FirstAsync(this IWeather weather, IQueryable<Place> places, CancellationToken stop)
    {
        var place = await places.Where(p => p.Latitude != null && p.Longitude != null).OrderBy(p => p.Name)
            .Select(p => new { p.Latitude, p.Longitude }).FirstOrDefaultAsync(stop);
        return place is null ? null
            : await weather.ForecastAsync(WeatherCodes.Blur(place.Latitude!.Value), WeatherCodes.Blur(place.Longitude!.Value), stop);
    }
}

/// <summary>La météo d'un lieu, pour l'accueil. Null s'il n'est pas placé, ou si le serveur n'a pas de service météo.</summary>
public sealed record GetPlaceWeather(Guid PlaceId);

public sealed class GetPlaceWeatherHandler(KiwibiDbContext db, IWeather? weather = null) : IQueryHandler<GetPlaceWeather, Forecast?>
{
    public async Task<Forecast?> HandleAsync(GetPlaceWeather query, CancellationToken stop) =>
        weather is null ? null : await weather.FirstAsync(db.Places.Where(p => p.Id == query.PlaceId), stop);
}
