using System.Security.Cryptography;
using System.Text;

namespace Kiwibi.Core;

/// <summary>
/// La clé d'un appareil, montrée une seule fois. Elle a deux moitiés : la première ouvre l'accès à Mosquitto,
/// qui la reçoit donc ; la seconde chiffre les messages, et ne circule jamais.
/// </summary>
public static class DeviceKey
{
    public const int Length = 2 * Half;

    private const int Half = 32;
    private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);

    public static string Password(string key) => key[..Half];

    /// <summary>La clé AES-256 des messages. Tirée au hasard, la seconde moitié n'a pas besoin d'une dérivation lente.</summary>
    public static byte[] Secret(string key) => SHA256.HashData(Encoding.ASCII.GetBytes(key[Half..]));
}
