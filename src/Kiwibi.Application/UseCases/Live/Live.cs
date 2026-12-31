using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.History;
using Kiwibi.Core.Walls;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Live;

/// <param name="Readers">Les personnes qui peuvent regarder, pour qui peut allumer le direct ; null pour les autres.</param>
public sealed record LiveStateView(bool On, List<string>? Readers);

/// <param name="Until">La fin de la séance.</param>
/// <param name="Watching">Les noms de toutes les personnes qui regardent, soi compris.</param>
public sealed record LiveSessionView(Guid Id, string? Answer, DateTimeOffset Until, List<string> Watching);

/// <summary>Le direct d'un appareil. Null : il n'en a pas, ou il ne se propose pas ici.</summary>
public sealed record GetLive(string DeviceId);

public sealed class GetLiveHandler(KiwibiDbContext db, CurrentAccount current, LiveSettings settings) : IQueryHandler<GetLive, LiveStateView?>
{
    public async Task<LiveStateView?> HandleAsync(GetLive query, CancellationToken stop)
    {
        if (!LiveAccess.Offered(settings, current)) return null;
        var device = await db.Devices.Where(d => d.Id == query.DeviceId && d.Capabilities.Contains(LiveVideo.Start))
            .Select(d => new { d.LiveAllowed, d.PlaceId }).SingleOrDefaultAsync(stop);
        if (device is null) return null;
        if (current.Role > MemberRole.Administrator) return new LiveStateView(device.LiveAllowed, null);
        var readers = await db.PlaceReadersAsync(current.Id!.Value, device.PlaceId, stop);
        var names = await db.Users.Where(u => readers.Contains(u.Id)).OrderBy(u => u.DisplayName).Select(u => u.DisplayName).ToListAsync(stop);
        // Un écran où il est resté permis le remontrerait dès qu'on le rallume : autant le dire.
        var walls = await db.WallScreens.AsNoTracking().OrderBy(w => w.Name).Select(w => new { w.Name, w.Widgets }).ToListAsync(stop);
        names.AddRange(walls.Where(w => WallWidgets.Shows(w.Widgets, query.DeviceId)).Select(w => LiveAccess.OfWall(w.Name)));
        return new LiveStateView(device.LiveAllowed, names);
    }
}

internal static class LiveAccess
{
    /// <summary>
    /// Le direct est pour les membres du compte : ni un collaborateur en assistance, ni un essai. Un écran mural a ses
    /// propres adresses, voir <see cref="OfferedToWall"/>.
    /// </summary>
    internal static bool Offered(LiveSettings settings, CurrentAccount current) =>
        settings.VideoUrl.Length > 0 && current is { Kind: AccountKind.Customer, Assistance: null, Wall: null };

    internal static bool OfferedToWall(LiveSettings settings, CurrentAccount current) =>
        settings.VideoUrl.Length > 0 && current is { Kind: AccountKind.Customer, Wall: not null };

    internal static string OfWall(string name) => T($"écran mural « {name} »").ToString();
}

/// <summary>Allume ou éteint le direct d'une caméra. Le mot de passe est redemandé pour l'allumer seulement.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SetLive(string DeviceId, bool On, string? Password);

public sealed class SetLiveHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, LiveSettings settings, LiveKeeper keeper,
    SettingTrail trail, IAccountNotifier notifier) : ICommandHandler<SetLive, Done>
{
    public async Task<Result<Done>> HandleAsync(SetLive command, CancellationToken stop)
    {
        if (!LiveAccess.Offered(settings, current)) return Error.NotFound;
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop) is not { } device
            || !device.Capabilities.Contains(LiveVideo.Start)) return Error.NotFound;
        if (command.On && await Passwords.CheckAsync(users, (await users.FindByIdAsync(current.UserId.ToString()))!, command.Password) is { } refused)
            return refused;
        await db.Devices.Where(d => d.Id == command.DeviceId).ExecuteUpdateAsync(s => s.SetProperty(d => d.LiveAllowed, command.On), stop);
        await trail.NoteAsync(db, device, ChangeAction.Updated, stop, new Dictionary<string, object?> { [nameof(Device.LiveAllowed)] = command.On });
        if (!command.On) await keeper.EndAllAsync(v => v.Stream.Device == device.Id, stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}

/// <param name="Offer">La demande préparée par le navigateur (SDP), transmise telle quelle au serveur vidéo.</param>
[AllowedFor(MemberRole.User)]
public sealed record WatchLive(string DeviceId, string? Offer, bool Full);

public sealed class WatchLiveHandler(KiwibiDbContext db, CurrentAccount current, LiveSettings settings, LiveDesk desk, LiveOpening opening)
    : ICommandHandler<WatchLive, LiveSessionView>
{
    public async Task<Result<LiveSessionView>> HandleAsync(WatchLive command, CancellationToken stop)
    {
        if (!LiveAccess.Offered(settings, current)) return Error.NotFound;
        var name = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(stop);
        var opened = await opening.OpenAsync(command.DeviceId, command.Offer, command.Full ? LiveVideo.Full : LiveVideo.Light, name, wall: false, stop);
        return opened.Error is { } refused ? refused
            : new LiveSessionView(opened.Value!.Viewer.Id, opened.Value.Answer, opened.Value.Viewer.Until, Names(desk, command.DeviceId));
    }

    internal static List<string> Names(LiveDesk desk, string device) =>
        [.. desk.ViewersOf(device).Where(v => v.Session is not null).Select(v => v.Wall ? LiveAccess.OfWall(v.Name) : v.Name)];
}

