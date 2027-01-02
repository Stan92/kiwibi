using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Kiwibi.Simulator;

/// <summary>
/// Une fausse machine Modbus du réseau local, avec les cases d'un capteur XY-MD02 et un contact. Écrite à la main, sans la
/// bibliothèque du boîtier : une erreur commune aux deux ne passerait pas inaperçue. Elle se laisse régler comme une vraie : ses
/// contacts écrits et ses réglages, et rien d'autre.
/// </summary>
public sealed class ModbusMachine : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _end = new();
    private readonly Task _running;

    /// <summary>Ses cases, par table (1 : contacts écrits, 2 : contacts, 3 : réglages, 4 : mesures) et par numéro. Les autres sont refusées.</summary>
    public ConcurrentDictionary<(byte Table, int Address), ushort> Cells { get; init; } = new()
    {
        [(4, 1)] = 213, [(4, 2)] = 481, [(3, 257)] = 1, [(3, 258)] = 9600, [(3, 259)] = 0, [(3, 260)] = 0, [(2, 0)] = 0, [(1, 0)] = 0,
    };

    /// <summary>Ce qu'on lui a écrit, dans l'ordre : fonction et numéro de la première case.</summary>
    public ConcurrentQueue<(byte Function, int Address)> Written { get; } = new();
    /// <summary>Elle répond oui, et garde l'ancienne valeur : un sélecteur est resté sur « local ».</summary>
    public volatile bool Stubborn;

    /// <summary>Son adresse : à une autre, personne ne répond.</summary>
    public byte Unit { get; init; } = 1;
    /// <summary>Éteinte, ou ses fils débranchés.</summary>
    public volatile bool Silent;
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <param name="port">Zéro : le premier libre.</param>
    /// <param name="from">Qui peut lui parler. Null : ce PC seulement.</param>
    public ModbusMachine(int port = 0, IPAddress? from = null)
    {
        _listener = new TcpListener(from ?? IPAddress.Loopback, port);
        _listener.Start();
        _running = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true) _ = ServeAsync(await _listener.AcceptTcpClientAsync(_end.Token));
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { /* arrêt */ }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var header = new byte[7];
                while (true)
                {
                    await stream.ReadExactlyAsync(header, _end.Token);
                    var question = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4)) - 1];
                    await stream.ReadExactlyAsync(question, _end.Token);
                    if (Silent || header[6] != Unit) continue;
                    var answer = Answer(question);
                    BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)(answer.Length + 1));
                    await stream.WriteAsync((byte[])[.. header, .. answer], _end.Token);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { /* le boîtier a raccroché */ }
        }
    }

    private byte[] Answer(byte[] question)
    {
        var table = question[0];
        if (table is 5 or 6 or 16) return Obey(question);
        if (table is < 1 or > 4) return [(byte)(table | 0x80), 1];
        var (start, count) = (BinaryPrimitives.ReadUInt16BigEndian(question.AsSpan(1)), BinaryPrimitives.ReadUInt16BigEndian(question.AsSpan(3)));
        var cells = new ushort[count];
        for (var i = 0; i < count; i++)
            if (!Cells.TryGetValue((table, start + i), out cells[i])) return [(byte)(table | 0x80), 2];
        var data = new byte[table <= 2 ? (count + 7) / 8 : count * 2];
        for (var i = 0; i < count; i++)
            if (table <= 2) data[i / 8] |= (byte)((cells[i] & 1) << i % 8);
            else BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(i * 2), cells[i]);
        return [table, (byte)data.Length, .. data];
    }

    private byte[] Obey(byte[] question)
    {
        var (function, start) = (question[0], (int)BinaryPrimitives.ReadUInt16BigEndian(question.AsSpan(1)));
        var table = (byte)(function == 5 ? 1 : 3);
        ushort[] values = function switch
        {
            5 => [(ushort)(question[3] == 0xFF ? 1 : 0)],
            6 => [BinaryPrimitives.ReadUInt16BigEndian(question.AsSpan(3))],
            _ => [.. Enumerable.Range(0, question[5] / 2).Select(i => BinaryPrimitives.ReadUInt16BigEndian(question.AsSpan(6 + i * 2)))],
        };
        if (Enumerable.Range(start, values.Length).Any(a => !Cells.ContainsKey((table, a)))) return [(byte)(function | 0x80), 2];
        Written.Enqueue((function, start));
        if (!Stubborn) for (var i = 0; i < values.Length; i++) Cells[(table, start + i)] = values[i];
        return question[..5];   // la même tête que la question, pour les trois
    }

    /// <summary>Fait vivre ses mesures, jusqu'à l'arrêt.</summary>
    public async Task LiveAsync(Action<string> say, CancellationToken stop)
    {
        say($"Fausse machine Modbus sur 127.0.0.1:{Port}, adresse {Unit}");
        for (var i = 0; !stop.IsCancellationRequested; i++)
        {
            (Cells[(4, 1)], Cells[(4, 2)]) = ((ushort)(213 + 20 * Math.Sin(i / 10d)), (ushort)(481 - 30 * Math.Sin(i / 10d)));
            try { await Task.Delay(1000, stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _end.CancelAsync();
        _listener.Stop();
        await _running;
        _end.Dispose();
    }
}
