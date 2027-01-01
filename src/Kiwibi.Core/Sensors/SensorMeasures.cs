using Kiwibi.Core.Catalog;

namespace Kiwibi.Core.Sensors;

/// <summary>Une unité dans laquelle un capteur peut écrire cette mesure, et de quoi passer à celle de Kiwibi.</summary>
public sealed record MeasureUnit(string Unit, double Scale = 1, double Shift = 0);

/// <param name="Units">La première est celle de Kiwibi.</param>
/// <param name="Min">En dehors, le capteur se trompe : la valeur est laissée de côté.</param>
public sealed record SensorMeasure(string Code, Text Name, int Decimals, MeasureUnit[] Units, double? Min = null, double? Max = null);

/// <summary>
/// Les mesures proposées pour un capteur du commerce. Celles du vocabulaire commun en gardent le code ; les autres
/// (puissance, énergie…) sont décrites dans le contrat de l'appareil.
/// </summary>
public static class SensorMeasures
{
    public static readonly IReadOnlyList<SensorMeasure> All =
    [
        new("temperature", T("Température"), 1, [new("°C"), new("°F", 5 / 9d, -160 / 9d), new("K", 1, -273.15)], -60, 150),
        new("humidity", T("Humidité"), 0, [new("%")], 0, 100),
        new("battery", T("Batterie"), 0, [new("%")], 0, 100),
        new("battery_voltage", T("Tension de la batterie"), 2, [new("V"), new("mV", 0.001)], 0, 60),
        new("power", T("Puissance"), 1, [new("W"), new("kW", 1000)]),
        new("energy", T("Énergie"), 2, [new("kWh"), new("Wh", 0.001)]),
        new("voltage", T("Tension"), 1, [new("V"), new("mV", 0.001)]),
        new("current", T("Intensité"), 2, [new("A"), new("mA", 0.001)]),
        new("light", T("Lumière"), 0, [new("lux")], 0),
        new("pressure", T("Pression"), 0, [new("hPa"), new("Pa", 0.01), new("kPa", 10), new("mmHg", 1.333224)], 300, 1200),
        new("co2", T("CO₂"), 0, [new("ppm")], 0, 100_000),
        new("sound", T("Bruit"), 0, [new("dB")], 0, 200),
        new("chip_temperature", T("Température de la puce"), 0, [new("°C"), new("°F", 5 / 9d, -160 / 9d)], -60, 150),
    ];

    public static SensorMeasure? Find(string? code) => All.FirstOrDefault(m => m.Code == code);
}

/// <summary>Un état d'un capteur du commerce, rangé comme celui d'une porte derrière une passerelle.</summary>
/// <param name="Kind">La sorte d'élément.</param>
/// <param name="State">Le code de son état, celui que Kiwibi connaît déjà pour les portes et les détecteurs.</param>
public sealed record SensorState(ValueUse Use, string Kind, string State, Text Name, Text StateName, string? Category, bool Alert = false)
{
    public string On => Use == ValueUse.Opening ? "open" : "on";
    public string Off => Use == ValueUse.Opening ? "closed" : "off";
}

public static class SensorStates
{
    public static readonly IReadOnlyList<SensorState> All =
    [
        new(ValueUse.Opening, "contact", "contact", T("Ouverture"), T("Ouverture"), "contact"),
        new(ValueUse.Presence, "motion", "presence", T("Présence"), T("Présence"), Categories.Motion),
        new(ValueUse.Running, "running", "on", T("Marche"), T("En marche"), "switch"),
        new(ValueUse.Alarm, "alarm", "alarm", T("Alerte"), T("Alerte"), Categories.Sensor, Alert: true),
        new(ValueUse.Text, "text", "text", T("État"), T("État"), Categories.Sensor),
    ];

    public static SensorState Of(ValueUse use) => All.First(s => s.Use == use);
}

/// <summary>D'une règle, le même contrat que celui d'une carte : le reste de Kiwibi n'a rien à apprendre.</summary>
public static class SensorContract
{
    private const string English = "en";
    /// <summary>Le temps laissé à une prise pour annoncer qu'elle a obéi.</summary>
    private const int CommandLifetime = 90;

