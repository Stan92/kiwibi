using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Application.Infrastructure.Security;

/// <summary>
/// Chiffre les photos gardées : elles montrent l'intérieur des maisons, et une copie de la base ne doit pas suffire
/// pour les voir. Perdre les clés de DataProtection rend les photos illisibles.
/// </summary>
public sealed class PhotoSafe(IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("Kiwibi.Photos");

    public byte[] Close(ReadOnlyMemory<byte> jpeg) => _protector.Protect(jpeg.ToArray());

    /// <summary>Null si la clé qui l'a chiffrée n'existe plus.</summary>
    public byte[]? Open(byte[] content)
    {
        try { return _protector.Unprotect(content); }
        catch (CryptographicException) { return null; }
    }
}
