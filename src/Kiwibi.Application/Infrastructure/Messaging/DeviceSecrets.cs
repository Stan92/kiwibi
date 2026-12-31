using System.Security.Cryptography;
using System.Text.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Core;
using Kiwibi.Core.Messages;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>
/// Chiffre et déchiffre les messages de chaque appareil. Son secret est lui-même chiffré dans la base : une copie
/// de la base ne suffit pas pour lire les messages. Perdre les clés de DataProtection oblige à renouveler
/// la clé de toutes les cartes.
/// </summary>
public sealed class DeviceSecrets(IDataProtectionProvider protection, ILogger<DeviceSecrets> logger) : IDeviceSecrets
{
    private readonly IDataProtector _protector = protection.CreateProtector("Kiwibi.Devices.Secret");

    public string Protect(string key) => Convert.ToBase64String(_protector.Protect(DeviceKey.Secret(key)));

    /// <summary>Null si l'appareil n'a pas de secret lisible : il faut renouveler sa clé.</summary>
    public byte[]? Close<T>(Device device, string topic, T message) => SecretOf(device) is { } secret
        ? MessageSeal.Close(secret, topic, JsonSerializer.SerializeToUtf8Bytes(message, DeviceMessages.Json)) : null;

    public byte[]? Open(Device device, string topic, ReadOnlySpan<byte> closed) =>
        SecretOf(device) is { } secret ? MessageSeal.Open(secret, topic, closed) : null;

    private byte[]? SecretOf(Device device)
    {
        if (device.ProtectedSecret is null) return null;
        try { return _protector.Unprotect(Convert.FromBase64String(device.ProtectedSecret)); }
        catch (CryptographicException e)
        {
            logger.LogError("Secret de {Device} illisible, sa clé est à renouveler : {Reason}", device.Id, e.Message);
            return null;
        }
    }
}
