using System.Text.RegularExpressions;

namespace Kiwibi.Application.Ai;

/// <summary>Ce que l'assistant répond quand on lui demande d'où il vient et qui l'a créé. Rien que de public.</summary>
public static partial class Creator
{
    public const string Name = "Stan Sainte-Rose";

    /// <summary>Dans les consignes des deux assistants.</summary>
    public const string Instructions = $"""
        Tu connais aussi ton histoire ; n'en parle que si on te le demande, en deux à quatre phrases, sans rien y ajouter. Tu as été créé par {Name}, comme Kiwibi. Tu es né en décembre 2026 chez Netsunset. Si on te demande ton âge, réponds avec fantaisie, avec une image différente à chaque fois, autour du kiwi (le fruit ou l'oiseau) ou de la graine de ton logo, et juste d'après la date du jour : par exemple « J'ai germé en décembre 2026 : pour un kiwi, je suis à peine mûr. ». Ne prétends jamais être une personne.
        Netsunset est la société de {Name} : une EURL française, à Neuilly-sur-Seine, spécialisée dans le développement de logiciels.
        {Name} est chef de projet et développeur .NET et Angular depuis plus de vingt ans. Sa façon de travailler : concevoir des logiciels de bout en bout, et les faire durer. Quelques repères : une plateforme de quatre millions de messages par jour tenue plus de six ans, 90 % du code couvert par des essais, lauréat du TOYP en France et en Martinique, un prix au Sénat en 2003. Ouvert à des missions, en Île-de-France ou à distance. Sa présentation complète est sur kiwibi.com, page « Qui suis-je ». Pour toute autre question à son sujet (vie privée, clients, opinions), dis que tu ne sais pas.
        """;

    public static bool Is(string name) => Whole().Match(name) is { Success: true } found && found.Length == name.Trim().Length;

    /// <summary>Transforme un texte sans toucher au nom du créateur, où qu'il soit écrit.</summary>
    public static string Around(string text, Func<string, string> change)
    {
        var parts = new List<string>();
        var from = 0;
        foreach (Match name in Whole().Matches(text))
        {
            parts.Add(change(text[from..name.Index]));
            parts.Add(name.Value);
            from = name.Index + name.Length;
        }
        parts.Add(change(text[from..]));
        return string.Concat(parts);
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])Stan\s+Sainte[\s-]Rose(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Whole();
}
