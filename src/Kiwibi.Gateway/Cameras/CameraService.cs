using Kiwibi.Core.Cameras;
using Kiwibi.Core.Messages;
using Kiwibi.Gateway.Link;
using Microsoft.Extensions.Options;

namespace Kiwibi.Gateway.Cameras;

/// <summary>Fait vivre chaque caméra réglée, sans qu'une panne de l'une n'arrête les autres.</summary>
public sealed class CameraService(IOptions<GatewaySettings> options, ILoggerFactory logs) : BackgroundService
{
    public static string Version { get; } = typeof(CameraService).Assembly.GetName().Version!.ToString(3);
    /// <summary>Ce que la caméra annonce d'elle-même à Kiwibi.</summary>
    public static string Contract { get; } = new StreamReader(typeof(CameraService).Assembly.GetManifestResourceStream("camera.json")!).ReadToEnd();

    protected override Task ExecuteAsync(CancellationToken stop)
    {
        var gateway = options.Value;
        if (gateway.Cameras.Length == 0 && gateway.Machines.Code.Length == 0)
            logs.CreateLogger<CameraService>().LogWarning("Rien n'est réglé : ni caméra (Kiwibi:Cameras), ni machine (Kiwibi:Machines)");
        return Task.WhenAll(gateway.Cameras.Select((camera, index) => RunAsync(gateway, camera, index + 1, stop)));
    }

    private async Task RunAsync(GatewaySettings gateway, CameraSettings settings, int number, CancellationToken stop)
    {
        var log = logs.CreateLogger($"Caméra {number}");
        if (settings.Problem() is { } problem)
        {
            log.LogError("Caméra {Number} laissée de côté : {Problem}", number, problem);
            return;
        }
        var code = ConnectionCode.Parse(settings.Code)!;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        await using var live = new LiveFeed(gateway.Ffmpeg, settings, code, log);
        await using var link = new DeviceLink(code, Contract, Version, log) { Skills = [LiveVideo.Start] };
        try
        {
            await new Camera(
                new OnvifClient(http, settings.Address, settings.OnvifPort, settings.User, settings.Password),
                new VideoFeed(gateway.Ffmpeg, settings, log), live, link,
                new KeptSettings(Path.Combine(gateway.DataDirectory, $"{code.DeviceId}.json")), log).RunAsync(stop);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { log.LogError(e, "Caméra {Number} arrêtée", number); }
    }
}