public sealed record LiveOpened(LiveViewer Viewer, string Answer);

/// <summary>Ouvre une vidéo : la caméra commence s'il le faut, et sa première image est attendue. Pour une page comme pour un écran mural.</summary>
public sealed class LiveOpening(KiwibiDbContext db, CurrentAccount current, LiveDesk desk, LiveKeeper keeper, IVideoServer video, TimeProvider clock)
{
    /// <summary>La caméra met environ 5 secondes à donner sa première image.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private const int MaxOffer = 32 * 1024;

    private static readonly Error Off = new(ErrorKind.Conflict, T("Le direct de cette caméra est éteint."));
    private static readonly Error Away = new(ErrorKind.Conflict, T("Cette caméra est hors ligne."));
    private static readonly Error Silent = new(ErrorKind.Conflict, T("La caméra n'a pas envoyé d'image. Réessayez, ou demandez une photo."));
    /// <summary>Une tablette au mur ne demande pas de photo.</summary>
    private static readonly Error SilentOnWall = new(ErrorKind.Conflict, T("La caméra n'a pas envoyé d'image."));

    public async Task<Result<LiveOpened>> OpenAsync(string deviceId, string? asked, string quality, string name, bool wall, CancellationToken stop)
    {
        if (asked is not { Length: > 0 and <= MaxOffer } offer || !offer.StartsWith("v=0", StringComparison.Ordinal))
            return Error.Invalid(T("Ce navigateur ne sait pas lire le direct."));
        var device = await db.Devices.Where(d => d.Id == deviceId)
            .Select(d => new { d.LiveAllowed, d.Online, d.Capabilities }).SingleOrDefaultAsync(stop);
        if (device is null || !device.Capabilities.Contains(LiveVideo.Start)) return Error.NotFound;
        if (!device.LiveAllowed) return Off;
        if (!device.Online) return Away;

        var entered = desk.Enter(current.Id!.Value, deviceId, quality, current.UserId, name, out var fresh, wall);
        if (entered.Error is { } refused) return refused;
        var viewer = entered.Value!;
        try
        {
            if (fresh) await keeper.OrderAsync(viewer.Stream, start: true, stop);
            if (await WaitAsync(viewer, offer, stop) is not { } answer)
            {
                await keeper.EndAsync(viewer, stop);
                return wall ? SilentOnWall : Silent;
            }
            viewer.Session = answer.Session;
            // Le direct a pu être éteint, ou la page fermée, pendant l'attente : la lecture ouverte entre-temps se referme.
            if (desk.Seen(viewer.Id, viewer.User) is null)
            {
                await video.CloseAsync(answer.Session, stop);
                return Off;
            }
            await keeper.BeganAsync(viewer, stop);
            return new LiveOpened(viewer, answer.Answer);
        }
        catch
        {
            await keeper.EndAsync(viewer, CancellationToken.None);
            throw;
        }
    }

    private async Task<VideoAnswer?> WaitAsync(LiveViewer viewer, string offer, CancellationToken stop)
    {
        for (var until = clock.GetUtcNow() + Patience; clock.GetUtcNow() < until; await Task.Delay(TimeSpan.FromMilliseconds(400), stop))
            if (await video.OfferAsync(viewer.Stream.Path, viewer.Id.ToString(), viewer.Key, offer, stop) is { } answer) return answer;
        return null;
    }
}

/// <summary>Le signe de vie d'une page qui regarde. Refusé dès que la personne n'a plus le droit : la vidéo est coupée.</summary>
[AllowedFor(MemberRole.User)]
public sealed record KeepLive(Guid ViewerId);

public sealed class KeepLiveHandler(KiwibiDbContext db, CurrentAccount current, LiveDesk desk, LiveKeeper keeper) : ICommandHandler<KeepLive, LiveSessionView>
{
    public async Task<Result<LiveSessionView>> HandleAsync(KeepLive command, CancellationToken stop)
    {
        if (desk.Seen(command.ViewerId, current.UserId) is not { } viewer) return Error.NotFound;
        if (await db.Devices.AnyAsync(d => d.Id == viewer.Stream.Device && d.LiveAllowed, stop))
            return new LiveSessionView(viewer.Id, null, viewer.Until, WatchLiveHandler.Names(desk, viewer.Stream.Device));
        await keeper.EndAsync(viewer, stop);
        return Error.NotFound;
    }
}

[AllowedFor(MemberRole.User)]
public sealed record StopLive(Guid ViewerId);

public sealed class StopLiveHandler(CurrentAccount current, LiveDesk desk, LiveKeeper keeper) : ICommandHandler<StopLive, Done>
{
    public async Task<Result<Done>> HandleAsync(StopLive command, CancellationToken stop)
    {
        if (desk.Seen(command.ViewerId, current.UserId) is { } viewer) await keeper.EndAsync(viewer, stop);
        return new Done();
    }
}
