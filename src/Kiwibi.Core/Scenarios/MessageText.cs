using System.Text.RegularExpressions;

namespace Kiwibi.Core.Scenarios;

/// <summary>
/// Le message qu'un scénario envoie à des personnes. Il peut contenir {appareil}, {heure} et {valeur}, remplacés au
/// départ ; {device}, {time} et {value} disent la même chose à qui écrit en anglais.
/// </summary>
public static partial class MessageText
{
    public const int MaxLength = 200;

    /// <summary>Le texte à garder, ou pourquoi il est refusé.</summary>
    /// <param name="measured">Le scénario suit une mesure : lui seul a une valeur à dire.</param>
    public static (string? Value, Text? Error) Read(string? text, bool measured)
    {
        var clean = text?.Trim().ReplaceLineEndings(" ");
        if (clean is not { Length: > 0 and <= MaxLength }) return (null, T($"Écrivez un message de 1 à {MaxLength} caractères."));
        if (!measured && Marks().Matches(clean).Any(m => m.Value is "{valeur}" or "{value}"))
            return (null, T("La valeur ne peut être ajoutée au message que si le scénario suit une mesure."));
        return (clean, null);
    }

    /// <summary>Le message d'un départ. Chaque valeur s'écrit à la façon de la langue de qui le reçoit.</summary>
    public static Text Fill(string text, string device, object time, object? value)
    {
        var (parts, last) = (new List<Text>(), 0);
        foreach (Match mark in Marks().Matches(text))
        {
            if (mark.Index > last) parts.Add(Text.Ready(text[last..mark.Index]));
            parts.Add(mark.Value switch
            {
                "{appareil}" or "{device}" => Text.Ready(device),
                "{heure}" or "{time}" => Text.Of(time),
                _ => value is null ? Text.Ready("?") : Text.Of(value),
            });
            last = mark.Index + mark.Length;
        }
        if (last < text.Length) parts.Add(Text.Ready(text[last..]));
        return Text.Join("", [.. parts]);
    }

    [GeneratedRegex(@"\{(appareil|device|heure|time|valeur|value)\}")]
    private static partial Regex Marks();
}
