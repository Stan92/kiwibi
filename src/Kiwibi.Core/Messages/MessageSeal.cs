using System.Security.Cryptography;
using System.Text;

namespace Kiwibi.Core.Messages;

/// <summary>
/// Chiffre un message pour un seul appareil (AES-256-GCM), en plus du chiffrement de la liaison : Mosquitto et
/// une passerelle le transportent sans pouvoir le lire ni le modifier.
/// Format : un octet de version, 12 octets tirés au hasard, le message chiffré, 16 octets de contrôle.
/// L'adresse MQTT est contrôlée aussi : un message recopié vers une autre adresse est refusé.
/// </summary>
public static class MessageSeal
{
    public const int Overhead = 1 + NonceSize + TagSize;

    private const byte Version = 1;
    private const int NonceSize = 12, TagSize = 16;

    public static byte[] Close(byte[] secret, string topic, ReadOnlySpan<byte> message)
    {
        var closed = new byte[message.Length + Overhead];
        closed[0] = Version;
        var nonce = closed.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(secret, TagSize);
        aes.Encrypt(nonce, message, closed.AsSpan(1 + NonceSize, message.Length), closed.AsSpan(closed.Length - TagSize),
            Encoding.UTF8.GetBytes(topic));
        return closed;
    }

    /// <summary>Null si le message n'a pas été écrit avec cette clé, pour cette adresse, ou s'il a été modifié.</summary>
    public static byte[]? Open(byte[] secret, string topic, ReadOnlySpan<byte> closed)
    {
        if (closed.Length < Overhead || closed[0] != Version) return null;
        var message = new byte[closed.Length - Overhead];
        using var aes = new AesGcm(secret, TagSize);
        try
        {
            aes.Decrypt(closed.Slice(1, NonceSize), closed[(1 + NonceSize)..^TagSize], closed[^TagSize..], message,
                Encoding.UTF8.GetBytes(topic));
            return message;
        }
        catch (AuthenticationTagMismatchException) { return null; }
    }
}
