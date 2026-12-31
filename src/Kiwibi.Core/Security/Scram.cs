using System.Security.Cryptography;
using System.Text;

namespace Kiwibi.Core.Security;

/// <summary>
/// Ce que PostgreSQL garde d'un mot de passe (méthode SCRAM-SHA-256, RFC 7677). Le donner à « ALTER ROLE » à la
/// place du mot de passe : la commande peut finir dans un journal sans le dévoiler.
/// </summary>
public static class Scram
{
    private const int Iterations = 4096;

    public static string Verifier(string password, byte[]? salt = null)
    {
        salt ??= RandomNumberGenerator.GetBytes(16);
        var salted = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        var client = HMACSHA256.HashData(salted, "Client Key"u8);
        var server = HMACSHA256.HashData(salted, "Server Key"u8);
        return $"SCRAM-SHA-256${Iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(SHA256.HashData(client))}:{Convert.ToBase64String(server)}";
    }
}
