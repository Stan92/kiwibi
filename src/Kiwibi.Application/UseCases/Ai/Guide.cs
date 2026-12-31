using System.ComponentModel;
using System.Text.RegularExpressions;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Languages;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <param name="Name">Le nom de la page dans le wiki.</param>
/// <param name="Parts">Ses titres : ils disent ce qu'on y trouve.</param>
public sealed record GuidePage(string Name, string Title, string[] Parts, string Text);

/// <summary>Le guide fonctionnel du wiki, livré avec Kiwibi : l'assistant lit celui de sa version.</summary>
public static partial class Guide
{
    private static readonly Dictionary<string, List<GuidePage>> Pages = Load();

    /// <summary>Les pages dans cette langue, par ordre alphabétique.</summary>
    public static IReadOnlyList<GuidePage> In(string? language) => Pages[Language.Known(language) == Language.English ? "en" : "fr"];

    public static GuidePage? Find(string? name, string? language) =>
        In(language).FirstOrDefault(p => p.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, List<GuidePage>> Load()
    {
        var assembly = typeof(Guide).Assembly;
        return assembly.GetManifestResourceNames().Select(name => (Resource: name, Path: name.Split('/'))).Where(n => n.Path is ["Guide", _, _])
            .OrderBy(n => n.Resource, StringComparer.Ordinal).GroupBy(n => n.Path[1]).ToDictionary(g => g.Key, g => g.Select(n =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(n.Resource)!);
                var text = reader.ReadToEnd().ReplaceLineEndings("\n");
                return new GuidePage(n.Path[2], TitleLine().Match(text).Groups[1].Value, [.. PartLine().Matches(text).Select(m => m.Groups[1].Value)], text);
            }).ToList());
    }

    [GeneratedRegex("^# (.+)$", RegexOptions.Multiline)]
    private static partial Regex TitleLine();

    [GeneratedRegex("^## (.+)$", RegexOptions.Multiline)]
    private static partial Regex PartLine();
}

public sealed partial class ReadingTools
{
    /// <summary>La liste des pages est dans la description : l'assistant choisit la bonne du premier coup.</summary>
    private AIFunction GuideTool() => AIFunctionFactory.Create(ReadGuide, new AIFunctionFactoryOptions
    {
        Name = "read_guide", SerializerOptions = Json,
        Description = "Une page du guide de Kiwibi : comment faire, étape par étape, et à quoi sert chaque écran. Les pages, avec ce qu'on y trouve :\n"
            + string.Join('\n', Guide.In(Language.Current).Select(p => $"- {p.Name} : {p.Title}{(p.Parts.Length == 0 ? "" : $" ({string.Join(" ; ", p.Parts)})")}")),
    });

    private object ReadGuide([Description("Le nom de la page, recopié de la liste.")] string page)
    {
        if (Guide.Find(page, Language.Current) is not { } found) return new { error = "Cette page n'existe pas : recopie un nom de la liste." };
        Sources.Add(new AiSource(AiSourceKind.Guide, found.Title, Page: found.Name));
        return new { found.Title, found.Text };
    }
}
