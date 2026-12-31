using System.Security.Cryptography;
using System.Text;

namespace Kiwibi.Core.Security;

/// <summary>Ce qui protège la liaison d'une application extérieure (OAuth 2.1).</summary>
public static class AppLinks
{
    /// <summary>
    /// L'adresse où renvoyer la personne est-elle bien celle de cette application ? Au caractère près, sauf pour un
    /// programme de son propre ordinateur : il écoute sur un port libre, différent à chaque fois.
    /// </summary>
    public static bool IsReturnAddress(string registered, string? asked)
    {
        if (asked is null) return false;
        if (asked == registered) return true;
        if (!Uri.TryCreate(registered, UriKind.Absolute, out var known) || known is not { Scheme: "http", Host: "localhost" or "127.0.0.1" }) return false;
        // Recomposée à partir de son seul port : rien d'autre ne peut s'y cacher.
        return Uri.TryCreate(asked, UriKind.Absolute, out var local) && asked == $"http://{known.Host}:{local.Port}{known.AbsolutePath}";
    }

    /// <summary>Une empreinte SHA-256, écrite en base64 pour les adresses.</summary>
    public static bool IsChallenge(string? challenge) => challenge is { Length: 43 } && challenge.All(IsUrlSafe);

    /// <summary>Celui qui échange le code est-il celui qui l'a demandé ? Il est seul à connaître le secret de départ.</summary>
    public static bool Answers(string challenge, string? verifier) =>
        verifier is { Length: >= 43 and <= 128 } && verifier.All(c => IsUrlSafe(c) || c is '.' or '~')
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(challenge), Encoding.ASCII.GetBytes(Challenge(verifier)));

    public static string Challenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool IsUrlSafe(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
}