    /// <param name="commanded">Une prise que l'on a permis de commander.</param>
    public static DeviceContract Of(SensorRule rule, IReadOnlySet<string> common, bool commanded = false)
    {
        var (signals, kinds, texts) = (new List<Signal>(), new List<ElementKind>(), new Dictionary<string, string>());
        foreach (var value in rule.Values.Where(v => v.Use == ValueUse.Measure))
        {
            var code = value.Code!.Split('.', 2)[0];
            if (common.Contains(code) || signals.Any(s => s.Code == code)) continue;
            if (SensorMeasures.Find(value.Measure) is { } known)
            {
                signals.Add(new Signal(code, SignalKind.Measure, known.Name.In(Language.French), known.Units[0].Unit, known.Decimals, known.Min, known.Max, false));
                texts[CatalogNames.OfSignal(code)] = known.Name.In(English);
            }
            else signals.Add(new Signal(code, SignalKind.Measure, value.Name!, value.Unit, value.Decimals, null, null, false));
        }
        foreach (var state in SensorStates.All.Where(s => rule.Values.Any(v => v.Use == s.Use)))
        {
            ParameterChoice[] choices = state.Use == ValueUse.Opening
                ? [new("open", T("Ouverte").In(Language.French)), new("closed", T("Fermée").In(Language.French))] : [];
            texts[TextKeys.OfKind(state.Kind)] = state.Name.In(English);
            if (commanded && state.Use == ValueUse.Running)
            {
                // Le même code que l'état : une alerte ou un scénario qui le suivait continue.
                var (on, name) = (state.State, state.StateName.In(Language.French));
                kinds.Add(new ElementKind(state.Kind, state.Name.In(Language.French), null,
                    [new Order(on, name, CommandLifetime, false, [new OrderParameter("value", name, ParameterKind.Switch, true, null, null, [])])], Category: state.Category));
                texts[CatalogNames.OfOrder(Elements.OrderCode(state.Kind, on))] = state.StateName.In(English);
                continue;
            }
            kinds.Add(new ElementKind(state.Kind, state.Name.In(Language.French), null, [],
            [
                new ElementState(state.State, state.StateName.In(Language.French),
                    state.Use switch { ValueUse.Opening => ParameterKind.Choice, ValueUse.Text => ParameterKind.Text, _ => ParameterKind.Switch }, null, choices, state.Alert),
            ], state.Category));
            texts[TextKeys.OfState(state.Kind, state.State)] = state.StateName.In(English);
            if (choices.Length == 0) continue;
            texts[TextKeys.OfStateChoice(state.Kind, state.State, "open")] = T("Ouverte").In(English);
            texts[TextKeys.OfStateChoice(state.Kind, state.State, "closed")] = T("Fermée").In(English);
        }
        if (rule.Model is null) texts[TextKeys.Name] = T("Capteur du commerce").In(English);
        return new DeviceContract("sensor", rule.Model ?? T("Capteur du commerce").In(Language.French), null, [.. signals], [],
            Kinds: kinds.Count == 0 ? null : [.. kinds], Category: CategoryOf(rule),
            Texts: texts.Count == 0 ? null : new() { [English] = texts });
    }

    /// <summary>Son rôle principal, pour son icône. Un nombre l'emporte : un thermomètre a souvent aussi un état.</summary>
    private static string CategoryOf(SensorRule rule)
    {
        var used = rule.Values.Where(v => v.Use != ValueUse.Ignore).ToList();
        if (used.Any(v => v.Measure is "power" or "energy")) return used.Any(v => v.Use == ValueUse.Running) ? "plug" : "meter";
        if (used.Any(v => v.Use == ValueUse.Measure && v.Measure is not ("battery" or "battery_voltage" or "chip_temperature"))) return Categories.Sensor;
        return used.Where(v => v.IsState).Select(v => SensorStates.Of(v.Use).Category).FirstOrDefault(c => c is not null) ?? Categories.Sensor;
    }
}
