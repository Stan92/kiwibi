using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Walls;

/// <summary>Un bouton que l'on peut mettre sur un écran : la fenêtre de réglages les propose.</summary>
/// <param name="Element">L'ampoule, pour un bouton d'élément ; null pour un ordre de l'appareil.</param>
public sealed record WallButtonChoice(string DeviceId, string DeviceName, Guid PlaceId, string Type, string? Element, string Name);

/// <summary>Un bouton de l'écran, avec ce qu'il faut pour le commander, comme un favori du tableau de bord.</summary>
/// <param name="Index">Le rang de son widget dans l'écran : c'est lui que la tablette envoie.</param>
public sealed record WallButtonView(
    int Index, string DeviceId, string DeviceName, Guid PlaceId, bool Online, DateTimeOffset? ContractAt, Dictionary<string, string> State,
    string Type, string? ElementId, Element? Element);

internal static class WallButtons
{
    /// <summary>
    /// Un ordre que l'appareil sait faire et que l'écran peut donner, ou un élément qu'il annonce : une ampoule dont un ordre
    /// convient, ou un capteur dont la carte décrit l'état (il se lit, sans rien commander).
    /// </summary>
    public static bool Allows(Device device, Catalog catalog, WallWidget button)
    {
        var own = catalog.For(device.Contract);
        if (button.Element is null)
            return own.FindOrder(button.Type!) is { } order && WallRules.Fits(order) && device.Capabilities.Contains(order.Code);
        return device.Elements.Any(e => e.Id == button.Element && e.Kind == button.Type)
            && device.Contract?.Kinds?.FirstOrDefault(k => k.Kind == button.Type) is { } kind
            && (kind.States is not null || kind.Orders.Any(o => own.FindOrder(Elements.OrderCode(kind.Kind, o.Code)) is { } order && WallRules.Fits(order)));
    }

    /// <summary>
    /// Donne l'ordre d'un bouton choisi, pour un écran mural ou un invité de passage : seulement un bouton de la liste, et
    /// seulement son ordre (ou un ordre de son ampoule). Le reste (appareil en ligne, valeurs) est vérifié comme partout.
    /// </summary>
    public static async Task<Result<DeviceCommandView>> PressAsync(
        KiwibiDbContext db, CatalogCache catalogs, SendDeviceCommandHandler send, List<WallWidget> widgets, int index,
        string? type, Dictionary<string, string>? data, CancellationToken stop)
    {
        if (index < 0 || index >= widgets.Count || widgets[index] is not { Kind: WidgetKind.Button } button) return Error.NotFound;
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == button.DeviceId, stop) is not { } device) return Error.NotFound;
        var own = (await catalogs.GetAsync(Language.Current, stop)).For(device.Contract);
        var aimed = button.Element is null
            ? type == button.Type
            : Elements.Split(type) is var (kind, _) && kind == button.Type && data?.GetValueOrDefault(Elements.DataKey) == button.Element;
        if (!aimed || own.FindOrder(type) is not { } order || !WallRules.Fits(order)) return Error.Forbidden;
        return await send.HandleAsync(new SendDeviceCommand(device.Id, type, data), stop);
    }

    /// <summary>Les boutons de l'écran dont l'appareil est encore visible depuis lui.</summary>
    public static async Task<List<WallButtonView>> ViewsAsync(KiwibiDbContext db, WallScreen wall, CancellationToken stop)
    {
        var buttons = wall.Widgets.Select((w, index) => (w, index)).Where(x => x.w.Kind == WidgetKind.Button).ToList();
        if (!wall.Commands || buttons.Count == 0) return [];
        var ids = buttons.Select(b => b.w.DeviceId!).Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        return [.. buttons
            .Where(x => devices.ContainsKey(x.w.DeviceId!))
            .Select(x =>
            {
                var device = devices[x.w.DeviceId!];
                return new WallButtonView(x.index, device.Id, device.Name, device.PlaceId, device.Online, device.ContractAt, device.State,
                    x.w.Type!, x.w.Element, x.w.Element is null ? null : device.Elements.FirstOrDefault(e => e.Id == x.w.Element));
            })];
    }
}

/// <summary>Ce que l'on peut mettre en bouton sur un écran, parmi les appareils visibles. Null pour un simple utilisateur.</summary>
public sealed record ListWallButtonChoices;

public sealed class ListWallButtonChoicesHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs)
    : IQueryHandler<ListWallButtonChoices, List<WallButtonChoice>?>
{
    private static WallWidget Button(string device, string type, string? element = null) => new(WidgetKind.Button, 1, device, Type: type, Element: element);

    public async Task<List<WallButtonChoice>?> HandleAsync(ListWallButtonChoices query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || current.Wall is not null) return null;
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var devices = await db.Devices.AsNoTracking().OrderBy(d => d.Name).ToListAsync(stop);
        var choices = new List<WallButtonChoice>();
        foreach (var device in devices)
        {
            var own = catalog.For(device.Contract);
            choices.AddRange(device.Capabilities.Select(own.FindOrder).OfType<Order>()
                .Where(o => Elements.Split(o.Code) is null && WallButtons.Allows(device, catalog, Button(device.Id, o.Code)))
                .Select(o => new WallButtonChoice(device.Id, device.Name, device.PlaceId, o.Code, null, o.Name)));
            choices.AddRange(device.Elements
                .Where(e => WallButtons.Allows(device, catalog, Button(device.Id, e.Kind, e.Id)))
                .Select(e => new WallButtonChoice(device.Id, device.Name, device.PlaceId, e.Kind, e.Id,
                    Elements.Label(e, device.Contract!.In(catalog.Language).Kinds!.First(k => k.Kind == e.Kind).Name))));
        }
        return choices;
    }
}

/// <summary>
/// Un bouton de l'écran est touché. Seuls les boutons choisis pour lui partent, et seulement l'ordre de ce bouton (ou un
/// ordre de son ampoule) : la tablette ne peut rien commander d'autre. L'auteur de la commande est l'écran lui-même.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record PressWallButton(int Index, string? Type, Dictionary<string, string>? Data);

public sealed class PressWallButtonHandler(
    KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, SendDeviceCommandHandler send)
    : ICommandHandler<PressWallButton, DeviceCommandView>
{
    public async Task<Result<DeviceCommandView>> HandleAsync(PressWallButton command, CancellationToken stop)
    {
        if (current.Wall is not { Commands: true } session) return Error.Forbidden;
        var wall = await db.WallScreens.AsNoTracking().SingleAsync(w => w.Id == session.Id, stop);
        return await WallButtons.PressAsync(db, catalogs, send, wall.Widgets, command.Index, command.Type, command.Data, stop);
    }
}
