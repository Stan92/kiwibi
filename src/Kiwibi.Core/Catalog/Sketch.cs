using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kiwibi.Core.Catalog;

/// <param name="Kind">« line » : des segments ; « curve » : une courbe qui passe par les points ; « ellipse » : deux coins opposés.</param>
/// <param name="Ink">Le numéro de l'encre, de 0 à 5.</param>
/// <param name="Points">« 20,30 40,50 » : x puis y, de 0 à 255.</param>
public sealed record SketchShape(string? Kind, int Ink, string? Points);

/// <summary>Un dessin décrit par quelques formes, plus simple à composer pour une IA que des traits tout faits.</summary>
public sealed partial record Sketch(SketchShape[]? Shapes, string? Caption)
{
    public const int MaxCaption = 60;
    private const int CurveSteps = 6;

    /// <summary>
    /// Les traits que la carte sait afficher (voir <see cref="Drawing"/>). Une forme illisible est ignorée, et ce qui
    /// dépasse les limites de la carte est laissé de côté : un dessin incomplet se retouche, un refus se paie pour rien.
    /// Null s'il ne reste rien.
    /// </summary>
    public string? ToDrawing()
    {
        var drawing = new StringBuilder();
        var (strokes, left) = (0, Drawing.MaxPoints);
        foreach (var shape in Shapes ?? [])
        {
            if (strokes == Drawing.MaxStrokes) break;
            if (shape is not { Ink: >= 0 and <= 5, Points: { } text }) continue;
            var points = Trace(shape.Kind, Read(text));
            if (points.Count == 0 || points.Count > left) continue;
            if (strokes++ > 0) drawing.Append('.');
            drawing.Append(shape.Ink);
            foreach (var (x, y) in points) drawing.Append(CultureInfo.InvariantCulture, $"{x:x2}{y:x2}");
            left -= points.Count;
        }
        return strokes == 0 ? null : drawing.ToString();
    }

    /// <summary>Un dessin déjà fait, rendu à l'IA pour qu'elle le retouche. Les courbes y sont devenues des segments.</summary>
    public static Sketch Of(string drawing) => new(
        [.. drawing.Split('.').Select(stroke => new SketchShape("line", stroke[0] - '0', string.Join(' ',
            Enumerable.Range(0, (stroke.Length - 1) / 4).Select(i => $"{Hex(stroke, 1 + i * 4)},{Hex(stroke, 3 + i * 4)}"))))], null);

    private static int Hex(string text, int at) => int.Parse(text.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static List<(double X, double Y)> Read(string text) =>
        [.. Pair().Matches(text).Select(m => (Number(m.Groups[1].Value), Number(m.Groups[2].Value)))];

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static List<(int X, int Y)> Trace(string? kind, List<(double X, double Y)> points)
    {
        var traced = kind switch
        {
            "ellipse" when points.Count == 2 => Ellipse(points[0], points[1]),
            "curve" when points.Count > 2 => Curve(points),
            "line" or "curve" => points,
            _ => [],
        };
        var kept = new List<(int, int)>();
        foreach (var (x, y) in traced)
        {
            var point = (Inside(x), Inside(y));
            if (kept.Count == 0 || kept[^1] != point) kept.Add(point);
        }
        return kept;
    }

    private static int Inside(double value) => (int)Math.Round(Math.Clamp(value, 0, 255));

    /// <summary>Plus elle est grande, plus il lui faut de points pour paraître ronde.</summary>
    private static List<(double X, double Y)> Ellipse((double X, double Y) a, (double X, double Y) b)
    {
        var (rx, ry) = (Math.Abs(b.X - a.X) / 2, Math.Abs(b.Y - a.Y) / 2);
        var (cx, cy) = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var sides = Math.Clamp((int)(Math.Max(rx, ry) / 1.5), 12, 32);
        return [.. Enumerable.Range(0, sides + 1).Select(i => 2 * Math.PI * i / sides).Select(t => (cx + rx * Math.Cos(t), cy + ry * Math.Sin(t)))];
    }

    /// <summary>Une courbe de Catmull-Rom : elle passe par tous les points donnés, sans angle.</summary>
    private static List<(double X, double Y)> Curve(List<(double X, double Y)> points)
    {
        var closed = points[0] == points[^1];
        (double X, double Y) At(int i) => closed
            ? points[((i % (points.Count - 1)) + points.Count - 1) % (points.Count - 1)] : points[Math.Clamp(i, 0, points.Count - 1)];
        var curve = new List<(double, double)> { points[0] };
        for (var i = 0; i < points.Count - 1; i++)
        {
            var (a, b, c, d) = (At(i - 1), At(i), At(i + 1), At(i + 2));
            // Deux points proches n'ont pas besoin d'étapes entre eux.
            var steps = Math.Clamp((int)(Math.Max(Math.Abs(c.X - b.X), Math.Abs(c.Y - b.Y)) / 5), 1, CurveSteps);
            for (var step = 1; step <= steps; step++)
            {
                var t = (double)step / steps;
                curve.Add((Between(a.X, b.X, c.X, d.X, t), Between(a.Y, b.Y, c.Y, d.Y, t)));
            }
        }
        return curve;
    }

    private static double Between(double a, double b, double c, double d, double t) =>
        (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t) / 2;

    [GeneratedRegex(@"(-?\d{1,4}(?:\.\d+)?)\s*,\s*(-?\d{1,4}(?:\.\d+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex Pair();
}
