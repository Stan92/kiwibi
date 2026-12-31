using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenes;
using Kiwibi.Application.Support;
using Kiwibi.Application.Walls;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Passes;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Passes;

internal static class PassThings
{
    /// <summary>« Arrosage », « Salon », « Température · Serre » : ce qui est confié, en mots. Null si l'appareil ne le fait plus.</summary>
    public static string? NameOf(WallWidget thing, Device device, Catalog catalog)
    {
        var own = catalog.For(device.Contract);
        if (thing.Kind == WidgetKind.Value) return $"{own.Signals.FirstOrDefault(s => s.Code == thing.Metric)?.Name ?? thing.Metric} · {device.Name}";
        if (thing.Element is null) return own.FindOrder(thing.Type!) is { } order ? $"{order.Name} · {device.Name}" : null;
        return device.Elements.FirstOrDefault(e => e.Id == thing.Element) is { } element
            && device.Contract?.In(catalog.Language).Kinds?.FirstOrDefault(k => k.Kind == element.Kind) is { } kind
            ? Elements.Label(element, kind.Name) : null;
    }

    /// <summary>
    /// De l'état de la carte, seulement ce que règle ce bouton : le reste (ses autres réglages, un texte, des réveils)
    /// n'est pas confié.
    /// </summary>
    public static Dictionary<string, string> StateFor(Device device, Order? order)
    {
        if (order is null) return [];
        var keys = order.Parameters.Select(p => $"{order.Code}_{p.Code}").Concat(order.Parameters.Select(p => p.ChoicesFrom).OfType<string>()).Append(order.Code).ToHashSet();
        return device.State.Where(s => keys.Contains(s.Key)).ToDictionary();
    }
}

/// <param name="Index">Son rang dans l'accès.</param>
public sealed record PassValueView(int Index, string DeviceId, string DeviceName, string Metric, bool Online, double? Value, DateTimeOffset? At);

/// <summary>Tout ce que voit l'invité. Hors de ses heures : seulement quand revenir, sans rien de la maison.</summary>
/// <param name="Host">Le prénom de qui l'a donné.</param>
public sealed record GuestView(
    string Name, string Host, string? PlaceName, PassPhase Phase, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? HourFrom, string? HourTo,
    List<WallButtonView> Buttons, List<WallSceneView> Scenes, List<PassValueView> Values);

/// <summary>La page de l'invité. Null hors d'un accès de passage.</summary>
public sealed record GetGuestPage;

public sealed class GetGuestPageHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock)
    : IQueryHandler<GetGuestPage, GuestView?>
{
    public async Task<GuestView?> HandleAsync(GetGuestPage query, CancellationToken stop)
    {
        if (current.Pass is not { } session) return null;
        var pass = await db.Passes.AsNoTracking().SingleAsync(p => p.Id == session.Id, stop);
        var now = clock.GetUtcNow();
        if (pass.LastSeenAt is not { } seen || now - seen >= WallRules.SeenEvery)
            await db.Passes.Where(p => p.Id == pass.Id).ExecuteUpdateAsync(p => p.SetProperty(x => x.LastSeenAt, now), stop);
        // Son prénom suffit : l'invité le connaît, et le lien a pu être transmis.
        var host = await db.Users.Where(u => u.Id == pass.GivenBy).Select(u => u.DisplayName).SingleOrDefaultAsync(stop) ?? "";
        var place = await db.Places.Where(p => p.Id == pass.PlaceId).Select(p => p.Name).SingleOrDefaultAsync(stop);
        GuestView View(List<WallButtonView> buttons, List<WallSceneView> scenes, List<PassValueView> values) => new(
            pass.Name, host.Trim().Split(' ')[0], place, session.Phase, pass.StartsAt, pass.EndsAt, PassScope.Say(pass.HourFrom),
            PassScope.Say(pass.HourTo), buttons, scenes, values);
        if (session.Phase != PassPhase.Open) return View([], [], []);

        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var ids = pass.Things.Select(t => t.DeviceId).OfType<string>().Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Include(d => d.Latest).Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var asked = pass.Things.Select(t => t.SceneId).OfType<Guid>().Distinct().ToList();
        var scenes = await db.Scenes.AsNoTracking().Where(s => asked.Contains(s.Id)).ToDictionaryAsync(s => s.Id, stop);
        var (buttons, lit, values) = (new List<WallButtonView>(), new List<WallSceneView>(), new List<PassValueView>());
        foreach (var (thing, index) in pass.Things.Select((t, i) => (t, i)))
        {
            if (thing.SceneId is { } id)
            {
                if (scenes.TryGetValue(id, out var scene)) lit.Add(new WallSceneView(index, scene.Id, scene.Name, scene.Icon, null));
                continue;
            }
            // Retiré, ou déménagé dans un autre lieu : il n'est plus confié.
            if (!devices.TryGetValue(thing.DeviceId!, out var device)) continue;
            if (thing.Kind == WidgetKind.Value)
            {
                var latest = device.Latest.FirstOrDefault(l => l.Metric == thing.Metric);
                values.Add(new PassValueView(index, device.Id, device.Name, thing.Metric!, device.Online, latest?.Value, latest?.At));
            }
            else
                buttons.Add(new WallButtonView(index, device.Id, device.Name, device.PlaceId, device.Online, device.ContractAt,
                    thing.Element is null ? PassThings.StateFor(device, catalog.For(device.Contract).FindOrder(thing.Type!)) : [],
                    thing.Type!, thing.Element, thing.Element is null ? null : device.Elements.FirstOrDefault(e => e.Id == thing.Element)));
        }
        return View(buttons, lit, values);
    }
}

