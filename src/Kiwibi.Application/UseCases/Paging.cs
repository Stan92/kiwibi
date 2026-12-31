using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application;

/// <summary>Une période : à partir de <paramref name="From"/>, et avant <paramref name="To"/>. Sans borne, rien n'est écarté.</summary>
public readonly record struct Period(DateTimeOffset? From, DateTimeOffset? To);

/// <summary>Une page d'une liste. <c>Number</c> commence à 1, <c>Total</c> compte toutes les pages.</summary>
public sealed record Page<T>(List<T> Items, int Total, int Number, int Size);

public static class Paging
{
    public const int Size = 10;
    /// <summary>À donner avec tout motif de <see cref="Containing"/> : sans lui, EF Core n'en prévoit aucun.</summary>
    public const string Escape = @"\";

    /// <summary>La page demandée, ou la dernière si la liste a raccourci entre-temps.</summary>
    public static async Task<Page<T>> ToPageAsync<T>(this IQueryable<T> rows, int total, int number, CancellationToken stop, int size = Size)
    {
        number = Existing(number, total, size);
        return new Page<T>(await rows.Skip((number - 1) * size).Take(size).ToListAsync(stop), total, number, size);
    }

    public static Page<T> ToPage<T>(this List<T> rows, int number)
    {
        number = Existing(number, rows.Count, Size);
        return new Page<T>([.. rows.Skip((number - 1) * Size).Take(Size)], rows.Count, number, Size);
    }

    /// <summary>Le motif SQL « contient ce texte » : les signes % et _ saisis sont cherchés tels quels.</summary>
    public static string? Containing(string? text) => Literal(text) is { } literal ? $"%{literal}%" : null;

    /// <summary>Le motif SQL « commence par ce texte », avec la même protection.</summary>
    public static string? StartingWith(string? text) => Literal(text) is { } literal ? $"{literal}%" : null;

    private static string? Literal(string? text)
    {
        text = text?.Trim().Replace("\0", "");
        if (string.IsNullOrEmpty(text)) return null;
        return text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
    }

    private static int Existing(int number, int total, int size) => Math.Clamp(number, 1, Math.Max(1, (total + size - 1) / size));
}
