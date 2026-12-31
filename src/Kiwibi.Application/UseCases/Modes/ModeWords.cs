using System.Text.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Modes;

namespace Kiwibi.Application.Modes;

/// <summary>Le mode écrit là où un scénario garde l'état qu'il attend : « away ».</summary>
internal static class ModeWords
{
    public static string Write(HouseMode mode) => JsonNamingPolicy.CamelCase.ConvertName(mode.ToString());

    public static HouseMode? Read(string? text) => Array.Find(Enum.GetValues<HouseMode>(), m => Write(m) == text) is var mode && Write(mode) == text ? mode : null;

    /// <summary>Vrai si un scénario suit le mode de la maison, en dépend ou le change.</summary>
    public static bool Uses(AlertKind kind, HouseMode[] modes, IEnumerable<ScenarioStep?> steps) =>
        kind == AlertKind.Mode || modes.Length > 0 || steps.Any(s => s?.Mode is not null);
}
