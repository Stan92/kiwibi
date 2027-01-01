using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Intake;

/// <summary>
/// La porte des capteurs du commerce : du MQTT, toujours chiffré, où l'on ne fait que déposer. Ce n'est pas un serveur MQTT :
/// ni abonnement, ni message conservé, ni session. Le certificat est demandé à chaque liaison, pour suivre son renouvellement.
/// </summary>
public sealed class SensorDoor(
    DoorSettings settings, Func<SslStreamCertificateContext> certificate, ISensorAccesses accesses, IRawMessages messages,
    ILogger<SensorDoor> logger, TimeProvider? clock = null) : IAsyncDisposable
{
    private readonly TcpListener _listener = new(settings.Listen);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<SensorVisit, Task> _visits = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<SensorVisit>> _present = [];
    private int _strangers;
    private Task _accepting = Task.CompletedTask;

    internal DoorSettings Settings => settings;
    internal ISensorAccesses Accesses => accesses;
    internal IRawMessages Messages => messages;
    internal ILogger Logger => logger;
    internal TimeProvider Clock { get; } = clock ?? TimeProvider.System;
    internal PerMinute Refusals { get; } = new(settings.RefusalsPerMinute, clock ?? TimeProvider.System);
    internal PerMinute Rate { get; } = new(settings.MessagesPerMinute, clock ?? TimeProvider.System);

    public int Connections => _visits.Count;
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Start()
    {
        _ = certificate();   // sans certificat, la porte ne s'ouvre pas
        _listener.Start();
        _accepting = AcceptAsync();
    }

    /// <summary>Un accès a pu changer (null : tous). Les liaisons d'un accès changé, suspendu ou supprimé sont coupées.</summary>
    public async Task RecheckAsync(string? accessId, CancellationToken stop)
    {
        string[] present;
        lock (_gate) present = accessId is null ? [.. _present.Keys] : _present.ContainsKey(accessId) ? [accessId] : [];
        if (present.Length == 0) return;
        var stamps = await accesses.StampsAsync(present, stop);
        lock (_gate)
            foreach (var id in present)
                if (_present.TryGetValue(id, out var visits))
                    foreach (var visit in visits)
                        if (stamps.GetValueOrDefault(id) != visit.Access!.Stamp) visit.Leave();
    }

    /// <summary>Les noms que se donnent les liaisons ouvertes d'un accès : plusieurs, et c'est peut-être un lot.</summary>
    public string[] NamesOf(string accessId)
    {
        lock (_gate) return _present.TryGetValue(accessId, out var visits) ? [.. visits.Select(v => v.ClientName)] : [];
    }

    /// <summary>La nouvelle liaison l'emporte : l'ancienne est souvent celle d'un capteur coupé, que rien n'a encore fermée.</summary>
    internal void Enter(SensorVisit visit, SensorAccess access)
    {
        Interlocked.Decrement(ref _strangers);
        lock (_gate)
        {
            if (!_present.TryGetValue(access.Id, out var visits)) _present[access.Id] = visits = [];
            visits.Add(visit);
            for (var i = 0; i < visits.Count - access.MaxConnections; i++) visits[i].Leave();
        }
    }

    private void Exit(SensorVisit visit)
    {
        _visits.TryRemove(visit, out _);
        if (visit.Access is not { } access) { Interlocked.Decrement(ref _strangers); return; }
        lock (_gate)
            if (_present.TryGetValue(access.Id, out var visits) && visits.Remove(visit) && visits.Count == 0) _present.Remove(access.Id);
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket socket;
            try { socket = await _listener.AcceptSocketAsync(_stop.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException e)
            {
                logger.LogWarning("Liaison refusée par le système : {Reason}", e.SocketErrorCode);
                await Task.Delay(TimeSpan.FromMilliseconds(100));   // plus de descripteurs, par exemple : ne pas tourner à vide
                continue;
            }
            if (_visits.Count >= settings.MaxConnections || Volatile.Read(ref _strangers) >= settings.MaxStrangers) { socket.Dispose(); continue; }

            Interlocked.Increment(ref _strangers);
            var visit = new SensorVisit(this, _stop.Token);
            var start = new TaskCompletionSource();
            _visits[visit] = ServeAsync(visit, socket, start.Task);
            start.SetResult();
        }
    }

    private async Task ServeAsync(SensorVisit visit, Socket socket, Task start)
    {
        await start;
        await Task.Yield();
        try
        {
            socket.NoDelay = true;
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            await using var tls = new SslStream(new NetworkStream(socket, ownsSocket: true));
            await visit.RunAsync(tls, socket.RemoteEndPoint as IPEndPoint, new SslServerAuthenticationOptions
            {
                ServerCertificateContext = certificate(),
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });
        }
        catch (PacketTooLargeException e) { logger.LogWarning("Accès {Access} : {Reason}", visit.Access?.Id ?? "inconnu", e.Message); }
        // Un inconnu, un scanner, une coupure : rien d'anormal sur Internet.
        catch (Exception e) { logger.LogDebug(e, "Liaison fermée, accès {Access}", visit.Access?.Id ?? "inconnu"); }
        finally
        {
            socket.Dispose();
            Exit(visit);
            visit.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        await Task.WhenAll(_visits.Values);
        _stop.Dispose();
    }
}
