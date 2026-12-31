using System.Diagnostics;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Messages;

namespace Kiwibi.Gateway.Cameras;

/// <summary>L'image que voit la caméra en ce moment.</summary>
public interface ICameraView
{
    /// <summary>Null si aucune image récente n'est arrivée.</summary>
    byte[]? Current { get; }
    /// <summary>L'image où l'on voit le mieux ce qui passe en ce moment ; elle peut se faire attendre quatre secondes.</summary>
    Task<byte[]?> BestAsync(CancellationToken stop);
    Task RunAsync(CancellationToken stop);
}

/// <summary>
/// Garde le flux léger ouvert et n'en retient que les dernières secondes, en mémoire : l'ouvrir au moment d'un événement
/// prendrait 4 à 5 secondes, et la personne serait déjà partie. Rien n'est enregistré.
/// </summary>
public sealed class VideoFeed(string ffmpeg, CameraSettings camera, ILogger log) : ICameraView
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5), Stuck = TimeSpan.FromSeconds(20), Pause = TimeSpan.FromSeconds(5);

    private sealed record Shot(byte[] Jpeg, long At);
    private volatile Shot? _last;
    private readonly Passing _passing = new(TimeProvider.System);
    private string? _lastFailure;

    public byte[]? Current => _last is { } shot && Stopwatch.GetElapsedTime(shot.At) < Fresh ? shot.Jpeg : null;

    public async Task<byte[]?> BestAsync(CancellationToken stop) => await _passing.BestAsync(stop) ?? Current;

    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await ReadAsync(stop); }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { Fail(e.Message); }
            try { await Task.Delay(Pause, stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task ReadAsync(CancellationToken stop)
    {
        var start = new ProcessStartInfo(ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        // L'image doit être celle de maintenant. À plusieurs fils, ffmpeg retient une image par fil : jusqu'à 1,5 s de retard
        // mesuré, assez pour que la personne ne soit pas encore dans le champ. Un seul fil suffit au flux léger.
        // Quatre images par seconde : le tri attend la suivante, soit un quart de seconde au plus.
        foreach (var argument in new[] { "-nostdin", "-loglevel", "error", "-threads", "1", "-fflags", "nobuffer", "-flags", "low_delay",
            "-rtsp_transport", "tcp", "-timeout", "10000000", "-i", camera.Rtsp(camera.VideoPath),
            "-an", "-vf", "fps=4", "-threads", "1", "-c:v", "mjpeg", "-q:v", "4", "-f", "image2pipe", "pipe:1" }) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg ne démarre pas");
        try
        {
            var complaints = process.StandardError.ReadToEndAsync(stop);
            var cutter = new JpegCutter(DeviceMessages.MaxPhotoBytes);
            var buffer = new byte[64 * 1024];
            while (true)
            {
                // Une caméra débranchée ne ferme pas toujours la liaison : le silence suffit pour recommencer.
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
                patience.CancelAfter(Stuck);
                int read;
                try { read = await process.StandardOutput.BaseStream.ReadAsync(buffer, patience.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new TimeoutException("aucune image depuis 20 secondes"); }
                if (read == 0) break;
                foreach (var image in cutter.Add(buffer.AsMemory(0, read)))
                {
                    if (_last is null || _lastFailure is not null) log.LogInformation("Vidéo de la caméra reçue");
                    _lastFailure = null;
                    _last = new Shot(image, Stopwatch.GetTimestamp());
                    _passing.Add(image);
                }
            }
            Fail((await complaints).Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "flux interrompu");
        }
        finally
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* déjà terminé */ }
        }
    }

    /// <summary>Une fois par panne, et sans le mot de passe.</summary>
    private void Fail(string reason)
    {
        reason = camera.Hide(reason).Trim();
        if (reason == _lastFailure) return;
        _lastFailure = reason;
        log.LogWarning("Vidéo de la caméra illisible : {Reason}", reason);
    }
}
