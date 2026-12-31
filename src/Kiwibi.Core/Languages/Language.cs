using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Kiwibi.Core.Languages;

/// <summary>Les langues de Kiwibi. Le français est la langue de base : un texte existe toujours en français.</summary>
public static class Language
{
    public const string French = "fr";
    public const string English = "en";

    public static readonly IReadOnlyList<string> All = [French, English];

    private static readonly AsyncLocal<string?> current = new();

    /// <summary>« fr », « en » ; null pour toute autre valeur.</summary>
    public static string? Known(string? code) => All.FirstOrDefault(l => string.Equals(l, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// La langue de la demande en cours (celle de la page qui l'envoie), sinon le français. Posée par le serveur web ;
    /// les tâches de fond n'y touchent pas et écrivent dans la langue de chaque destinataire (<see cref="Text.In"/>).
    /// </summary>
    [AllowNull]
    public static string Current
    {
        get => current.Value ?? French;
        set => current.Value = Known(value) ?? French;
    }

    /// <summary>Pour les dates et les nombres : français, ou anglais américain.</summary>
    public static CultureInfo Culture(string? language) =>
        CultureInfo.GetCultureInfo(Known(language) == English ? "en-US" : "fr-FR");
}
