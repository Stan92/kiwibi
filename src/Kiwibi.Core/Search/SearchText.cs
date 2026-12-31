using System.Globalization;
using System.Text;

namespace Kiwibi.Core.Search;

/// <summary>
/// La recherche globale, pour ce qui se cherche en mémoire (réglages du catalogue, ampoules, programmations) : la même
/// règle que celle du navigateur. Ce qui est en base est cherché par PostgreSQL (unaccent, pg_trgm).
/// </summary>
public static class SearchText
{
    public const int MinLength = 2;
    public const int MaxLength = 100;
    /// <summary>5 résultats par groupe au plus.</summary>
    public const int PerGroup = 5;

    /// <summary>Sans majuscules ni accents : « electricite » trouve « Électricité ».</summary>
    public static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(c);
        return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>Chaque mot tapé se trouve dans l'un des textes, dans n'importe quel ordre.</summary>
    public static bool Matches(string query, params string?[] texts)
    {
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return false;
        var all = Fold(string.Join(' ', texts.Where(t => t is not null)));
        return words.All(all.Contains);
    }

    /// <summary>Ce qui est tapé, prêt à chercher ; null s'il est trop court.</summary>
    public static string? Clean(string? query)
    {
        query = query?.Replace("\0", "").Trim();
        if (query is null || query.Length < MinLength) return null;
        return query.Length > MaxLength ? query[..MaxLength] : query;
    }
}
