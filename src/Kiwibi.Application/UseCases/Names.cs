using System.ComponentModel.DataAnnotations;

namespace Kiwibi.Application;

/// <summary>Une position sur la carte, en degrés.</summary>
public sealed record Position(double Latitude, double Longitude)
{
    public bool IsValid => Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;

    public static Position? From(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lng ? new Position(lat, lng) : null;
}

public static class Names
{
    public const int MaxLength = 60;

    public static readonly Error Bad = Error.Invalid(T($"Donnez un nom de 1 à {MaxLength} caractères."));
    public static readonly Error BadPosition = Error.Invalid(T("Cette position n'existe pas."));

    /// <summary>Un nom saisi par quelqu'un, nettoyé. Null s'il est vide ou trop long.</summary>
    public static string? Clean(string? name)
    {
        name = name?.Trim().Replace("\0", "");
        return name is { Length: >= 1 and <= MaxLength } ? name : null;
    }
}

public static class Emails
{
    public static readonly Error Taken = new(ErrorKind.Conflict, T("Cette adresse e-mail est déjà utilisée."));
    public static readonly Error Bad = Error.Invalid(T("Cette adresse e-mail n'est pas valide."));

    /// <summary>L'adresse sans espaces autour. Null si elle ne peut pas exister.</summary>
    public static string? Clean(string? email)
    {
        email = email?.Trim();
        return email is { Length: <= 254 } && new EmailAddressAttribute().IsValid(email) ? email : null;
    }
}
