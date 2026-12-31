using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Application.Infrastructure.Ai;

/// <summary>
/// Chiffre un secret avant de le ranger en base. Une copie de la base ne suffit pas à s'en servir ; perdre les clés de
/// DataProtection oblige à le ressaisir ou à le renouveler.
/// </summary>
public abstract class SecretBox(IDataProtectionProvider protection, string purpose)
{
    private readonly IDataProtector _protector = protection.CreateProtector(purpose);

    public byte[] Close(string secret) => _protector.Protect(Encoding.UTF8.GetBytes(secret));

    /// <summary>Null s'il n'est plus lisible.</summary>
    public string? Open(byte[] closed)
    {
        try { return Encoding.UTF8.GetString(_protector.Unprotect(closed)); }
        catch (CryptographicException) { return null; }
    }
}

/// <summary>Les clés d'IA des comptes : illisibles, elles sont à ressaisir.</summary>
public sealed class AiKeySafe(IDataProtectionProvider protection) : SecretBox(protection, "Kiwibi.Ai.Keys");
