using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Places;

/// <summary>Une lumière. <paramref name="On"/> est null si la carte n'a pas dit son état.</summary>
/// <param name="Reachable">Faux : l'ampoule ne répond plus à sa carte, coupée à son interrupteur par exemple.</param>
internal sealed record RoomLight(bool? On, bool Reachable)
{
    /// <summary>Allumée, ou peut-être, et joignable : lui dire de s'éteindre a un sens.</summary>
    public bool CanGoOut => On != false && Reachable;
}

/// <summary>Une lumière là où elle est rangée, et de quoi la commander.</summary>
/// <param name="Element">L'objet derrière la carte ; null : l'appareil lui-même.</param>
/// <param name="Parameter">Le réglage de l'ordre <paramref name="Type"/> qui l'allume ou l'éteint.</param>
internal sealed record PlacedLight(Device Device, string? Element, Guid? RoomId, string Name, string Type, string Parameter, RoomLight Light)
{
    public Dictionary<string, string> Turn(bool on)
    {
        Dictionary<string, string> data = new() { [Parameter] = on ? "on" : "off" };
        if (Element is not null) data[Elements.DataKey] = Element;
        return data;
    }
}

/// <param name="RoomId">Null : rangée nulle part ; « toute la maison » la comprend.</param>
public sealed record RoomLightView(Guid PlaceId, Guid? RoomId, string Name, string DeviceId);

/// <summary>Les lumières des lieux visibles : de quoi dire ce qu'une pièce commande aujourd'hui.</summary>
public sealed record ListRoomLights;

public sealed class ListRoomLightsHandler(KiwibiDbContext db, CatalogCache catalogs) : IQueryHandler<ListRoomLights, List<RoomLightView>>
{
    public async Task<List<RoomLightView>> HandleAsync(ListRoomLights query, CancellationToken stop)
    {
        var (catalog, lights) = (await catalogs.GetAsync(Language.Current, stop), new List<RoomLightView>());
        foreach (var place in await db.Places.AsNoTracking().OrderBy(p => p.Name).Select(p => p.Id).ToListAsync(stop))
            lights.AddRange((await RoomLights.OfPlaceAsync(db, catalog, place, stop)).Select(l => new RoomLightView(place, l.RoomId, l.Name, l.Device.Id)));
        return lights;
    }
}

internal static class RoomLights
{
    /// <summary>L'ordre d'une pièce entière, et le nom de sa seule valeur : « on » ou « off ». Aucune carte ne le reçoit tel quel.</summary>
    public const string Order = "lights";

    /// <summary>
    /// La lumière qu'est cet appareil, ou cet objet derrière lui ; null si ce n'en est pas une. Une prise ou une vanne
    /// s'éteint aussi, mais pas avec les lumières : elle fait peut-être marcher un congélateur ou l'arrosage.
    /// </summary>
    public static RoomLight? Of(DeviceContract? contract, DeviceKind device, bool switches, Dictionary<string, string> state, Element? element)
    {
        if (element is null)
            return switches && device.Category == Categories.Light ? new(IsOn(state, "switch"), true) : null;
        var kind = contract?.Kinds?.FirstOrDefault(k => k.Kind == element.Kind);
        return kind is not null && (kind.Category ?? Categories.Light) == Categories.Light
            && kind.Orders.Any(o => o.Code == "on") && Elements.Allows(element, "on")
            ? new(IsOn(element.State ?? [], "on"), element.Reachable != false) : null;
    }

    private static bool? IsOn(Dictionary<string, string> state, string code) => state.TryGetValue(code, out var value) ? value == "on" : null;

