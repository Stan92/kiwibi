namespace Kiwibi.Core.Geolocation;

/// <summary>Ce qu'une base d'adresses IP (format MaxMind : DB-IP, GeoLite2) sait d'une adresse, dit en quelques mots.</summary>
public static class IpPlaces
{
    public const int MaxLength = 100;

    /// <summary>
    /// « Ville, Pays », ou le pays seul. Le pays est en français s'il existe dans la base ; la ville n'y est qu'en
    /// anglais. Null si la base ne sait rien : adresse privée, ou inconnue.
    /// </summary>
    public static string? Describe(IReadOnlyDictionary<string, object>? record)
    {
        if (record is null) return null;
        var (city, country) = (Name(record, "city", "en"), Name(record, "country", "fr") ?? Name(record, "country", "en"));
        var place = string.Join(", ", new[] { city, country }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return place.Length == 0 ? null : place.Length > MaxLength ? place[..MaxLength] : place;
    }

    private static string? Name(IReadOnlyDictionary<string, object> record, string part, string language) =>
        record.GetValueOrDefault(part) is IReadOnlyDictionary<string, object> found
        && found.GetValueOrDefault("names") is IReadOnlyDictionary<string, object> names
            ? names.GetValueOrDefault(language) as string : null;
}
