using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Cameras;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Live;

/// <summary>Le serveur vidéo, qui reçoit la vidéo d'une passerelle et la redonne aux navigateurs.</summary>
public interface IVideoServer
{
    /// <summary>Lui transmet la demande d'un navigateur. Null : la vidéo n'est pas encore arrivée.</summary>
    Task<VideoAnswer?> OfferAsync(string path, string user, string key, string offer, CancellationToken stop);
    /// <summary>Ferme une lecture. Sans effet si elle est déjà finie.</summary>
    Task CloseAsync(string session, CancellationToken stop);
}

/// <param name="Answer">Ce que le navigateur attend pour recevoir la vidéo.</param>
/// <param name="Session">De quoi fermer cette lecture.</param>
public sealed record VideoAnswer(string Answer, string Session);

/// <summary>Donne les ordres à la caméra, ferme ce qui est fini et note au journal qui a regardé, et combien de temps.</summary>
public sealed class LiveKeeper(
    LiveDesk desk, LiveSettings settings, IVideoServer video, IDeviceCommandSender sender, IAccountNotifier notifier,
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<LiveKeeper> logger)
    : PeriodicService(TimeSpan.FromSeconds(3), "Suivi des directs", logger)
{
    /// <summary>Ces données du journal : la personne ou l'écran mural (alors « wall »), et la durée une fois connue.</summary>
    public const string Who = "who", Seconds = "seconds", Wall = "wall";
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    /// <summary>
    /// L'ordre n'est pas rangé parmi les commandes : il porte un code d'envoi, et ce n'est pas une commande de la
    /// personne. Le journal, lui, dit qui a regardé.
    /// </summary>
    public Task OrderAsync(LiveStream stream, bool start, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var data = new Dictionary<string, string> { [LiveVideo.Path] = stream.Path };
        if (start) (data[LiveVideo.Key], data[LiveVideo.Port], data[LiveVideo.Quality]) = (stream.Key, $"{settings.SendPort}", stream.Quality);
        return sender.SendAsync(new DeviceCommand
        {
            AccountId = stream.Account, DeviceId = stream.Device, Type = start ? LiveVideo.Start : LiveVideo.Stop, Data = data,
            CreatedAt = now, ExpiresAt = now + Lifetime,
        }, stop);
    }

    public async Task BeganAsync(LiveViewer viewer, CancellationToken stop)
    {
        var line = new DeviceEvent
        {
            DeviceId = viewer.Stream.Device, At = viewer.At, Type = EventType.LiveWatched, Data = Watched(viewer),
        };
        await WithAccountAsync(viewer.Stream, async db =>
        {
            db.Events.Add(line);
            await db.SaveChangesAsync(stop);
        }, stop);
        viewer.Event = line.Id;
    }

    /// <summary>Coupe la vidéo d'une personne, où qu'elle en soit, et complète le journal.</summary>
    public async Task EndAsync(LiveViewer viewer, CancellationToken stop)
    {
        if (desk.Leave(viewer)) await ClosedAsync(viewer, stop);
    }

    /// <summary>Coupe tous ceux-là : le direct ou l'accord vient d'être retiré.</summary>
    public async Task EndAllAsync(Func<LiveViewer, bool> which, CancellationToken stop)
    {
        foreach (var viewer in desk.Viewers(which)) await EndAsync(viewer, stop);
    }

    private static Dictionary<string, string> Watched(LiveViewer viewer)
    {
        var data = new Dictionary<string, string> { [Who] = viewer.Name };
        if (viewer.Wall) data[Wall] = "true";
        return data;
    }

    private async Task ClosedAsync(LiveViewer viewer, CancellationToken stop)
    {
        if (viewer.Session is { } session) await video.CloseAsync(session, stop);
        if (viewer.Event is not { } id) return;
        var data = Watched(viewer);
        data[Seconds] = $"{Math.Max(1, (int)(clock.GetUtcNow() - viewer.At).TotalSeconds)}";
        await WithAccountAsync(viewer.Stream, db => db.Events.Where(e => e.Id == id && e.At == viewer.At)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Data, data), stop), stop);
    }

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        var (ended, idle, renewed) = desk.Sweep();
        foreach (var viewer in ended) await TryAsync(() => ClosedAsync(viewer, stop));
        foreach (var stream in idle) await TryAsync(() => OrderAsync(stream, start: false, stop));
        foreach (var stream in renewed) await TryAsync(() => OrderAsync(stream, start: true, stop));
    }

    /// <summary>Déjà retirés du suivi : l'échec de l'un ne doit pas faire oublier les suivants.</summary>
    private async Task TryAsync(Func<Task> work)
    {
        try { await work(); }
        catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning("Direct : {Reason}", e.Message); }
    }

    private async Task WithAccountAsync(LiveStream stream, Func<KiwibiDbContext, Task> work, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = stream.Account;
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        await work(db);
        if (await db.Devices.Where(d => d.Id == stream.Device).Select(d => (Guid?)d.PlaceId).SingleOrDefaultAsync(stop) is { } place)
            await notifier.NotifyAsync(stream.Account, place, "device", stream.Device);
    }
}
