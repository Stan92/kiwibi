using System.Text.RegularExpressions;

namespace Kiwibi.Core.Sensors;

/// <summary>La sortie d'une prise reconnue : où écrire sa commande, et les mots qu'elle comprend.</summary>
/// <param name="Topic">L'adresse de la commande. Deux messages qui parlent de la même sortie ont la même.</param>
public sealed record PlugOutput(string Topic, string On, string Off);

/// <summary>
/// Les prises que Kiwibi sait commander, d'après les formats publiés par Shelly (génération 2 et suivantes) et Tasmota.
/// L'adresse se déduit de ce que la prise envoie elle-même : personne ne la tape, et rien d'autre ne peut y être écrit
/// (jamais « …/rpc », d'où tous les réglages d'un Shelly se changent).
/// </summary>
public static partial class PlugOutputs
{
    /// <summary>La sortie dont parle cette valeur, si elle veut bien dire « en marche » avec les mots de ce modèle.</summary>
    public static PlugOutput? Of(ValueRule value) =>
        value.Use == ValueUse.Running && Find(value.Topic, value.Path) is var (output, says)
        && SensorReading.SameWord(value.On, says.On) && (value.Off is null || SensorReading.SameWord(value.Off, says.Off)) ? output : null;

    /// <summary>L'état de chaque sortie dont parle ce message, par adresse de commande.</summary>
    public static Dictionary<string, bool> Read(string topic, IEnumerable<FoundValue> found)
    {
        var states = new Dictionary<string, bool>();
        foreach (var value in found)
            if (Find(topic, value.Path) is var (output, says))
                if (SensorReading.SameWord(value.Text, says.On)) states[output.Topic] = true;
                else if (SensorReading.SameWord(value.Text, says.Off)) states[output.Topic] = false;
        return states;
    }

    private static (PlugOutput Output, (string On, string Off) Says)? Find(string topic, string path)
    {
        // D'un côté l'adresse du message, qui donne le début de celle de la commande ; de l'autre ce qui nomme la sortie.
        if (ShellyStatus().Match(topic) is { Success: true } status) return path == "output" ? Shelly(status, status) : null;
        if (ShellyEvents().Match(topic) is { Success: true } events) return ShellyPath().Match(path) is { Success: true } inside ? Shelly(events, inside) : null;
        if (TasmotaMessage().Match(topic) is { Success: true } message) return TasmotaPath().Match(path) is { Success: true } named ? Tasmota(message, named) : null;
        return TasmotaPower().Match(topic) is { Success: true } power && path.Length == 0 ? Tasmota(power, power) : null;

        static (PlugOutput, (string, string)) Shelly(Match plug, Match output) =>
            (new PlugOutput($"{plug.Groups["plug"]}/command/{output.Groups["output"]}", "on", "off"), ("true", "false"));
        static (PlugOutput, (string, string)) Tasmota(Match plug, Match output) =>
            (new PlugOutput($"cmnd/{plug.Groups["plug"]}/{output.Groups["output"]}", "ON", "OFF"), ("ON", "OFF"));
    }

    // Le début d'adresse est choisi par la personne : tout, sauf ce que MQTT réserve.
    private const string Plug = @"(?<plug>[^+#$\p{C}][^+#\p{C}]{0,199})";

    [GeneratedRegex(@"\A" + Plug + @"/status/(?<output>switch:[0-9]{1,2})\z")]
    private static partial Regex ShellyStatus();

    [GeneratedRegex(@"\A" + Plug + @"/events/rpc\z")]
    private static partial Regex ShellyEvents();

    [GeneratedRegex(@"\Aparams\.(?<output>switch:[0-9]{1,2})\.output\z")]
    private static partial Regex ShellyPath();

    [GeneratedRegex(@"\A(?:tele/" + Plug + "/STATE|stat/" + Plug + @"/RESULT)\z")]
    private static partial Regex TasmotaMessage();

    [GeneratedRegex(@"\A(?<output>POWER[0-9]{0,2})\z")]
    private static partial Regex TasmotaPath();

    [GeneratedRegex(@"\Astat/" + Plug + @"/(?<output>POWER[0-9]{0,2})\z")]
    private static partial Regex TasmotaPower();
}
