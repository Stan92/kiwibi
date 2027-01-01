using System.Buffers;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Channel;

namespace Kiwibi.Intake;

/// <summary>Un paquet plus grand que permis : la liaison est fermée.</summary>
public sealed class PacketTooLargeException(long length, int max) : Exception($"Paquet de {length} octets, {max} permis");

/// <summary>
/// Lit la taille annoncée de chaque paquet MQTT avant la bibliothèque. Celle-ci réserve la mémoire dès l'annonce, jusqu'à
/// 256 Mo, sans savoir encore qui parle : quelques inconnus suffiraient à remplir celle du serveur.
/// </summary>
public sealed class GuardedChannel(Stream stream, EndPoint? remote, int maxPacket) : IMqttChannel
{
    private const int LastLengthByte = 4;
    private int _lengthBytes;      // 0 : on attend le premier octet d'un paquet
    private long _length;
    private long _body;

    /// <summary>Élargi une fois le mot de passe vérifié.</summary>
    public int MaxPacket { get; set; } = maxPacket;

    public X509Certificate2? ClientCertificate => null;
    public EndPoint? RemoteEndPoint => remote;
    public EndPoint? LocalEndPoint => null;
    public bool IsSecureConnection => true;

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        var read = await stream.ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
        Follow(buffer.AsSpan(offset, read));
        return read;
    }

    public async Task WriteAsync(ReadOnlySequence<byte> buffer, bool isEndOfPacket, CancellationToken cancellationToken)
    {
        foreach (var part in buffer) await stream.WriteAsync(part, cancellationToken);
        if (isEndOfPacket) await stream.FlushAsync(cancellationToken);
    }

    public void Dispose() => stream.Dispose();

    /// <summary>Un paquet : un octet de sorte, un à quatre octets de taille (sept bits chacun), puis le corps.</summary>
    private void Follow(ReadOnlySpan<byte> received)
    {
        for (var i = 0; i < received.Length; i++)
        {
            if (_body > 0)
            {
                var skipped = (int)Math.Min(_body, received.Length - i);
                _body -= skipped;
                i += skipped - 1;
                continue;
            }
            if (_lengthBytes == 0) { (_lengthBytes, _length) = (1, 0); continue; }

            _length |= (long)(received[i] & 0x7F) << (7 * (_lengthBytes - 1));
            if (_length > MaxPacket) throw new PacketTooLargeException(_length, MaxPacket);
            if ((received[i] & 0x80) != 0 && _lengthBytes < LastLengthByte) { _lengthBytes++; continue; }
            (_body, _lengthBytes) = (_length, 0);
        }
    }
}
