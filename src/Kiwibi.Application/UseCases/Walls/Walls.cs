using Kiwibi.Application.History;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.History;
using System.Globalization;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Live;
using Kiwibi.Application.Faults;
using Kiwibi.Application.Weather;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Walls;

/// <param name="PlaceIds">Les lieux de ses widgets.</param>
/// <param name="NightFrom">« 22:00 » ; null, comme <paramref name="NightTo"/> : jamais de nuit.</param>
/// <param name="Linked">Une tablette est reliée en ce moment.</param>
public sealed record WallScreenView(
    Guid Id, string Name, Guid[] PlaceIds, bool Commands, string? NightFrom, string? NightTo,
    DateTimeOffset CreatedAt, DateTimeOffset? LinkedAt, DateTimeOffset? LastSeenAt, bool Linked, List<WallWidget> Widgets);

/// <param name="Widgets">Dans l'ordre de l'écran ; un bouton seulement si <paramref name="Commands"/>.</param>
/// <param name="Password">Celui de la personne, seulement pour permettre le direct d'une caméra de plus. Jamais gardé.</param>
public sealed record WallSettings(
    string? Name, bool Commands, string? NightFrom, string? NightTo, List<WallWidget>? Widgets, string? Password = null);

/// <summary>Le code à scanner ou à taper : montré une fois, jamais gardé en clair.</summary>
public sealed record WallLinkView(string Code, DateTimeOffset ExpiresAt);

/// <summary>
/// Qui voit et règle un écran mural : le super administrateur, tous ; un administrateur, ceux qui ne montrent que ses
/// lieux. Jamais pendant une assistance, ni depuis un écran : ces adresses ne sont pas marquées pour eux.
/// </summary>
internal static class WallScope
{
    private const string TimeFormat = "HH:mm";

    public static bool Sees(this CurrentAccount current, WallScreen wall) =>
        current.Places is not { } mine || wall.PlaceIds.All(mine.Contains);

    public static async Task<WallScreen?> FindAsync(this KiwibiDbContext db, CurrentAccount current, Guid id, CancellationToken stop) =>
        await db.WallScreens.SingleOrDefaultAsync(w => w.Id == id, stop) is { } wall && current.Sees(wall) ? wall : null;

