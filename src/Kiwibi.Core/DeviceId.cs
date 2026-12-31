using System.Security.Cryptography;

namespace Kiwibi.Core;

/// <summary>L'identifiant d'un appareil : tiré au hasard, il ne change jamais et sert d'adresse MQTT.</summary>
public static class DeviceId
{
    public const int Length = 12;

    // Sans 0, 1, i, l ni o, faciles à confondre quand on les recopie.
    private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);

    public static bool IsValid(string? value) =>
        value is { Length: Length } && value.All(Alphabet.Contains);
}
