namespace Kiwibi.Core.Sky;

/// <summary>Ce que le soleil fait à l'horizon.</summary>
public enum SunEvent { Rise, Set }

/// <summary>Le soleil d'un jour, en un lieu. Null : il ne se lève pas, ne se couche pas, ou la nuit ne tombe pas.</summary>
/// <param name="Dawn">La nuit finit : la clarté du matin commence.</param>
/// <param name="Dusk">La nuit commence : la clarté du soir a disparu.</param>
public sealed record SunDay(DateOnly Day, DateTimeOffset? Dawn, DateTimeOffset? Rise, DateTimeOffset? Set, DateTimeOffset? Dusk);

/// <summary>
/// La position du soleil, d'après les équations de la NOAA : juste à une ou deux minutes près sous nos latitudes. Ni le
/// relief ni les nuages ne comptent.
/// </summary>
public static class Sun
{
    /// <summary>Le bord supérieur du soleil touche l'horizon : son rayon, et l'air qui courbe la lumière.</summary>
    public const double Horizon = -0.833;
    /// <summary>La fin du crépuscule civil : il fait nuit.</summary>
    public const double Night = -6;

    public static SunDay Of(DateOnly day, TimeZoneInfo zone, double latitude, double longitude) => new(day,
        At(day, zone, latitude, longitude, SunEvent.Rise, Night), At(day, zone, latitude, longitude, SunEvent.Rise),
        At(day, zone, latitude, longitude, SunEvent.Set), At(day, zone, latitude, longitude, SunEvent.Set, Night));

    /// <summary>L'instant, à la minute, où le soleil passe cette hauteur ce jour-là. Null : il ne la passe pas.</summary>
    public static DateTimeOffset? At(DateOnly day, TimeZoneInfo zone, double latitude, double longitude, SunEvent what, double height = Horizon)
    {
        var noon = Noon(day, zone, longitude);
        var at = noon;
        // La déclinaison change dans la journée : on recommence depuis l'instant trouvé.
        for (var i = 0; i < 3; i++)
        {
            var (declination, equation) = Position(at);
            var (lat, dec) = (Radians(latitude), Radians(declination));
            var cosine = (Math.Sin(Radians(height)) - Math.Sin(lat) * Math.Sin(dec)) / (Math.Cos(lat) * Math.Cos(dec));
            if (cosine is not (>= -1 and <= 1)) return null;
            var angle = Degrees(Math.Acos(cosine)) * 4;   // un degré : quatre minutes
            at = Midnight(noon, longitude).AddMinutes(720 - 4 * longitude - equation + (what == SunEvent.Set ? angle : -angle));
        }
        var minute = TimeSpan.TicksPerMinute;
        return new DateTimeOffset((at.UtcTicks + minute / 2) / minute * minute, TimeSpan.Zero);
    }

    /// <summary>La hauteur du soleil au-dessus de l'horizon, en degrés.</summary>
    public static double Height(DateTimeOffset at, double latitude, double longitude)
    {
        var (declination, equation) = Position(at);
        var angle = (at.UtcDateTime.TimeOfDay.TotalMinutes + equation + 4 * longitude) / 4 - 180;
        var (lat, dec) = (Radians(latitude), Radians(declination));
        return Degrees(Math.Asin(Math.Sin(lat) * Math.Sin(dec) + Math.Cos(lat) * Math.Cos(dec) * Math.Cos(Radians(angle))));
    }

    public static bool IsNight(DateTimeOffset at, double latitude, double longitude) => Height(at, latitude, longitude) < Night;

    /// <summary>Midi au soleil, le jour demandé à l'heure du lieu : loin de Greenwich, ce peut être la veille en temps universel.</summary>
    private static DateTimeOffset Noon(DateOnly day, TimeZoneInfo zone, double longitude)
    {
        var noon = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero).AddMinutes(-4 * longitude);
        var gap = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(noon, zone).DateTime).DayNumber - day.DayNumber;
        return noon.AddDays(-gap);
    }

    /// <summary>Minuit en temps universel du jour dont ce midi est le midi.</summary>
    private static DateTimeOffset Midnight(DateTimeOffset noon, double longitude) => noon.AddMinutes(4 * longitude - 720);

    /// <summary>La déclinaison du soleil, en degrés, et l'avance du cadran solaire sur la montre, en minutes.</summary>
    private static (double Declination, double Equation) Position(DateTimeOffset at)
    {
        var t = (at - new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero)).TotalDays / 36525;
        var mean = Radians((280.46646 + t * (36000.76983 + t * 0.0003032)) % 360);
        var anomaly = Radians(357.52911 + t * (35999.05029 - 0.0001537 * t));
        var orbit = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);
        var center = Math.Sin(anomaly) * (1.914602 - t * (0.004817 + 0.000014 * t))
            + Math.Sin(2 * anomaly) * (0.019993 - 0.000101 * t) + Math.Sin(3 * anomaly) * 0.000289;
        var node = Radians(125.04 - 1934.136 * t);
        var apparent = mean + Radians(center - 0.00569 - 0.00478 * Math.Sin(node));
        var tilt = Radians(23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60) / 60 + 0.00256 * Math.Cos(node));
        var y = Math.Pow(Math.Tan(tilt / 2), 2);
        var equation = y * Math.Sin(2 * mean) - 2 * orbit * Math.Sin(anomaly) + 4 * orbit * y * Math.Sin(anomaly) * Math.Cos(2 * mean)
            - 0.5 * y * y * Math.Sin(4 * mean) - 1.25 * orbit * orbit * Math.Sin(2 * anomaly);
        return (Degrees(Math.Asin(Math.Sin(tilt) * Math.Sin(apparent))), 4 * Degrees(equation));
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180;
    private static double Degrees(double radians) => radians * 180 / Math.PI;
}