    /// <summary>Vérifie et applique les réglages ; un message si quelque chose ne va pas.</summary>
    public static async Task<Error?> ApplyAsync(this KiwibiDbContext db, CurrentAccount current, WallScreen wall, WallSettings s,
        Catalog catalog, WallLiveAccess access, CancellationToken stop)
    {
        var name = s.Name?.Trim() ?? "";
        if (name.Length is 0 or > WallRules.MaxName) return Error.Invalid(T($"Le nom fait de 1 à {WallRules.MaxName} caractères."));

        var (widgets, problem) = WallWidgets.Check(s.Widgets);
        if (widgets is null) return Error.Invalid(problem switch
        {
            "too-many" => T($"Un écran a {WallWidgets.Max} widgets au plus."),
            "too-many-of-a-kind" => T($"{WallWidgets.MaxPerKind} widgets d'une même sorte au plus."),
            "twice" => T("L'heure, la météo et « À voir » ne se mettent qu'une fois."),
            _ => T("Un widget est incomplet : choisissez ce qu'il montre."),
        });
        if (widgets.Count == 0) return Error.Invalid(T("Ajoutez au moins un widget."));
        if (!s.Commands && widgets.Any(w => WallWidgets.Commands(w.Kind)))
            return Error.Invalid(T("Permettez les boutons de commande, ou retirez les boutons de l'écran."));

        // Un lieu ou un appareil hors de ceux de la personne : refusé, avant même de dire s'il existe.
        var shownPlaces = widgets.Select(w => w.PlaceId).OfType<Guid>().Distinct().ToList();
        if (current.Places is { } mine && shownPlaces.Any(p => !mine.Contains(p))) return Error.Forbidden;
        if (await db.Places.CountAsync(p => shownPlaces.Contains(p.Id), stop) != shownPlaces.Count) return Error.Invalid(T("Ce lieu n'existe plus."));
        var moded = widgets.Where(w => w.Kind == WidgetKind.Mode).Select(w => w.PlaceId!.Value).Distinct().ToList();
        if (await db.PlaceModes.CountAsync(m => m.Enabled && moded.Contains(m.PlaceId), stop) != moded.Count)
            return Error.Invalid(T("Ce lieu ne se sert pas des modes de la maison."));
        var holders = widgets.Select(w => w.DeviceId).OfType<string>().Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Where(d => holders.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        if (devices.Count != holders.Count) return Error.Invalid(T("Cet appareil n'existe plus."));
        var asked = widgets.Select(w => w.SceneId).OfType<Guid>().Distinct().ToList();
        var scenes = await db.Scenes.Where(x => asked.Contains(x.Id)).Select(x => x.PlaceId).ToListAsync(stop);
        if (scenes.Count != asked.Count) return Error.Invalid(T("Une ambiance de cet écran n'existe plus : retirez-la."));
        var places = devices.Values.Select(d => d.PlaceId).Concat(shownPlaces).Concat(scenes).Distinct().ToArray();

        // « Tous les lieux de cet écran » : sans aucun lieu, il dirait toujours que tout fonctionne.
        if (places.Length == 0 && widgets.Exists(w => w.Kind == WidgetKind.Faults)) return Error.Invalid(T("Choisissez le lieu du widget « Matériel en défaut »."));

        var measured = await db.LatestValues.Where(l => holders.Contains(l.DeviceId)).Select(l => new { l.DeviceId, l.Metric }).ToListAsync(stop);
        foreach (var widget in widgets)
        {
            var device = widget.DeviceId is { } id ? devices[id] : null;
            // Une mesure déjà reçue, ou annoncée par la carte dans sa description.
            if (WallWidgets.NeedsMetric(widget.Kind)
                && !measured.Any(m => m.DeviceId == device!.Id && m.Metric == widget.Metric)
                && device!.Contract?.Signals.Any(signal => signal.Code == widget.Metric) != true)
                return Error.Invalid(T($"« {device.Name} » n'envoie pas cette mesure."));
            if (widget.Kind == WidgetKind.Button && !WallButtons.Allows(device!, catalog, widget))
                return Error.Invalid(T("Ce bouton ne se met pas sur un écran mural."));
        }

        // Un accord déjà donné reste, même si le direct de la caméra est éteint entre-temps : il ne montre alors plus rien.
        var opened = widgets.Where(w => w.Live && !WallWidgets.Shows(wall.Widgets, w.DeviceId!)).Select(w => devices[w.DeviceId!]).ToList();
        if (opened.Count > 0)
        {
            if (!LiveAccess.Offered(access.Settings, current) || opened.Any(d => !d.Capabilities.Contains(LiveVideo.Start)))
                return Error.Invalid(T("Cet appareil n'a pas de direct."));
            if (opened.Find(d => !d.LiveAllowed) is { } off)
                return Error.Invalid(T($"Allumez d'abord le direct de « {off.Name} », sur sa fiche."));
        }

        if (!TryTime(s.NightFrom, out var from) || !TryTime(s.NightTo, out var to) || !WallRules.IsValidNight(from, to))
            return Error.Invalid(T("La nuit va d'une heure à une autre, au format 22:00, ou n'a aucune des deux."));

        // En dernier : un mot de passe juste ne doit pas être redemandé pour une autre erreur.
        if (opened.Count > 0 && await access.CheckAsync(current, s.Password) is { } refused) return refused;

        wall.Name = name;
        wall.PlaceIds = places;
        wall.Commands = s.Commands;
        wall.Widgets = widgets;
        (wall.NightFrom, wall.NightTo) = (from, to);
        // L'écran ne verra jamais plus que ce que voit la personne qui le règle.
        wall.ManagedBy = current.UserId;
        return null;
    }

    private static bool TryTime(string? text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeOnly.TryParseExact(text.Trim(), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        time = parsed;
        return true;
    }

    public static string? Say(TimeOnly? time) => time?.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static async Task<List<WallScreenView>> ViewsAsync(this KiwibiDbContext db, List<WallScreen> walls, DateTimeOffset now,
        CancellationToken stop)
    {
        var users = walls.Select(w => w.UserId).ToList();
        var linked = (await db.Sessions.Where(s => users.Contains(s.UserId) && s.RevokedAt == null && s.ExpiresAt > now)
            .Select(s => s.UserId).Distinct().ToListAsync(stop)).ToHashSet();
        return [.. walls.Select(w => new WallScreenView(
            w.Id, w.Name, w.PlaceIds, w.Commands, Say(w.NightFrom), Say(w.NightTo),
            w.CreatedAt, w.LinkedAt, w.LastSeenAt, linked.Contains(w.UserId), w.Widgets))];
    }

    /// <summary>Coupe les tablettes reliées à cet écran.</summary>
    public static Task<int> UnlinkAsync(this KiwibiDbContext db, WallScreen wall, DateTimeOffset now, CancellationToken stop) =>
        db.Sessions.Where(s => s.UserId == wall.UserId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
}

/// <summary>
/// Permettre le direct d'une caméra sur un écran : personne ne se connecte sur une tablette au mur, donc le mot de passe
/// de qui le permet est redemandé.
/// </summary>
public sealed class WallLiveAccess(UserManager<AppUser> users, LiveSettings settings)
{
    internal LiveSettings Settings => settings;

    internal async Task<Error?> CheckAsync(CurrentAccount current, string? password) =>
        await Passwords.CheckAsync(users, (await users.FindByIdAsync(current.UserId.ToString()))!, password);
}

/// <summary>Administrateurs seulement : null pour un utilisateur.</summary>
public sealed record ListWalls;

public sealed class ListWallsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : IQueryHandler<ListWalls, List<WallScreenView>?>
{
    public async Task<List<WallScreenView>?> HandleAsync(ListWalls query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || current.Wall is not null) return null;
        var walls = await db.WallScreens.AsNoTracking().OrderBy(w => w.CreatedAt).ToListAsync(stop);
        return await db.ViewsAsync([.. walls.Where(current.Sees)], clock.GetUtcNow(), stop);
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record CreateWall(WallSettings Settings);

public sealed class CreateWallHandler(
    KiwibiDbContext db, CurrentAccount current, UserManager<AppUser> users, CatalogCache catalogs, WallLiveAccess access, TimeProvider clock)
    : ICommandHandler<CreateWall, WallScreenView>
{
    public async Task<Result<WallScreenView>> HandleAsync(CreateWall command, CancellationToken stop)
    {
        if (await db.WallScreens.CountAsync(stop) >= WallRules.MaxPerAccount)
            return new Error(ErrorKind.Conflict, T($"{WallRules.MaxPerAccount} écrans muraux au plus par compte : supprimez-en un."));
        var now = clock.GetUtcNow();
        var wall = new WallScreen { Name = "", CreatedAt = now };
        if (await db.ApplyAsync(current, wall, command.Settings, await catalogs.GetAsync(Language.Current, stop), access, stop) is { } error)
            return error;

        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // Identity veut une adresse unique : « .invalid » est réservé, rien n'y part jamais. Pas de mot de passe : on
        // n'entre dans cet utilisateur que par le code de l'écran.
        var user = new AppUser
        {
            UserName = $"wall-{wall.Id:N}", Email = $"wall-{wall.Id:N}@kiwibi.invalid", DisplayName = wall.Name,
            CreatedAt = now, EmailConfirmed = false, LockoutEnabled = true,
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
        wall.UserId = user.Id;
        db.WallScreens.Add(wall);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        return (await db.ViewsAsync([wall], now, stop)).Single();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record ChangeWall(Guid Id, WallSettings Settings);

public sealed class ChangeWallHandler(
    KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, WallLiveAccess access, LiveKeeper live, TimeProvider clock)
    : ICommandHandler<ChangeWall, WallScreenView>
{
    public async Task<Result<WallScreenView>> HandleAsync(ChangeWall command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } wall) return Error.NotFound;
        if (await db.ApplyAsync(current, wall, command.Settings, await catalogs.GetAsync(Language.Current, stop), access, stop) is { } error)
            return error;
        // Son nom est aussi celui de l'auteur des commandes envoyées depuis l'écran.
        await db.Users.Where(u => u.Id == wall.UserId).ExecuteUpdateAsync(u => u.SetProperty(x => x.DisplayName, wall.Name), stop);
        await db.SaveChangesAsync(stop);
        await live.EndAllAsync(v => v.User == wall.UserId && !WallWidgets.Shows(wall.Widgets, v.Stream.Device), stop);
        return (await db.ViewsAsync([wall], clock.GetUtcNow(), stop)).Single();
    }
}

/// <summary>Un écran se recrée vite : il ne passe pas par la corbeille. Son utilisateur part avec lui, et ses sessions.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteWall(Guid Id);

public sealed class DeleteWallHandler(KiwibiDbContext db, CurrentAccount current, SettingTrail trail, LiveKeeper live) : ICommandHandler<DeleteWall, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteWall command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } wall) return Error.NotFound;
        await trail.NoteAsync(db, wall, ChangeAction.Deleted, stop);
        await db.Users.Where(u => u.Id == wall.UserId).ExecuteDeleteAsync(stop);
        await live.EndAllAsync(v => v.User == wall.UserId, stop);
        return new Done();
    }
}

/// <summary>Coupe la tablette reliée (perdue, volée, remplacée) sans toucher aux réglages de l'écran.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record UnlinkWall(Guid Id);

public sealed class UnlinkWallHandler(KiwibiDbContext db, CurrentAccount current, LiveKeeper live, TimeProvider clock) : ICommandHandler<UnlinkWall, Done>
{
    public async Task<Result<Done>> HandleAsync(UnlinkWall command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } wall) return Error.NotFound;
        (wall.LinkHash, wall.LinkExpiresAt) = (null, null);
        await db.SaveChangesAsync(stop);
        await db.UnlinkAsync(wall, clock.GetUtcNow(), stop);
        await live.EndAllAsync(v => v.User == wall.UserId, stop);
        return new Done();
    }
}

