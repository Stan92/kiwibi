using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Catalog;

namespace Kiwibi.Application.Scenes;

/// <summary>Ce qu'une ambiance règle, et ses valeurs du moment.</summary>
internal static class SceneSteps
{
    /// <summary>L'ordre d'une ambiance entière dans un automatisme. Aucune carte ne le reçoit.</summary>
    public const string Order = "scene";

    /// <summary>Allumé ou éteint : éteint, le reste d'une ampoule ne compte pas, et la régler la rallumerait.</summary>
    private const string On = "on";

    /// <summary>
    /// Un réglage dont la carte annonce la valeur. Sans elle, il n'y aurait rien à reprendre ni à remettre : redémarrer une
    /// carte ou envoyer un message n'est pas une ambiance.
    /// </summary>
    public static bool Fits(Order order) => Timed.Fits(order) && DeviceOrders.CanPrepare(order) && Elements.CanPlan(order.Code);

    /// <summary>Les réglages du moment de cet appareil, chacun à part.</summary>
    public static IEnumerable<ScenarioStep> OfDevice(Device device, Catalog catalog)
    {
        var own = catalog.For(device.Contract);
        return device.Capabilities.Where(c => Elements.Split(c) is null).Select(own.FindOrder).OfType<Order>().Where(Fits)
            .Select(o => Now(device, o, null)).OfType<ScenarioStep>();
    }

    /// <summary>Les ordres qui règlent cet élément.</summary>
    public static IEnumerable<Order> OrdersOf(Device device, Catalog catalog, Element element)
    {
        var own = catalog.For(device.Contract);
        return (device.Contract?.Kinds?.FirstOrDefault(k => k.Kind == element.Kind)?.Orders ?? [])
            .Where(o => Elements.Allows(element, o.Code)).Select(o => own.FindOrder(Elements.OrderCode(element.Kind, o.Code))).OfType<Order>().Where(Fits);
    }

    /// <summary>Les réglages du moment de cet élément, qui vont ensemble. Vide si la carte n'en dit rien.</summary>
    public static ScenarioStep[] OfElement(Device device, Catalog catalog, Element element)
    {
        ScenarioStep[] steps = [.. OrdersOf(device, catalog, element).Select(o => Now(device, o, element.Id)).OfType<ScenarioStep>()];
        // L'allumage d'abord : une luminosité reçue par une ampoule éteinte pourrait être perdue.
        var on = steps.FirstOrDefault(s => s.Type == Elements.OrderCode(element.Kind, On));
        if (on is null) return steps;
        return on.Data!.Any(d => d.Key != Elements.DataKey && d.Value == "off") ? [on] : [on, .. steps.Where(s => s != on)];
    }

    private static ScenarioStep? Now(Device device, Order order, string? element)
    {
        Dictionary<string, string> aim = element is null ? [] : new() { [Elements.DataKey] = element };
        if (Timed.Before(order, DeviceOrders.CurrentOf(device, order, aim)) is not { } values) return null;
        return new ScenarioStep(device.Id, order.Code, element is null ? values : new(values) { [Elements.DataKey] = element });
    }

    /// <summary>L'ambiance qu'un automatisme lançait n'existe plus.</summary>
    public static readonly Text Gone = T("L'ambiance à lancer a été supprimée.");

    public static string? ElementOf(ScenarioStep step) => step.Data?.GetValueOrDefault(Elements.DataKey);

    /// <summary>Le réglage a déjà, ou encore, cette valeur.</summary>
    public static bool IsNow(Device device, Catalog catalog, ScenarioStep step) =>
        catalog.For(device.Contract).FindOrder(step.Type) is { } order
        && Timed.Same(order, DeviceOrders.CurrentOf(device, order, step.Data!), step.Data!);
}
