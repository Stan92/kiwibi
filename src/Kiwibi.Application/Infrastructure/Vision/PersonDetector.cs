using System.Security.Cryptography;
using Kiwibi.Core.Vision;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace Kiwibi.Application.Infrastructure.Vision;

/// <summary>Le second avis sur les photos. Sans dossier, il n'y en a pas : les événements des cartes sont gardés tels quels.</summary>
public sealed class VisionSettings
{
    /// <summary>Où garder le modèle, téléchargé une fois.</summary>
    public string Directory { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>L'empreinte SHA-256 attendue : un autre fichier n'est jamais chargé.</summary>
    public string Sha256 { get; set; } = "";
    /// <summary>
    /// Sous ce score du serveur, sur 100, une « personne » annoncée par une carte devient un mouvement.
    /// 0 : le serveur note les photos sans jamais démentir, le temps de choisir un seuil sur de vraies photos.
    /// </summary>
    public int PersonScore { get; set; }

    public bool IsSet => !string.IsNullOrWhiteSpace(Directory) && !string.IsNullOrWhiteSpace(Url) && Sha256.Length == 64;
}

/// <summary>Dit s'il y a quelqu'un sur une photo.</summary>
public interface IPersonDetector
{
    /// <summary>À partir de ce score, il y a quelqu'un.</summary>
    int Threshold { get; }

    /// <summary>Le score de la photo (JPEG), de 0 à 99. Null : pas d'avis, modèle pas encore prêt ou photo illisible.</summary>
    int? Score(ReadOnlyMemory<byte> jpeg);
}

/// <summary>Le modèle YOLOX, calculé sur le processeur. Une photo de caméra prend environ un quart de seconde.</summary>
public sealed class YoloxPersonDetector(VisionSettings settings, ILogger<YoloxPersonDetector> logger) : IPersonDetector, IDisposable
{
    // Une photo annoncée plus grande n'est pas décodée : quelques octets peuvent en déclarer des milliards de points.
    private const int MostPoints = 4096 * 4096;

    private InferenceSession? _session;

    public int Threshold => settings.PersonScore;
    public bool Ready => _session is not null;

    public void Use(string file)
    {
        // Deux cœurs au plus : l'analyse ne doit pas ralentir le reste du serveur.
        using var options = new SessionOptions { IntraOpNumThreads = 2 };
        Interlocked.Exchange(ref _session, new InferenceSession(file, options))?.Dispose();
    }

    public int? Score(ReadOnlyMemory<byte> jpeg)
    {
        if (_session is not { } session) return null;
        try
        {
            var bounds = SKBitmap.DecodeBounds(jpeg.Span);
            if (bounds.Width <= 0 || bounds.Height <= 0 || (long)bounds.Width * bounds.Height > MostPoints) return null;
            using var photo = SKBitmap.Decode(jpeg.Span);
            if (photo is null) return null;
            var (width, height) = Yolox.Fit(photo.Width, photo.Height);
            using var small = photo.Resize(
                new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear));
            if (small is null) return null;

            var input = new DenseTensor<float>([1, 3, Yolox.Side, Yolox.Side]);
            Yolox.Fill(small.GetPixelSpan(), width, height, small.RowBytes, input.Buffer.Span);
            using var answer = session.Run([NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input)]);
            return Yolox.PersonScore(answer[0].AsTensor<float>().ToDenseTensor().Buffer.Span);
        }
        catch (Exception e)
        {
            // Une photo que le modèle ne sait pas lire ne doit pas empêcher de la garder.
            logger.LogWarning("Photo non analysée : {Reason}", e.Message);
            return null;
        }
    }

    public void Dispose() => _session?.Dispose();
}

/// <summary>Télécharge le modèle s'il manque, vérifie son empreinte, puis le met en service. Recommence tant qu'il n'est pas prêt.</summary>
public sealed class VisionModelLoader(
    VisionSettings settings, YoloxPersonDetector detector, IHttpClientFactory clients, ILogger<VisionModelLoader> logger)
    : PeriodicService(TimeSpan.FromHours(1), "Modèle d'analyse des photos non chargé", logger)
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Tout de suite au démarrage, puis à chaque tour.
        try { await RunOnceAsync(stoppingToken); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Modèle d'analyse des photos non chargé : {Reason}", e.Message);
        }
        await base.ExecuteAsync(stoppingToken);
    }

    public Task RunAsync(CancellationToken stop) => RunOnceAsync(stop);

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        if (detector.Ready) return;
        Directory.CreateDirectory(settings.Directory);
        // L'empreinte fait partie du nom : changer de modèle dans les réglages en télécharge un autre.
        var file = Path.Combine(settings.Directory, $"person-{settings.Sha256[..12].ToLowerInvariant()}.onnx");
        if (!File.Exists(file) || !await MatchesAsync(file, stop)) await DownloadAsync(file, stop);
        detector.Use(file);
        logger.LogInformation("Modèle d'analyse des photos prêt : {File}", Path.GetFileName(file));
    }

    private async Task<bool> MatchesAsync(string file, CancellationToken stop)
    {
        await using var content = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(content, stop)).Equals(settings.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private async Task DownloadAsync(string file, CancellationToken stop)
    {
        var part = file + ".part";
        using var response = await clients.CreateClient(nameof(VisionModelLoader)).GetAsync(settings.Url, HttpCompletionOption.ResponseHeadersRead, stop);
        response.EnsureSuccessStatusCode();
        try
        {
            await using (var target = File.Create(part)) await response.Content.CopyToAsync(target, stop);
            if (!await MatchesAsync(part, stop)) throw new InvalidDataException("le fichier reçu n'a pas l'empreinte attendue");
            File.Move(part, file, overwrite: true);
        }
        finally { File.Delete(part); }
    }
}
