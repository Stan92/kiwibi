using System.Text.RegularExpressions;

namespace Kiwibi.Core.Catalog;

/// <summary>
/// Un dessin : ses traits, séparés par un point, dans l'ordre où ils ont été tracés. Un trait est le chiffre de sa
/// couleur (0 à 5) suivi de ses points, x puis y sur deux chiffres hexadécimaux chacun, dans un carré gradué de 0 à 255.
/// C'est bien plus court qu'une image, et la carte peut rejouer le tracé.
/// </summary>
public static partial class Drawing
{
    public const int MaxStrokes = 80;
    public const int MaxPoints = 600;
    /// <summary>Quatre caractères par point, une couleur par trait, et les séparateurs.</summary>
    private const int MaxLength = MaxPoints * 4 + MaxStrokes * 2 - 1;

    public static bool IsValid(string value)
    {
        if (value.Length > MaxLength || !Shape().IsMatch(value)) return false;
        var strokes = value.Count(c => c == '.') + 1;
        return strokes <= MaxStrokes && (value.Length - (2 * strokes - 1)) / 4 <= MaxPoints;
    }

    [GeneratedRegex(@"\A[0-5]([0-9a-f]{4})+(\.[0-5]([0-9a-f]{4})+)*\z", RegexOptions.NonBacktracking)]
    private static partial Regex Shape();
}
