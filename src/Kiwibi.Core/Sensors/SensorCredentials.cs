using System.Security.Cryptography;
using System.Text;
using Kiwibi.Core.Search;

namespace Kiwibi.Core.Sensors;

/// <summary>
/// L'accès d'un capteur du commerce : un nom d'utilisateur lisible, et un mot de passe tiré au hasard dont Kiwibi ne garde
/// que l'empreinte. Une empreinte rapide suffit : il a plus de 110 bits de hasard, personne ne l'a choisi.
/// </summary>
public static class SensorCredentials
{
    public const int MaxUserName = 40;
    public const int PasswordLength = 24;

    private const int MaxReadable = 24;
    private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";   // ni 0, o, 1, l, i : il est souvent recopié à la main

    /// <summary>« Réserve du haut » donne « reserve-du-haut-7k2mxp ».</summary>
    public static string NewUserName(string name)
    {
        var readable = new StringBuilder();
        foreach (var c in SearchText.Fold(name))
            if (char.IsAsciiLetterOrDigit(c)) readable.Append(c);
            else if (readable.Length > 0 && readable[^1] != '-') readable.Append('-');
        var start = readable.ToString();
        if (start.Length > MaxReadable) start = start[..MaxReadable];
        start = start.Trim('-');
        return $"{(start.Length == 0 ? "sensor" : start)}-{RandomNumberGenerator.GetString(Alphabet, 6)}";
    }

    public static string NewPassword() => RandomNumberGenerator.GetString(Alphabet, PasswordLength);

    public static byte[] Hash(ReadOnlySpan<byte> password) => SHA256.HashData(password);
    public static byte[] Hash(string password) => Hash(Encoding.UTF8.GetBytes(password));
}
