using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Messages;
using Kiwibi.Gateway.Link;

namespace Kiwibi.Gateway.Cameras;

/// <summary>Le direct d'une caméra, commencé et arrêté par un ordre de Kiwibi.</summary>
public interface ILiveFeed
{
    Reply Obey(CommandMessage command);
}

/// <summary>
/// Envoie la vidéo de la caméra au serveur vidéo de Kiwibi, telle quelle et sans le son, seulement tant que Kiwibi le
/// demande. ffmpeg écrit vers une adresse de cette machine ; c'est ce programme qui chiffre la liaison et reconnaît le
/// serveur, car ffmpeg accepte n'importe quel certificat.
/// </summary>
public sealed class LiveFeed(string ffmpeg, CameraSettings camera, ConnectionCode code, ILogger log) : ILiveFeed, IAsyncDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);

    private sealed record Sending(CancellationTokenSource Stop, Task Work);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Sending> _sendings = [];
    private readonly ServerTrust _trust = new(code);

    public Reply Obey(CommandMessage command)
    {
        var path = command.Data.GetValueOrDefault(LiveVideo.Path) ?? "";
        // Ils entrent dans une adresse : rien d'autre que les codes que Kiwibi tire au hasard.
        if (!IsCode(path)) return new(false, "ordre incomplet");
        lock (_lock)
        {
            _sendings.TryGetValue(path, out var known);
            if (command.Type == LiveVideo.Stop)
            {
                known?.Stop.Cancel();
                return new(true, null);
            }
            if (command.Data.GetValueOrDefault(LiveVideo.Key) is not { } key || !IsCode(key)
                || !int.TryParse(command.Data.GetValueOrDefault(LiveVideo.Port), out var port) || port is < 1 or > 65535) return new(false, "ordre incomplet");
            // Déjà en route : Kiwibi redit seulement que quelqu'un regarde encore.
            if (known is { Stop.IsCancellationRequested: false })
            {
                known.Stop.CancelAfter(LiveVideo.Patience);
                return new(true, null);
            }
            var stop = new CancellationTokenSource(LiveVideo.Patience);
            var video = command.Data.GetValueOrDefault(LiveVideo.Quality) == LiveVideo.Full ? camera.FullVideoPath : camera.VideoPath;
            _sendings[path] = new Sending(stop, Task.Run(() => RunAsync(path, key, port, video, stop)));
            return new(true, null);
        }
    }

    private static bool IsCode(string text) => text.Length is > 0 and <= 100 && text.All(char.IsAsciiLetterOrDigit);

    private async Task RunAsync(string path, string key, int port, string video, CancellationTokenSource stop)
    {
        log.LogInformation("Direct commencé");
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await SendAsync(path, key, port, video, stop.Token);
                await Task.Delay(Pause, stop.Token);
            }
            catch (Exception) when (stop.IsCancellationRequested) { /* arrêt demandé */ }
            catch (Exception e)
            {
                log.LogWarning("Direct interrompu : {Reason}", e.Message);
                try { await Task.Delay(Pause, stop.Token); }
                catch (OperationCanceledException) { /* arrêt demandé */ }
            }
        }
        lock (_lock)
            if (_sendings.TryGetValue(path, out var mine) && mine.Stop == stop) _sendings.Remove(path);
        log.LogInformation("Direct arrêté");
    }

    private async Task SendAsync(string path, string key, int port, string video, CancellationToken stop)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var start = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var argument in new[] { "-nostdin", "-loglevel", "error", "-fflags", "nobuffer", "-analyzeduration", "500000",
            "-rtsp_transport", "tcp", "-timeout", "10000000", "-i", camera.Rtsp(video),
            "-map", "0:v:0", "-c", "copy", "-f", "rtsp", "-rtsp_transport", "tcp",
            $"rtsp://{LiveVideo.Sender}:{key}@127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/{path}" }) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg ne démarre pas");
        try
        {
            var complaints = process.StandardError.ReadToEndAsync(stop);
            using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var relay = RelayAsync(listener, port, over.Token);
            var ended = process.WaitForExitAsync(stop);
            // Le relais ne finit le premier que si le serveur vidéo refuse ou se coupe.
            if (await Task.WhenAny(relay, ended) == relay) await relay;
            await over.CancelAsync();
            if (ended.IsCompleted && process.ExitCode != 0)
                log.LogWarning("Direct interrompu : {Reason}", Hide((await complaints).Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "", key));
        }
        finally
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* déjà terminé */ }
        }
    }

    /// <summary>Relie ffmpeg au serveur vidéo, en chiffrant.</summary>
    private async Task RelayAsync(TcpListener listener, int port, CancellationToken stop)
    {
        using var local = await listener.AcceptTcpClientAsync(stop);
        listener.Stop();   // une seule liaison : aucun autre programme ne peut s'y glisser
        using var remote = new TcpClient();
        await remote.ConnectAsync(code.Host, port, stop);
        local.NoDelay = remote.NoDelay = true;
        await using var secure = new SslStream(remote.GetStream(), leaveInnerStreamOpen: false, (_, certificate, _, errors) => _trust.Accepts(certificate, errors));
        await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = code.Host }, stop);
        var plain = local.GetStream();
        await await Task.WhenAny(plain.CopyToAsync(secure, stop), secure.CopyToAsync(plain, stop));
    }

    /// <summary>ffmpeg cite les adresses entières : ni le mot de passe de la caméra, ni le code d'envoi ne vont au journal.</summary>
    private string Hide(string reason, string key) => camera.Hide(reason).Replace(key, "***").Trim();

    public async ValueTask DisposeAsync()
    {
        List<Sending> all;
        lock (_lock) all = [.. _sendings.Values];
        foreach (var one in all) await one.Stop.CancelAsync();
        await Task.WhenAll(all.Select(s => s.Work));
    }
}
