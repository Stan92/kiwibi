using System.Collections.Frozen;
using System.Text.Json;

namespace Kiwibi.Core.Languages;

/// <summary>
/// Les traductions, rangées dans Kiwibi.Core (Languages/en.json) : clé = texte français tel qu'écrit dans le code
/// (« {0} » à la place de chaque valeur), valeur = le même texte dans la langue.
/// </summary>
public static class Translations
{
    private static readonly FrozenDictionary<string, FrozenDictionary<string, string>> all = Language.All
        .Where(l => l != Language.French)
        .ToFrozenDictionary(l => l, Load);

    public static string? Find(string language, string french) =>
        all.TryGetValue(language, out var words) && words.TryGetValue(french, out var text) ? text : null;

    /// <summary>Le dictionnaire d'une langue, pour l'essai qui vérifie que rien ne manque.</summary>
    public static IReadOnlyDictionary<string, string> Of(string language) => all[language];

    private static FrozenDictionary<string, string> Load(string language)
    {
        using var stream = typeof(Translations).Assembly.GetManifestResourceStream($"Kiwibi.Core.Languages.{language}.json")
            ?? throw new InvalidOperationException($"Traductions {language} absentes.");
        return (JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? []).ToFrozenDictionary();
    }
}
