using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kiwibi.Core.Catalog;

/// <summary>
/// Ce qu'un service d'IA peut savoir d'un appareil : les descriptions de sa carte si un administrateur du compte les a
/// acceptées, et rien de ce qui lui est fermé.
/// </summary>
/// <param name="Accepted">L'empreinte des descriptions acceptées. Un seul mot changé, et l'accord ne vaut plus.</param>
/// <param name="Closed">Ce qui ne sort pas : voir <see cref="DeviceContract.Confidential"/>.</param>
/// <param name="Written">
/// Les textes écrits dans Kiwibi par un administrateur, à la place de ceux de la carte : lus sans autre accord, puisque
/// c'est lui qui les a écrits.
/// </param>
public sealed record AiView(DeviceContract? Contract, string? Accepted, string[] Closed, IReadOnlyDictionary<string, WrittenAbout>? Written = null)
{
    private bool IsAccepted => Accepted is not null && Accepted == Contract?.AboutPrint;

    /// <summary>« temperature.outside » est une « temperature ».</summary>
    private static string Base(string signal) => signal.Split('.', 2)[0];

    public string? About(string signal) => AboutOf(Base(signal));
    public string? About(Order order) => AboutOf(DeviceContract.KeyOf(order.Code));

    /// <summary>Le texte de la carte est lu dans la langue de la demande en cours, si elle l'a traduit.</summary>
    private string? AboutOf(string key) =>
        Written?.GetValueOrDefault(key)?.Text ?? (IsAccepted ? Contract!.AboutIn(Language.Current).GetValueOrDefault(key) : null);

    /// <summary>Ce qu'un administrateur peut décrire : chaque mesure, événement et ordre du contrat.</summary>
    public static string[] Describable(DeviceContract? contract) => contract is null ? [] :
        [.. contract.Signals.Select(s => s.Code).Concat(contract.Orders.Select(o => DeviceContract.KeyOf(o.Code)))
            .Concat(contract.About?.Keys.AsEnumerable() ?? []).Distinct()];

    /// <summary>
    /// Les textes à garder après qu'un administrateur a écrit les siens (<paramref name="texts"/> ; vide : celui de la
    /// carte). Chacun note le texte qu'avait la carte, pour dire plus tard qu'elle l'a changé. Null si un texte ne
    /// convient pas.
    /// </summary>
    public static Dictionary<string, WrittenAbout>? Write(DeviceContract? contract, IReadOnlyDictionary<string, string?> texts)
    {
        var known = Describable(contract);
        var written = new Dictionary<string, WrittenAbout>();
        foreach (var (key, given) in texts)
        {
            if (!known.Contains(key) || string.IsNullOrWhiteSpace(given)) continue;
            if (Descriptions.Clean(given) is not { } text) return null;
            // La page montre le texte de la carte dans la langue de la personne : le renvoyer tel quel n'écrit rien.
            var card = contract!.About?.GetValueOrDefault(key);
            if (text != card && text != contract.AboutIn(Language.Current).GetValueOrDefault(key)) written[key] = new WrittenAbout(text, card);
        }
        return written;
    }

    public bool Hides(string? signal) => signal is not null && Closed.Contains(Base(signal));
    public bool Hides(Order order, OrderParameter parameter) => Closed.Contains(DeviceContract.KeyOf(order.Code, parameter.Code));

    /// <summary>Les noms des éléments d'une carte (ses ampoules) : ouverts tant qu'un administrateur ne les ferme pas.</summary>
    public const string ElementNames = "elements#names";

    /// <summary>Leurs états (allumée, luminosité…) : fermés d'office, car ils disent qui est là et quand.</summary>
    public const string ElementStates = "elements#states";

    public bool HidesElementNames => Closed.Contains(ElementNames);
    public bool HidesElementStates => Closed.Contains(ElementStates);

    /// <summary>Tout ce qu'un administrateur peut fermer pour ce contrat.</summary>
    public static string[] Choices(DeviceContract? contract) => [.. Defaults(contract), .. contract?.Kinds is null ? [] : new[] { ElementNames }];

    /// <summary>Ce qui est fermé d'office : ce que la carte marque, et l'état de ses éléments.</summary>
    private static IEnumerable<string> Defaults(DeviceContract? contract) =>
        (contract?.Confidential ?? []).Concat(contract?.Kinds is null ? [] : [ElementStates]);

    /// <summary>
    /// Ce qui est fermé quand une carte change de contrat : ce qu'elle marque pour la première fois l'est d'office, ce
    /// qu'un administrateur a ouvert ou fermé le reste. Sans contrat, rien ne s'ouvre : l'historique est toujours là.
    /// </summary>
    public static string[] Close(DeviceContract? before, DeviceContract? after, string[] closed)
    {
        if (after is null) return closed;
        var known = Choices(before);
        var defaults = Defaults(after).ToHashSet();
        return [.. Choices(after).Where(c => closed.Contains(c) || (defaults.Contains(c) && !known.Contains(c)))];
    }
}

/// <summary>Une description écrite dans Kiwibi.</summary>
/// <param name="Card">Le texte de la carte quand celui-ci a été écrit ; null si elle n'en avait pas.</param>
public sealed record WrittenAbout(string Text, string? Card);

/// <summary>
/// Une description écrite par l'auteur d'une carte : lue par des personnes, et par une IA avec leur accord. Ce premier
/// filtre écarte ce qui n'a rien à y faire ; il ne reconnaît pas une consigne piégée bien écrite.
/// </summary>
public static partial class Descriptions
{
    public const int MaxLength = 120;

    /// <summary>Null si ce texte ne convient pas : la carte marche alors sans lui.</summary>
    public static string? Clean(string? text)
    {
        text = text?.Trim();
        return text is { Length: > 0 and <= MaxLength } && !text.Any(IsHidden) && !Suspect().IsMatch(text) ? text : null;
    }

    /// <summary>Retour à la ligne, caractère invisible ou qui inverse le sens de lecture.</summary>
    private static bool IsHidden(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
        or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate;

    // Balises, accolades, adresses web et de courrier.
    [GeneratedRegex(@"[<>{}\[\]`\\@]|://|www\.|[a-z0-9-]\.[a-z]{2,}", RegexOptions.IgnoreCase)]
    private static partial Regex Suspect();

    internal static string Print(IReadOnlyDictionary<string, string> about) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\n', about.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={a.Value}")))));
}
