using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kiwibi.Core.Ai;

/// <summary>Une personne telle que l'IA la connaît : son pseudonyme, et ce qu'il remplace.</summary>
public sealed record Masked(string Pseudonym, string Name, string? Email);

/// <summary>
/// Les pseudonymes donnés aux IA à la place des noms et des adresses : tirés au hasard, uniques, jamais montrés. Le
/// texte envoyé les porte ; la réponse rendue reprend les noms.
/// </summary>
public static partial class Pseudonyms
{
    /// <summary>Sans les caractères que l'on confond : 0 et O, 1, I et L, 2 et Z, 5 et S, 8 et B.</summary>
    public const string Alphabet = "ACDEFGHJKMNPQRTUVWXY34679";
    public const int Length = 6;

    /// <summary>Un utilisateur d'un compte client.</summary>
    public const char Person = 'P';

    /// <summary>Un collaborateur de l'administration.</summary>
    public const char Collaborator = 'C';

    /// <summary>À la place d'une adresse qui n'est celle d'aucune personne connue.</summary>
    public const string HiddenEmail = "[adresse e-mail]";

    /// <summary>« P-7KQ2MX ».</summary>
    public const int Written = 2 + Length;

    private static readonly JavaScriptEncoder Relaxed = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    public static string New(char prefix) => $"{prefix}-{RandomNumberGenerator.GetString(Alphabet, Length)}";

    /// <summary>
    /// Le texte sans les noms ni les adresses des personnes connues : leur pseudonyme à la place. Les autres adresses
    /// sont masquées.
    /// </summary>
    /// <param name="json">Le texte est du JSON : un nom y est cherché tel qu'il y est écrit.</param>
    /// <param name="words">
    /// Ce qu'une personne a tapé : un mot d'un nom (« Marie » de « Marie Durand ») compte aussi, s'il n'appartient qu'à
    /// une personne et n'est pas dans <paramref name="common"/> (les mots des lieux et des appareils : « Rose » ne doit
    /// pas cacher « la lampe rose »).
    /// </param>
    public static string Hide(string text, IReadOnlyCollection<Masked> people, bool json = false, bool words = false, IReadOnlySet<string>? common = null)
    {
        string Encoded(string value) => json ? JsonEncodedText.Encode(value, Relaxed).Value : value;

        foreach (var person in people.Where(p => p.Email is { Length: > 0 }))
            text = text.Replace(Encoded(person.Email!), person.Pseudonym, StringComparison.OrdinalIgnoreCase);
        text = EmailPattern().Replace(text, HiddenEmail);

        // Les noms complets d'abord, du plus long au plus court : « Marie Durand » avant « Marie ».
        var names = people.Where(p => p.Name.Trim().Length >= 2).Select(p => (Text: p.Name.Trim(), p.Pseudonym)).ToList();
        var parts = !words ? [] : people
            .SelectMany(p => WordsOf(p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Select(w => (Text: w, p.Pseudonym)))
            .Where(w => common?.Contains(w.Text) != true)
            .GroupBy(w => w.Text, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(w => w.Pseudonym).Distinct().Count() == 1)
            .Select(g => g.First());
        foreach (var (name, pseudonym) in names.Concat(parts).OrderByDescending(n => n.Text.Length))
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(Encoded(name))}(?![\p{{L}}\p{{N}}])", pseudonym,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    /// <summary>Les mots d'un nom qui peuvent désigner seuls une personne : trois lettres au moins.</summary>
    public static IEnumerable<string> WordsOf(string name) =>
        name.Split([' ', '-', '\'', '’', '_', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 3);

    /// <summary>Les pseudonymes écrits dans le texte, même mal recopiés (casse, espaces, tiret, crochets), sous leur forme exacte.</summary>
    public static IReadOnlyCollection<string> Find(string text) =>
        [.. Matches(text).Select(m => m.Pseudonym).Distinct()];

    /// <summary>Le texte avec les noms à la place des pseudonymes connus. Les autres restent tels quels.</summary>
    public static string Reveal(string text, IReadOnlyDictionary<string, string> names)
    {
        var found = Matches(text).Where(m => names.ContainsKey(m.Pseudonym)).ToList();
        for (var i = found.Count - 1; i >= 0; i--)
            text = string.Concat(text.AsSpan(0, found[i].Index), names[found[i].Pseudonym], text.AsSpan(found[i].Index + found[i].Length));
        return text;
    }

    /// <summary>
    /// La part du texte qui peut partir tout de suite : la fin qui pourrait être le début d'un pseudonyme attend le
    /// morceau suivant.
    /// </summary>
    public static int Ready(string text)
    {
        for (var i = Math.Max(0, text.Length - Written - 6); i < text.Length; i++)
            if ((i == 0 || !char.IsLetterOrDigit(text[i - 1])) && Beginning().IsMatch(text.AsSpan(i)))
                return i;
        return text.Length;
    }

    private static IEnumerable<(int Index, int Length, string Pseudonym)> Matches(string text)
    {
        foreach (Match match in Tolerant().Matches(text))
        {
            var code = match.Groups["code"].Value;
            // Collé à sa lettre, il doit être en capitales : sinon « Pendant » serait « P-ENDANT ».
            if (match.Groups["gap"].Length == 0 && code != code.ToUpperInvariant()) continue;
            if (code.ToUpperInvariant().Any(c => !Alphabet.Contains(c))) continue;
            yield return (match.Index, match.Length, $"{char.ToUpperInvariant(match.Groups["prefix"].Value[0])}-{code.ToUpperInvariant()}");
        }
    }

    [GeneratedRegex(@"\[?(?<![\p{L}\p{N}])(?<prefix>[PC])(?<gap>\s*[-‐‑–]?\s*)(?<code>[A-Z0-9]{6})(?![\p{L}\p{N}])\]?", RegexOptions.IgnoreCase)]
    private static partial Regex Tolerant();

    [GeneratedRegex(@"^\[?([PC](\s*[-‐‑–]?\s*[A-Z0-9]{0,6})?\]?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Beginning();

    [GeneratedRegex(@"[^\s@""'<>()\[\],;:]+@[^\s@""'<>()\[\],;:]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();
}
