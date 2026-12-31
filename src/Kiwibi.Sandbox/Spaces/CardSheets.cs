using System.Globalization;
using Kiwibi.Core.Catalog;
using Kiwibi.Demo;

namespace Kiwibi.Sandbox.Spaces;

/// <summary>Une mesure de la carte, et ses bornes pour la régler à la main.</summary>
public sealed record MeasureView(string Code, string Name, string? Unit, int Decimals, double Value, double Min, double Max);

/// <summary>Un réglage reçu, tel que la carte l'applique.</summary>
public sealed record SettingView(string Code, string Name, string Value);

/// <summary>Une ampoule derrière la passerelle : son état, lu comme dans Kiwibi (allumée, luminosité, blanc ou couleur).</summary>
public sealed record LampView(string Name, bool Reachable, IReadOnlyDictionary<string, string> State);

/// <summary>Un événement que l'on peut faire arriver.</summary>
public sealed record EventChoice(string Type, string Name);

/// <summary>Un ordre reçu : son nom, un court résumé de ses données, et s'il a réussi.</summary>
public sealed record OrderView(DateTimeOffset At, string Name, string? Detail, bool Ok);

/// <summary>Où en est la carte : reliée à Kiwibi, en train de se relier, débranchée, ou en train de redémarrer.</summary>
public enum CardState { Online, Connecting, Unplugged, Restarting }

/// <summary>La fiche matérielle d'une carte virtuelle : ce que la vraie carte montrerait, et ce qu'on peut y toucher.</summary>
public sealed record CardView(
    string Profile, string Name, CardState State, string Version,
    IReadOnlyList<MeasureView> Measures, IReadOnlyList<SettingView> Settings, IReadOnlyList<LampView> Lamps,
    IReadOnlyList<EventChoice> Events, IReadOnlyList<OrderView> Orders);

/// <summary>Écrit la fiche d'une carte d'après son contrat, dans la langue de la demande.</summary>
public static class CardSheets
{
    /// <summary>Le détail d'un ordre est coupé au-delà : un message peut être long.</summary>
    public const int DetailLength = 80;

    public static CardView Of(string profile, DemoCard card)
    {
        var contract = card.Contract.In(Language.Current);
        var signals = contract.Signals.ToDictionary(s => s.Code);
        var values = card.Values;
        var settings = card.Settings;
        return new CardView(
            profile, card.Name, StateOf(card), card.Version,
            [
                .. card.Profile.Measures.Select(m => new MeasureView(m.Code, signals.GetValueOrDefault(m.Code)?.Name ?? m.Code,
                    signals.GetValueOrDefault(m.Code)?.Unit, m.Decimals, values.GetValueOrDefault(m.Code, m.Start), m.Min, m.Max)),
            ],
            [
                .. contract.Orders.Where(IsSetting).Where(o => settings.ContainsKey(o.Code))
                    .Select(o => new SettingView(o.Code, o.Name, Shown(o.Parameters[0], settings[o.Code]))),
            ],
            [.. card.Elements.Select(e => new LampView(e.Name, e.Reachable == true, e.State ?? []))],
            [.. contract.Signals.Where(s => s.Kind == SignalKind.Event).Select(s => new EventChoice(s.Code, s.Name))],
            [.. card.Orders.Select(o => Received(o, contract, card.Elements))]);
    }

    public static CardState StateOf(DemoCard card) =>
        card.Restarting ? CardState.Restarting : card.IsConnected ? CardState.Online : card.Plugged ? CardState.Connecting : CardState.Unplugged;

    /// <summary>Un réglage : un ordre à un seul paramètre « value », que la carte retient.</summary>
    public static bool IsSetting(Order order) => order.Parameters is [{ Code: "value" } parameter]
        && parameter.Kind is not (ParameterKind.Drawing or ParameterKind.Stations);

    /// <summary>Une valeur reçue, comme on la lirait sur la carte : le nom d'un choix, « Activé », l'unité d'un nombre.</summary>
    public static string Shown(OrderParameter parameter, string value) => parameter.Kind switch
    {
        ParameterKind.Switch => value == "on" ? T("Activé").ToString() : T("Désactivé").ToString(),
        ParameterKind.Choice => parameter.Choices.FirstOrDefault(c => c.Code == value)?.Name ?? value,
        ParameterKind.Number when parameter.Unit is { } unit && double.TryParse(value, CultureInfo.InvariantCulture, out var number) =>
            new Quantity(number, 15, unit).ToString(),
        ParameterKind.Color => $"#{value}",
        _ => Cut(value),
    };

    private static OrderView Received(ReceivedOrder order, DeviceContract contract, Element[] lamps)
    {
        if (Elements.Split(order.Type) is var (kind, code))
        {
            var lamp = order.Data.GetValueOrDefault(Elements.DataKey) is { } id ? lamps.FirstOrDefault(l => l.Id == id) : null;
            var described = contract.Kinds?.FirstOrDefault(k => k.Kind == kind)?.Orders.FirstOrDefault(o => o.Code == code);
            var name = described?.Name ?? code;
            if (lamp is { Name.Length: > 0 }) name = $"{lamp.Name} : {name}";
            var value = order.Data.GetValueOrDefault("value");
            return new(order.At, name, value is null || described is not { Parameters: [var p, ..] } ? value : Shown(p, value), order.Ok);
        }
        if (contract.Orders.FirstOrDefault(o => o.Code == order.Type) is not { } known)
            return new(order.At, order.Type switch
            {
                "reboot" => T("Redémarrer").ToString(),
                Order.Unlink => T("Délier").ToString(),
                _ => order.Type,
            }, null, order.Ok);
        var parts = known.Parameters
            .Where(p => p.Kind is not (ParameterKind.Drawing or ParameterKind.Stations) && order.Data.ContainsKey(p.Code))
            .Select(p => IsSetting(known) ? Shown(p, order.Data[p.Code]) : $"{p.Name} : {Shown(p, order.Data[p.Code])}")
            .ToList();
        return new(order.At, known.Name, parts.Count == 0 ? null : Cut(string.Join(" · ", parts)), order.Ok);
    }

    private static string Cut(string text) => text.Length <= DetailLength ? text : $"{text[..(DetailLength - 1)]}…";
}