/// <summary>Un nouveau code à scanner ; il remplace le précédent s'il n'a pas servi.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record NewWallLink(Guid Id);

public sealed class NewWallLinkHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<NewWallLink, WallLinkView>
{
    public async Task<Result<WallLinkView>> HandleAsync(NewWallLink command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } wall) return Error.NotFound;
        var code = WallRules.NewLinkCode();
        var expires = clock.GetUtcNow() + WallRules.LinkLifetime;
        (wall.LinkHash, wall.LinkExpiresAt) = (SessionService.Hash(code), expires);
        await db.SaveChangesAsync(stop);
        return new WallLinkView(code, expires);
    }
}

/// <summary>
/// La tablette arrive avec le code : elle reçoit la session de l'écran. Le code ne sert qu'une fois, et la tablette
/// reliée avant celle-ci est coupée : un écran, une tablette.
/// </summary>
[Anonymous]
public sealed record EnterWall(string? Code);

public sealed class EnterWallHandler(KiwibiDbContext db, SessionService sessions, CurrentAccount current, LiveKeeper live, TimeProvider clock)
    : ICommandHandler<EnterWall, SignInOutcome>
{
    private static readonly Error Refused =
        new(ErrorKind.Unauthorized, T("Ce code n'est plus valable : affichez-en un nouveau depuis la page « Écrans muraux »."));

    public async Task<Result<SignInOutcome>> HandleAsync(EnterWall command, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(command.Code)) return Refused;
        var (hash, now) = (SessionService.Hash(WallRules.NormalizeLinkCode(command.Code)), clock.GetUtcNow());
        var wall = await db.WallScreens.IgnoreQueryFilters().SingleOrDefaultAsync(w => w.LinkHash == hash, stop);
        if (wall is null || wall.LinkExpiresAt <= now) return Refused;

        // La base n'écrit que pour le compte courant : celui de l'écran.
        current.Id = wall.AccountId;
        await db.UnlinkAsync(wall, now, stop);
        await live.EndAllAsync(v => v.User == wall.UserId, stop);
        (wall.LinkHash, wall.LinkExpiresAt, wall.LinkedAt) = (null, null, now);
        var tokens = await sessions.OpenForWallAsync(wall.UserId, stop);
        await db.SaveChangesAsync(stop);
        return new SignInOutcome(tokens, null);
    }
}

