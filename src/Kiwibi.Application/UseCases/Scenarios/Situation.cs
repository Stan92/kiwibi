using System.Globalization;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Scenarios;

/// <summary>Ce qui peut retenir un scénario au moment de partir, dans l'ordre où on le vérifie.</summary>
public enum ScenarioGateKind { Pause, Night, Hours, Day, Device, Mode }

/// <summary>Une de ces vérifications, et sa réponse.</summary>
/// <param name="Condition">Pour <see cref="ScenarioGateKind.Device"/> : ce qui est demandé à l'autre appareil.</param>
/// <param name="Value">La valeur trouvée : « 12.5 », « open ». Null : Kiwibi ne la connaît pas.</param>
public sealed record ScenarioGate(ScenarioGateKind Kind, bool Met, ScenarioCondition? Condition = null, string? Value = null)
{
    /// <summary>La même raison, quelle que soit la valeur trouvée.</summary>
    internal string Key => $"{Kind}|{Condition?.DeviceId}|{Condition?.Signal}|{Condition?.Element}|{Condition?.State}|{Condition?.Comparison}|{Condition?.Threshold?.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>
/// L'état des appareils à un moment donné. C'est lui qui dit si un scénario peut partir, pour de vrai comme pour un
/// essai : les deux ne peuvent pas se contredire.
/// </summary>
internal sealed class Situation(DateTimeOffset now, Dictionary<string, Device> devices, ILookup<string, LatestValue> latest, Dictionary<Guid, HouseMode> modes,
    Dictionary<string, LateReading> late)
{
    /// <summary>Une mesure plus ancienne ne dit plus rien de maintenant.</summary>
    private static readonly TimeSpan MeasureLife = TimeSpan.FromHours(1);

    public static async Task<Situation> ReadAsync(KiwibiDbContext db, IReadOnlyCollection<Scenario> scenarios, DateTimeOffset now, CancellationToken stop)
    {
        var conditions = scenarios.SelectMany(s => s.Conditions).ToList();
        var asked = conditions.Select(c => c.DeviceId).Distinct().ToArray();
        var devices = asked.Length == 0 ? [] : await db.Devices.AsNoTracking().Where(d => asked.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var measured = scenarios.Where(s => s.Kind == AlertKind.Measure).Select(s => s.DeviceId!)
            .Concat(conditions.Where(c => c.Kind == AlertKind.Measure).Select(c => c.DeviceId!)).Distinct().ToArray();
        var sites = scenarios.Where(s => s.Modes.Length > 0).Select(s => s.Site.Id).Distinct().ToArray();
        var modes = sites.Length == 0 ? [] : await db.PlaceModes.AsNoTracking().Where(m => m.Enabled && sites.Contains(m.PlaceId)).ToDictionaryAsync(m => m.PlaceId, m => m.Mode, stop);
        return new(now, devices, (await db.LatestValues.AsNoTracking().Where(l => measured.Contains(l.DeviceId)).ToListAsync(stop)).ToLookup(l => l.DeviceId), modes,
            await db.LateReadings.AsNoTracking().Where(l => measured.Contains(l.DeviceId)).ToDictionaryAsync(l => l.DeviceId, stop));
    }

    /// <summary>Hors ligne ou muette, la dernière valeur d'une carte ne prouve plus rien. De retour, elle envoie d'abord ce qu'elle avait gardé.</summary>
    public List<LatestValue> Fresh(Device device, string signal) =>
        !device.Online ? [] : [.. latest[device.Id].Where(l => Thresholds.Covers(signal, l.Metric) && now - l.At < MeasureLife && !late.GetValueOrDefault(device.Id).IsPast(l.At))];

    /// <summary>L'état d'un élément, ou d'au moins un de sa sorte. Null s'il est hors ligne, injoignable ou à peine redémarré.</summary>
    public static bool? IsIn(Device device, string signal, string? element, string state)
    {
        if (!device.Online || Elements.Split(signal) is not var (kind, code)) return null;
        var states = device.Elements.Where(e => e.Kind == kind && (element is null || e.Id == element))
            .Select(e => Elements.IsIn(e, code, state)).ToList();
        return states.Contains(true) ? true : states.Count == 0 || states.Contains(null) ? null : false;
    }

    /// <summary>La mesure qui a fait partir un scénario. Null s'il n'en suit pas, ou si elle est trop ancienne.</summary>
    public double? ValueOf(Scenario s)
    {
        var values = s.Kind == AlertKind.Measure ? Fresh(s.Device!, s.Signal!).ConvertAll(l => l.Value) : [];
        return values.Count == 0 ? null : s.Comparison == Comparison.Above ? values.Max() : values.Min();
    }

    /// <summary>Le moment : une pause, le mode de la maison, la nuit, les heures, les jours.</summary>
    public IEnumerable<ScenarioGate> Moment(Scenario s)
    {
        var place = s.Site;
        if (place.IsPaused(now)) yield return new(ScenarioGateKind.Pause, false);
        // Le mode trouvé n'est pas gardé : le journal dirait où en était la maison.
        if (s.Modes.Length > 0) yield return new(ScenarioGateKind.Mode, modes.TryGetValue(place.Id, out var mode) && s.Modes.Contains(mode));
        if (s.Window is not { } window) yield break;
        // Tous les jours d'abord : on sait alors si c'est l'heure qui ne va pas, ou le jour.
        var hour = (window with { Days = "1234567" }).Contains(now, s.Zone, place.Position);
        if (window.Night || window.From is not null) yield return new(window.Night ? ScenarioGateKind.Night : ScenarioGateKind.Hours, hour);
        if (window.Days.Length < 7 && hour) yield return new(ScenarioGateKind.Day, window.Contains(now, s.Zone, place.Position));
    }

    /// <summary>
    /// Ce que disent les autres appareils. Ne pas le savoir vaut non : agir sans savoir serait pire. Un appareil disparu
    /// vaut oui : le départ, lui, suspend le scénario et dit pourquoi.
    /// </summary>
    public IEnumerable<ScenarioGate> Conditions(Scenario s) => s.Conditions.Select(c =>
    {
        if (!devices.TryGetValue(c.DeviceId!, out var device)) return new ScenarioGate(ScenarioGateKind.Device, true, c);
        if (c.Kind == AlertKind.State)
            return new(ScenarioGateKind.Device, IsIn(device, c.Signal!, c.Element, c.State!) == true, c, StateOf(device, c));
        var values = Fresh(device, c.Signal!);
        var value = values.Count == 0 ? (double?)null : c.Comparison == Comparison.Above ? values.Max(l => l.Value) : values.Min(l => l.Value);
        return new(ScenarioGateKind.Device, c.Passed(values).Count > 0, c, value?.ToString(CultureInfo.InvariantCulture));
    });

    private static string? StateOf(Device device, ScenarioCondition c) =>
        device.Online && Elements.Split(c.Signal!) is var (kind, code)
        && device.Elements.FirstOrDefault(e => e.Kind == kind && e.Id == c.Element) is { } element && element.Reachable != false
            ? element.State?.GetValueOrDefault(code) : null;
}

internal static class ScenarioValues
{
    /// <summary>La mesure qui fait partir ce scénario, écrite avec son unité et ses décimales.</summary>
    internal static Quantity QuantityOf(this Catalog catalog, Scenario s, double value)
    {
        var signal = s.Signal is null ? null : catalog.For(s.Device!.Contract).Find(s.Signal, SignalKind.Measure);
        return new Quantity(value, signal?.Decimals ?? 1, signal?.Unit);
    }
}
