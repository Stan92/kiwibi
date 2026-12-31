using System.Diagnostics;
using System.Xml;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Messages;
using Kiwibi.Gateway.Link;

namespace Kiwibi.Gateway.Cameras;

/// <summary>Une caméra du commerce, devenue un appareil Kiwibi : ses événements partent avec l'image du moment.</summary>
public sealed class Camera(OnvifClient onvif, ICameraView view, ILiveFeed live, DeviceLink link, KeptSettings settings, ILogger log)
{
    /// <summary>Sans nouvelle de la caméra pendant ce temps, l'appareil passe hors ligne.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);

    private readonly SightingRule _rule = new();
    private readonly Dictionary<Sighting, bool> _active = [];
    /// <summary>Le dernier signe de vie de la caméra ; 0 : aucun encore.</summary>
    private long _heard;
    private string? _lastFailure;

    public async Task RunAsync(CancellationToken stop)
    {
        link.State = () => settings.All;
        link.Obey = Obey;
        await Task.WhenAll(view.RunAsync(stop), link.RunAsync(stop), ListenAsync(stop), WatchAsync(stop));
    }

    private Reply Obey(CommandMessage command)
    {
        if (command.Type is LiveVideo.Start or LiveVideo.Stop) return live.Obey(command);
        if (command.Type == "take_photo")
        {
            if (view.Current is not { } jpeg) return new(false, "la caméra ne donne pas d'image en ce moment");
            // Hors de ce traitement : l'envoi attend un accusé que la liaison ne lit qu'après avoir répondu.
            _ = Task.Run(() => link.SendAsync("snapshot", new Dictionary<string, string>(), jpeg));
            return new(true, null);
        }
        return settings.Change(command.Type, command.Data.GetValueOrDefault("value")) ? new(true, null) : new(false, "réglage refusé");
    }

    /// <summary>S'abonne aux événements et recommence après chaque panne.</summary>
    private async Task ListenAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            string? subscription = null;
            try
            {
                subscription = await onvif.SubscribeAsync(stop);
                if (Volatile.Read(ref _heard) == 0 || _lastFailure is not null) log.LogInformation("La caméra annonce ses événements");
                _lastFailure = null;
                for (var since = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(since) < OnvifClient.RenewAfter;)
                {
                    var signals = await onvif.PullAsync(subscription, stop);
                    Volatile.Write(ref _heard, Stopwatch.GetTimestamp());
                    foreach (var signal in signals) See(signal, stop);
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { /* arrêt demandé : l'abonnement est rendu plus bas */ }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or OperationCanceledException or XmlException or UriFormatException)
            {
                Fail(e.Message);
                await PauseAsync(stop);
            }
            if (subscription is null) continue;
            using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await onvif.UnsubscribeAsync(subscription, brief.Token);
        }
    }

    /// <summary>
    /// Seul le passage de « rien » à « vu » compte. À chaque abonnement, la caméra redit son état : ce qui était déjà vu
    /// n'est pas annoncé une seconde fois.
    /// </summary>
    private void See(CameraSignal signal, CancellationToken stop)
    {
        var before = _active.GetValueOrDefault(signal.Seen);
        _active[signal.Seen] = signal.Active;
        if (before || !signal.Active) return;
        var answer = _rule.Answer(signal.Seen, settings.PhotoSending, settings.Between, DateTimeOffset.UtcNow);
        if (!answer.Report) return;
        // À part : choisir la photo prend quelques secondes, et la caméra a peut-être autre chose à dire.
        _ = Task.Run(() => ReportAsync(signal.Seen, answer.WithPhoto, stop), CancellationToken.None);
    }

    private async Task ReportAsync(Sighting seen, bool withPhoto, CancellationToken stop)
    {
        byte[]? photo = null;
        try { photo = withPhoto ? await view.BestAsync(stop) : null; }
        catch (OperationCanceledException) { /* arrêt demandé : signalée sans photo */ }
        await link.SendAsync(seen == Sighting.Person ? "person" : "motion", new Dictionary<string, string>(), photo);
    }

    /// <summary>L'appareil est en ligne tant que la caméra donne signe de vie, par ses événements ou par sa vidéo.</summary>
    private async Task WatchAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                var there = view.Current is not null || (Volatile.Read(ref _heard) is not 0 and var at && Stopwatch.GetElapsedTime(at) < Silence);
                if (there != link.Present) log.LogInformation("Caméra {State}", there ? "présente" : "injoignable");
                link.Present = there;
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* arrêt demandé */ }
    }

    private void Fail(string reason)
    {
        if (reason == _lastFailure) return;
        _lastFailure = reason;
        log.LogWarning("Événements de la caméra indisponibles : {Reason}", reason);
    }

    private static async Task PauseAsync(CancellationToken stop)
    {
        try { await Task.Delay(Pause, stop); }
        catch (OperationCanceledException) { /* arrêt demandé */ }
    }
}