// --- Ce que montre l'écran

public sealed record WallPlaceView(Guid Id, string Name, bool Placed);

public sealed record WallValueView(string Metric, double Value, DateTimeOffset At);

public sealed record WallDeviceView(string Id, string Name, Guid PlaceId, bool Online, DateTimeOffset? LastSeenAt, List<WallValueView> Values);

public sealed record WallAlertView(Guid Id, string RuleName, string DeviceName, Guid PlaceId, DateTimeOffset OpenedAt);

/// <summary>Un widget tel que la tablette le montre ; « Index » est ce qu'elle renvoie pour un bouton, une courbe, une photo.</summary>
/// <param name="PhotoAt">Pour une photo : la date de la dernière, null s'il n'y en a pas encore.</param>
/// <param name="PassedAt">Pour une photo : quelqu'un est passé il y a moins d'une minute.</param>
/// <param name="Live">Pour une photo : la toucher montre le direct, permis des deux côtés.</param>
/// <param name="Faults">Pour « Matériel en défaut » : combien, et les premières.</param>
public sealed record WallWidgetView(
    int Index, WidgetKind Kind, int Size, string? DeviceId, Guid? PlaceId, string? Metric, DateTimeOffset? PhotoAt = null,
    DateTimeOffset? PassedAt = null, bool Live = false, FaultSummary? Faults = null);