/// <summary>
/// Le vocabulaire de la page de l'invité : le commun, et de chaque carte seulement ce qui lui est confié. Les autres
/// cartes du lieu n'y sont pas, ni leurs descriptions. Null hors d'un accès ouvert.
/// </summary>
public sealed record GetGuestCatalog;

public sealed class GetGuestCatalogHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs) : IQueryHandler<GetGuestCatalog, CatalogView?>
{
    public async Task<CatalogView?> HandleAsync(GetGuestCatalog query, CancellationToken stop)
    {
        if (current.Pass is not { Phase: PassPhase.Open } session) return null;
        var things = await db.Passes.Where(p => p.Id == session.Id).Select(p => p.Things).SingleAsync(stop);
        var ids = things.Select(t => t.DeviceId).OfType<string>().Distinct().ToList();
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id) && d.Contract != null).ToListAsync(stop);
        return new CatalogView(catalog.Signals, catalog.Orders, Categories.All, devices.ToDictionary(d => d.Id, d =>
        {
            var mine = things.Where(t => t.DeviceId == d.Id).ToList();
            var (own, shown) = (catalog.For(d.Contract), d.Contract!.In(catalog.Language));
            var orders = mine.Where(t => t.Kind == WidgetKind.Button && t.Element is null).Select(t => t.Type).ToHashSet();
            var kinds = mine.Where(t => t.Element is not null).Select(t => t.Type).ToHashSet();
            var metrics = mine.Select(t => t.Metric).ToHashSet();
            return new ContractView(d.ContractAt, "", "", null,
                [.. own.Signals.Except(catalog.Signals).Where(s => metrics.Contains(s.Code))],
                [.. own.Orders.Except(catalog.Orders).Where(o => orders.Contains(o.Code) || (Elements.Split(o.Code) is var (kind, _) && kinds.Contains(kind)))],
                [], null, [], [.. (shown.Kinds ?? []).Where(k => kinds.Contains(k.Kind))], [], null, []);
        }));
    }
}

/// <summary>L'invité touche un bouton : seulement ceux confiés, et seulement pendant les heures de l'accès.</summary>
[AllowedFor(MemberRole.User)]
public sealed record PressPassButton(int Index, string? Type, Dictionary<string, string>? Data);

public sealed class PressPassButtonHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, SendDeviceCommandHandler send)
    : ICommandHandler<PressPassButton, Done>
{
    public async Task<Result<Done>> HandleAsync(PressPassButton command, CancellationToken stop)
    {
        if (current.Pass is not { Phase: PassPhase.Open } session) return Error.Forbidden;
        var things = await db.Passes.Where(p => p.Id == session.Id).Select(p => p.Things).SingleAsync(stop);
        var result = await WallButtons.PressAsync(db, catalogs, send, things, command.Index, command.Type, command.Data, stop);
        // La commande elle-même en dit plus qu'il n'en faut (son auteur, son historique) : l'état de la page suffit.
        return result.Error is { } error ? error : new Done();
    }
}

/// <summary>L'invité lance une ambiance confiée. Il ne la défait pas : quelqu'un du compte peut l'avoir relancée.</summary>
[AllowedFor(MemberRole.User)]
public sealed record PressPassScene(int Index, Guid Scene);

public sealed class PressPassSceneHandler(KiwibiDbContext db, CurrentAccount current, ICommandHandler<RunScene, SceneRunView> run)
    : ICommandHandler<PressPassScene, WallSceneResult>
{
    public async Task<Result<WallSceneResult>> HandleAsync(PressPassScene command, CancellationToken stop)
    {
        if (current.Pass is not { Phase: PassPhase.Open } session) return Error.Forbidden;
        var things = await db.Passes.Where(p => p.Id == session.Id).Select(p => p.Things).SingleAsync(stop);
        if (things.ElementAtOrDefault(command.Index) is not { Kind: WidgetKind.Scene } thing || thing.SceneId != command.Scene) return Error.NotFound;
        var result = await run.HandleAsync(new RunScene(command.Scene), stop);
        if (result.Error is { } error) return error;
        var lines = result.Value!.Lines;
        // Sans nommer les appareils : ils ne lui sont pas tous confiés.
        var missed = lines.Count(l => l.Error is not null);
        return new WallSceneResult(lines.Any(l => l.Commands.Length > 0),
            missed == 0 ? [] : [(missed == 1 ? T("un appareil") : T($"{missed} appareils")).ToString()]);
    }
}