    /// <summary>Toutes les lumières d'un lieu, celles des cartes hors ligne comprises.</summary>
    public static async Task<List<PlacedLight>> OfPlaceAsync(KiwibiDbContext db, Catalog catalog, Guid place, CancellationToken stop)
    {
        var devices = await db.Devices.AsNoTracking().Where(d => d.PlaceId == place && d.DeletedAt == null)
            .Include(d => d.Latest).Include(d => d.ElementRooms).AsSplitQuery().OrderBy(d => d.Name).ThenBy(d => d.Id).ToListAsync(stop);
        var lights = new List<PlacedLight>();
        foreach (var device in devices)
        {
            var kind = Categories.Of(device.Contract, device.Category, device.Latest.Select(l => l.Metric), device.Capabilities);
            foreach (var element in device.Elements.Prepend(null))
            {
                if (Of(device.Contract, kind, device.Capabilities.Contains("switch"), device.State, element) is not { } light) continue;
                var type = element is null ? "switch" : Elements.OrderCode(element.Kind, "on");
                if (catalog.For(device.Contract).FindOrder(type) is not { Parameters: [var parameter, ..] }) continue;
                // Une ampoule n'a que sa pièce à elle, jamais celle de sa carte.
                var room = element is null ? device.RoomId : device.ElementRooms.FirstOrDefault(r => r.Element == element.Id)?.RoomId;
                lights.Add(new(device, element?.Id, room, element is null ? device.Name : DeviceOrders.ElementName(device, type, element.Id),
                    type, parameter.Code, light));
            }
        }
        return lights;
    }

    /// <summary>Les lumières que vise un automatisme : celles d'une pièce, ou de tout le lieu.</summary>
    public static async Task<List<PlacedLight>> OfTargetAsync(KiwibiDbContext db, Catalog catalog, RoomTarget target, CancellationToken stop)
    {
        var all = await OfPlaceAsync(db, catalog, target.PlaceId, stop);
        return target.RoomId is { } room ? all.FindAll(l => l.RoomId == room) : all;
    }

    /// <summary>Ce qu'il y a à faire maintenant pour les allumer, ou les éteindre.</summary>
    public static LightsPlan Plan(IEnumerable<PlacedLight> lights, bool on)
    {
        var plan = new LightsPlan([], [], []);
        foreach (var light in lights)
        {
            var answers = light.Device.Online && light.Light.Reachable;
            if (light.Light.On == on && (answers || !on)) plan.Already.Add(light);
            else if (answers) plan.Send.Add(light);
            // Coupée à son interrupteur, une ampoule est déjà éteinte. Derrière une carte hors ligne, elle est peut-être restée allumée.
            else if (on || !light.Device.Online) plan.Missed.Add(light);
        }
        return plan;
    }

    /// <summary>L'ordre d'une pièce, relu : vrai pour allumer. Null s'il n'est pas l'un des deux.</summary>
    public static bool? Read(string? type, IReadOnlyDictionary<string, string>? data) =>
        type == Order ? data?.GetValueOrDefault(Order) switch { "on" => true, "off" => false, _ => null } : null;

    public static Dictionary<string, string> Data(bool on) => new() { [Order] = on ? "on" : "off" };

    /// <summary>Pourquoi un automatisme ne peut pas viser cette pièce, avec les droits de la personne ; null s'il le peut.</summary>
    public static async Task<Text?> RefuseAsync(KiwibiDbContext db, Catalog catalog, RoomTarget target, CancellationToken stop)
    {
        if (await MissingAsync(db, target, stop) is { } missing) return missing;
        return (await OfTargetAsync(db, catalog, target, stop)).Count > 0 ? null
            : target.RoomId is null ? T("Aucune lumière dans ce lieu pour l'instant.") : T("Aucune lumière n'est rangée dans cette pièce.");
    }

    /// <summary>La pièce ou le lieu n'existe plus, ou la personne n'y a plus accès.</summary>
    public static async Task<Text?> MissingAsync(KiwibiDbContext db, RoomTarget target, CancellationToken stop)
    {
        if (!await db.Places.AnyAsync(p => p.Id == target.PlaceId, stop)) return T("Choisissez un lieu.");
        return target.RoomId is { } room && !await db.Rooms.AnyAsync(r => r.Id == room && r.PlaceId == target.PlaceId, stop) ? Gone : null;
    }

    public static readonly Text Gone = T("La pièce qu'il commandait a été supprimée.");
    public static readonly Text NoAnswer = T("La lumière est injoignable.");
}

/// <param name="Already">Déjà dans l'état voulu : rien à leur envoyer.</param>
/// <param name="Missed">Celles qui ne recevraient rien, et qu'il faut nommer.</param>
internal sealed record LightsPlan(List<PlacedLight> Send, List<PlacedLight> Already, List<PlacedLight> Missed);