/// <param name="Devices">Ceux de ses widgets et de ses lieux montrés en entier, encore visibles depuis l'écran.</param>
/// <param name="Buttons">Vides si les commandes ne sont pas permises, et sans ceux dont l'appareil n'est plus visible.</param>
public sealed record WallView(
    string Name, List<WallPlaceView> Places, bool Commands, string? NightFrom, string? NightTo, List<WallWidgetView> Widgets,
    List<WallDeviceView> Devices, List<WallAlertView> Alerts, List<WallButtonView> Buttons, List<WallSceneView> Scenes, List<WallModeView> Modes);

/// <summary>Tout ce que montre l'écran, en une lecture. Null hors d'une session d'écran.</summary>
public sealed record GetWall;

public sealed class GetWallHandler(KiwibiDbContext db, CurrentAccount current, LiveSettings live, FaultReader faults, TimeProvider clock) : IQueryHandler<GetWall, WallView?>
{
    public async Task<WallView?> HandleAsync(GetWall query, CancellationToken stop)
    {
        if (current.Wall is not { } session) return null;
        var wall = await db.WallScreens.SingleAsync(w => w.Id == session.Id, stop);
        var now = clock.GetUtcNow();
        if (wall.LastSeenAt is not { } seen || now - seen >= WallRules.SeenEvery)
            await db.WallScreens.Where(w => w.Id == wall.Id).ExecuteUpdateAsync(w => w.SetProperty(x => x.LastSeenAt, now), stop);

        // Les lieux et appareils sont déjà limités par la session : ceux de l'écran que la personne qui le règle voit encore.
        var places = await db.Places.OrderBy(p => p.Name)
            .Select(p => new WallPlaceView(p.Id, p.Name, p.Latitude != null && p.Longitude != null)).ToListAsync(stop);
        var named = wall.Widgets.Select(w => w.DeviceId).OfType<string>().Distinct().ToList();
        var whole = wall.Widgets.Select(w => w.PlaceId).OfType<Guid>().Distinct().ToList();
        var shown = await db.Devices.Where(d => named.Contains(d.Id) || whole.Contains(d.PlaceId)).OrderBy(d => d.Name)
            .Select(d => new { d.Id, d.Name, d.PlaceId, d.Online, d.LastSeenAt, d.LiveAllowed, d.Capabilities }).ToListAsync(stop);
        var ids = shown.Select(d => d.Id).ToList();
        var values = (await db.LatestValues.Where(l => ids.Contains(l.DeviceId)).OrderBy(l => l.Metric).ToListAsync(stop))
            .ToLookup(l => l.DeviceId);
        var alerts = await db.Alerts.Where(a => a.OpenedAt != null && a.ClosedAt == null && ids.Contains(a.DeviceId))
            .OrderByDescending(a => a.OpenedAt)
            .Select(a => new WallAlertView(a.Id, a.Rule!.Name,
                a.Rule.Kind == AlertKind.Silence ? db.Places.Where(p => p.Id == a.Device!.PlaceId).Select(p => p.Name).First() : a.Device!.Name, a.Device!.PlaceId, a.OpenedAt!.Value)).ToListAsync(stop);

        var widgets = new List<WallWidgetView>();
        foreach (var (widget, index) in wall.Widgets.Select((w, i) => (w, i)))
        {
            DateTimeOffset? photoAt = null, passedAt = null;
            var watch = false;
            if (widget.Kind == WidgetKind.Photo && shown.Find(d => d.Id == widget.DeviceId) is { } camera)
            {
                var photos = WallPhotos.Latest(db, camera.Id);
                photoAt = await photos.Select(p => (DateTimeOffset?)p.At).FirstOrDefaultAsync(stop);
                if (photoAt > now - WallPhotos.JustPassed)
                    passedAt = await photos.Where(p => p.Signal == SightingRule.Person && p.At > now - WallPhotos.JustPassed)
                        .Select(p => (DateTimeOffset?)p.At).FirstOrDefaultAsync(stop);
                watch = widget.Live && camera.LiveAllowed && camera.Capabilities.Contains(LiveVideo.Start) && LiveAccess.OfferedToWall(live, current);
            }
            widgets.Add(new WallWidgetView(index, widget.Kind, widget.Size, widget.DeviceId, widget.PlaceId, widget.Metric, photoAt, passedAt, watch,
                widget.Kind == WidgetKind.Faults ? await faults.SummaryAsync(widget.PlaceId, stop, discreet: true) : null));
        }

        return new WallView(wall.Name, places, wall.Commands, WallScope.Say(wall.NightFrom), WallScope.Say(wall.NightTo), widgets,
            [.. shown.Select(d => new WallDeviceView(d.Id, d.Name, d.PlaceId, d.Online, d.LastSeenAt,
                [.. values[d.Id].Select(v => new WallValueView(v.Metric, v.Value, v.At))]))],
            alerts, await WallButtons.ViewsAsync(db, wall, stop), await WallScenes.ViewsAsync(db, wall, now, stop),
            await WallModes.ViewsAsync(db, wall, stop));
    }
}

/// <summary>Les photos qu'un écran peut montrer : jamais celle d'un événement fermé (confidentiel) de l'appareil.</summary>
internal static class WallPhotos
{
    /// <summary>Le temps pendant lequel l'écran dit que quelqu'un est passé.</summary>
    public static readonly TimeSpan JustPassed = TimeSpan.FromMinutes(1);

    public static IQueryable<Photo> Latest(KiwibiDbContext db, string deviceId) =>
        db.Photos.Where(p => p.DeviceId == deviceId
                && db.Devices.Any(d => d.Id == p.DeviceId
                    && (p.Signal == null || !d.Closed.Any(c => p.Signal == c || p.Signal.StartsWith(c + ".")))))
            .OrderByDescending(p => p.At).ThenByDescending(p => p.EventId);
}

/// <summary>Le widget d'écran d'un rang, s'il est de cette sorte. Null hors d'une session d'écran.</summary>
internal static class WallWidgetLookup
{
    public static async Task<WallWidget?> FindAsync(KiwibiDbContext db, CurrentAccount current, int index, WidgetKind kind, CancellationToken stop)
    {
        if (current.Wall is not { } session) return null;
        var widgets = await db.WallScreens.Where(w => w.Id == session.Id).Select(w => w.Widgets).SingleAsync(stop);
        return index >= 0 && index < widgets.Count && widgets[index].Kind == kind ? widgets[index] : null;
    }
}

/// <summary>La courbe d'un widget « courbe » : 24 heures. Null si ce n'en est pas une.</summary>
public sealed record GetWallChart(int Index);

public sealed class GetWallChartHandler(KiwibiDbContext db, CurrentAccount current, IQueryHandler<GetMeasurements, List<MeasurePoint>?> measurements)
    : IQueryHandler<GetWallChart, List<MeasurePoint>?>
{
    public async Task<List<MeasurePoint>?> HandleAsync(GetWallChart query, CancellationToken stop) =>
        await WallWidgetLookup.FindAsync(db, current, query.Index, WidgetKind.Chart, stop) is { } widget
            ? await measurements.HandleAsync(new GetMeasurements(widget.DeviceId!, widget.Metric!, WallWidgets.ChartHours), stop)
            : null;
}

/// <summary>La dernière photo d'un widget « photo » (JPEG). Null s'il n'y en a pas, ou si ce n'est pas un tel widget.</summary>
public sealed record GetWallPhoto(int Index);

public sealed class GetWallPhotoHandler(KiwibiDbContext db, CurrentAccount current, PhotoSafe safe) : IQueryHandler<GetWallPhoto, byte[]?>
{
    public async Task<byte[]?> HandleAsync(GetWallPhoto query, CancellationToken stop)
    {
        if (await WallWidgetLookup.FindAsync(db, current, query.Index, WidgetKind.Photo, stop) is not { } widget) return null;
        return await WallPhotos.Latest(db, widget.DeviceId!).Select(p => p.Content).FirstOrDefaultAsync(stop) is { } content
            ? safe.Open(content) : null;
    }
}

/// <summary>
/// La météo du premier lieu placé de l'écran, position arrondie à 1 km. Null si l'écran ne la montre pas, si aucun de
/// ses lieux n'est placé, ou si le serveur n'a pas de service météo.
/// </summary>
public sealed record GetWallWeather;

public sealed class GetWallWeatherHandler(KiwibiDbContext db, CurrentAccount current, IWeather? weather = null)
    : IQueryHandler<GetWallWeather, Forecast?>
{
    public async Task<Forecast?> HandleAsync(GetWallWeather query, CancellationToken stop)
    {
        if (current.Wall is not { } session || weather is null) return null;
        var widgets = await db.WallScreens.Where(w => w.Id == session.Id).Select(w => w.Widgets).SingleAsync(stop);
        if (widgets.All(w => w.Kind != WidgetKind.Weather)) return null;
        return await weather.FirstAsync(db.Places, stop);
    }
}
