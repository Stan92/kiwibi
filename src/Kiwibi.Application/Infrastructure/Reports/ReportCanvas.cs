using System.Text;
using SkiaSharp;

namespace Kiwibi.Application.Infrastructure.Reports;

/// <summary>Les polices du rapport (Red Hat, licence OFL 1.1 jointe) et ses couleurs, celles du front en clair.</summary>
internal static class ReportStyle
{
    public static readonly SKTypeface Regular = Face("text-400"), Medium = Face("text-500"), Bold = Face("text-700"), Head = Face("display-500"), Title7 = Face("display-700");

    public static readonly SKColor Ink = Hex("2f3640"), Muted = Hex("667080"), Line = Hex("e1e6ec"), Inset = Hex("f7f9fb"), Indigo = Hex("3f51b5"), Deep = Hex("283372"),
        Cyan = Hex("00acc1"), Bright = Hex("00e5ff"), Blue = Hex("1976d2"), BlueTint = Hex("bbdefb"), Alert = Hex("bf360c"), AlertTint = Hex("fbe9e7"),
        Good = Hex("00897b"), GoodTint = Hex("e0f2f1"), GoodCell = Hex("80cbc4"), Lacks = Hex("e65100"), White = SKColors.White;

    private static SKColor Hex(string hex) => SKColor.Parse("#" + hex);

    private static SKTypeface Face(string name)
    {
        using var file = typeof(ReportStyle).Assembly.GetManifestResourceStream(typeof(ReportStyle), $"fonts.{name}.ttf")!;
        return SKTypeface.FromStream(file);
    }
}

/// <summary>Un logo blanc, fait pour un fond sombre, disparaîtrait sur du papier blanc.</summary>
public static class LogoTone
{
    public static bool IsLight(byte[] logo)
    {
        using var image = SKImage.FromEncodedData(logo);
        return image is not null && IsLight(image);
    }

    internal static bool IsLight(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        var (light, seen, all) = (0d, 0d, 0d);
        foreach (var color in bitmap.Pixels)
        {
            (all, seen) = (all + 1, seen + color.Alpha / 255d);
            if (.299 * color.Red + .587 * color.Green + .114 * color.Blue > 200) light += color.Alpha / 255d;
        }
        // Un logo sans transparence a déjà son propre fond.
        return seen < all * .97 && light > seen * .5;
    }
}

/// <summary>De quoi dessiner une page : textes, cadres, traits. Rien ici ne sait ce qu'est une mesure.</summary>
internal sealed class ReportCanvas(SKCanvas canvas)
{
    public SKCanvas Raw => canvas;

    public void Text(string text, float x, float y, SKTypeface face, float size, SKColor color, SKTextAlign align = SKTextAlign.Left)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var runs = Runs(text, face);
        if (align != SKTextAlign.Left) x -= runs.Sum(r => Width(r.Text, r.Face, size)) / (align == SKTextAlign.Center ? 2 : 1);
        foreach (var (part, own) in runs)
        {
            using var font = Font(own, size);
            canvas.DrawText(part, x, y, SKTextAlign.Left, font, paint);
            x += font.MeasureText(part);
        }
    }

    public static float Measure(string text, SKTypeface face, float size) => Runs(text, face).Sum(r => Width(r.Text, r.Face, size));

    /// <summary>Le texte, coupé par « … » s'il ne tient pas dans cette largeur.</summary>
    public static string Fit(string text, SKTypeface face, float size, float width)
    {
        if (Measure(text, face, size) <= width) return text;
        var runes = text.EnumerateRunes().ToList();
        while (runes.Count > 1 && Measure(string.Concat(runes).TrimEnd() + "…", face, size) > width) runes.RemoveAt(runes.Count - 1);
        return string.Concat(runes).TrimEnd() + "…";
    }

    /// <summary>Un paragraphe ; rend la ligne de base qui suit la dernière.</summary>
    public float Paragraph(string text, float x, float y, float width, SKTypeface face, float size, float leading, SKColor color, int most = 9)
    {
        var (row, rows) = ("", 1);
        foreach (var word in text.Split(' '))
        {
            var longer = row.Length == 0 ? word : row + " " + word;
            if (Measure(longer, face, size) <= width) { row = longer; continue; }
            if (rows == most) { Text(Fit(longer + " …", face, size, width), x, y, face, size, color); return y + leading; }
            Text(Fit(row, face, size, width), x, y, face, size, color);
            (row, rows, y) = (word, rows + 1, y + leading);
        }
        Text(Fit(row, face, size, width), x, y, face, size, color);
        return y + leading;
    }

    public void Box(float x, float y, float width, float height, SKColor fill, SKColor? border = null, float radius = 8)
    {
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        canvas.DrawRoundRect(x, y, width, height, radius, radius, paint);
        if (border is not { } edge) return;
        (paint.Color, paint.IsStroke, paint.StrokeWidth) = (edge, true, .8f);
        canvas.DrawRoundRect(x, y, width, height, radius, radius, paint);
    }

    /// <summary>Une carte blanche et son ombre, faite de cadres empilés : elle reste nette à l'impression.</summary>
    public void Card(float x, float y, float width, float height)
    {
        using var paint = new SKPaint { Color = SKColor.Parse("#1f2937").WithAlpha(5), IsAntialias = true };
        for (var i = 9; i > 0; i--) canvas.DrawRoundRect(x - i, y - i + 4, width + 2 * i, height + 2 * i, 14 + i, 14 + i, paint);
        Box(x, y, width, height, ReportStyle.White, radius: 14);
    }

    public void Band(float width, float height, bool slanted)
    {
        using var shader = SKShader.CreateLinearGradient(new(0, 0), new(width, slanted ? height : 0), [ReportStyle.Indigo, ReportStyle.Deep], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, width, height, paint);
    }

    public void Rule(float x, float y, float to, SKColor? color = null, float[]? dashes = null)
    {
        using var effect = dashes is null ? null : SKPathEffect.CreateDash(dashes, 0);
        using var paint = new SKPaint { Color = color ?? ReportStyle.Line, StrokeWidth = dashes is null ? .7f : 1, IsStroke = true, PathEffect = effect };
        canvas.DrawLine(x, y, to, y, paint);
    }

    public void Fill(SKPath path, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawPath(path, paint);
    }

    public void Stroke(SKPath path, SKColor color, float width)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, IsStroke = true, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(path, paint);
    }

    public void Dot(float x, float y, float radius, SKColor color)
    {
        using var paint = new SKPaint { Color = ReportStyle.White, IsAntialias = true };
        canvas.DrawCircle(x, y, radius + 1.4f, paint);
        paint.Color = color;
        canvas.DrawCircle(x, y, radius, paint);
    }

    public void Hatch(float x, float y, float width, float height) => Clip(new SKRect(x, y, x + width, y + height), () =>
    {
        using var paint = new SKPaint { Color = ReportStyle.Lacks.WithAlpha(150), StrokeWidth = .9f, IsStroke = true, IsAntialias = true };
        for (var i = -height; i < width + height; i += 4) canvas.DrawLine(x + i, y + height, x + i + height, y, paint);
    });

    public void Clip(SKRect area, Action draw)
    {
        canvas.Save();
        canvas.ClipRect(area);
        draw();
        canvas.Restore();
    }

    /// <summary>Dessine partout, sauf dans ces zones : une courbe ne doit pas traverser ce qui manque.</summary>
    public void Around(IEnumerable<SKRect> holes, Action draw)
    {
        canvas.Save();
        foreach (var hole in holes) canvas.ClipRect(hole, SKClipOperation.Difference);
        draw();
        canvas.Restore();
    }

    public void Ring(float x, float y, float radius, double share, SKColor color)
    {
        using var paint = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 8, Color = ReportStyle.Line, StrokeCap = SKStrokeCap.Round };
        canvas.DrawCircle(x, y, radius, paint);
        paint.Color = color;
        if (share >= 1) canvas.DrawCircle(x, y, radius, paint);
        // Presque tout n'est pas tout : le petit manque doit se voir.
        else if (share > 0) canvas.DrawArc(new SKRect(x - radius, y - radius, x + radius, y + radius), -90, 360 * (float)Math.Min(share, .94), false, paint);
    }

    public enum Mark { Good, Warning, Unknown }

    public void Badge(float x, float y, Mark mark)
    {
        var color = mark switch { Mark.Good => ReportStyle.Good, Mark.Warning => ReportStyle.Alert, _ => ReportStyle.Lacks };
        using var paint = new SKPaint { Color = color.WithAlpha(34), IsAntialias = true };
        canvas.DrawCircle(x, y, 11, paint);
        if (mark != Mark.Good) { Text(mark == Mark.Warning ? "!" : "?", x, y + 4.4f, ReportStyle.Bold, 12.5f, color, SKTextAlign.Center); return; }
        using var builder = new SKPathBuilder();
        builder.MoveTo(x - 4.2f, y + .4f);
        builder.LineTo(x - 1.2f, y + 3.4f);
        builder.LineTo(x + 4.4f, y - 3.2f);
        using var path = builder.Detach();
        Stroke(path, color, 2);
    }

    /// <summary>Une courbe douce qui ne dépasse jamais ses points : elle n'invente pas de valeur.</summary>
    public static SKPath Smooth(IReadOnlyList<SKPoint> points)
    {
        using var builder = new SKPathBuilder();
        builder.MoveTo(points[0]);
        var (slopes, tangents) = (new float[points.Count - 1], new float[points.Count]);
        for (var i = 0; i < slopes.Length; i++) slopes[i] = (points[i + 1].Y - points[i].Y) / Math.Max(.01f, points[i + 1].X - points[i].X);
        for (var i = 1; i < slopes.Length; i++) tangents[i] = slopes[i - 1] * slopes[i] <= 0 ? 0 : 2 * slopes[i - 1] * slopes[i] / (slopes[i - 1] + slopes[i]);
        for (var i = 0; i < slopes.Length; i++)
        {
            var third = (points[i + 1].X - points[i].X) / 3;
            builder.CubicTo(points[i].X + third, points[i].Y + tangents[i] * third, points[i + 1].X - third, points[i + 1].Y - tangents[i + 1] * third, points[i + 1].X, points[i + 1].Y);
        }
        return builder.Detach();
    }

    // --- La marque

    /// <summary>Le kiwi du logo, en grand et presque effacé.</summary>
    public void Kiwi(float x, float y, float scale)
    {
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(scale);
        canvas.Translate(-32, -27);
        using var paint = new SKPaint { Color = ReportStyle.White.WithAlpha(27), IsAntialias = true, IsStroke = true, StrokeWidth = 1.6f };
        canvas.DrawCircle(32, 27, 24, paint);
        paint.IsStroke = false;
        Seeds(paint);
        canvas.DrawCircle(32, 27, 5.5f, paint);
        canvas.Restore();
    }

    public void Logo(float x, float y, float size)
    {
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(size / 62);
        canvas.Translate(-8, -2);
        using var drop = SKPath.ParseSvgPathData("M32 61C27 53 8 43 8 27A24 24 0 0 1 56 27C56 43 37 53 32 61Z");
        Fill(drop, ReportStyle.White);
        using var paint = new SKPaint { Color = ReportStyle.Indigo, IsAntialias = true };
        Seeds(paint);
        paint.Color = ReportStyle.Cyan;
        canvas.DrawCircle(32, 27, 5.5f, paint);
        canvas.Restore();
    }

    private void Seeds(SKPaint paint)
    {
        foreach (var (x, y, angle) in new[] { (32f, 13f, 90f), (32, 41, 90), (44.1f, 20, -30), (19.9f, 34, -30), (44.1f, 34, 30), (19.9f, 20, 30) })
        {
            canvas.Save();
            canvas.RotateDegrees(angle, x, y);
            canvas.DrawOval(x, y, 4.6f, 2.5f, paint);
            canvas.Restore();
        }
    }

    /// <summary>Le mot « kiwibi », comme shared/wordmark.ts.</summary>
    public void Wordmark(float x, float y, float height, SKColor color, SKColor seed)
    {
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(height / 54);
        using var word = SKPath.ParseSvgPathData("M4 6V50M23 22L5 38M11.5 32.5L24 50M36 22V50M50 22V39.5a9.75 10.5 0 0 0 19.5 0V24M69.5 39.5a9.75 10.5 0 0 0 19.5 0V22M102 22V50M117 6V50M145 36a14 14 0 1 1 -28 0a14 14 0 1 1 28 0M158 22V50");
        Stroke(word, color, 5.4f);
        using var paint = new SKPaint { Color = seed, IsAntialias = true };
        foreach (var (at, angle) in new[] { (36f, -125f), (102, -90), (158, -55) })
        {
            canvas.Save();
            canvas.RotateDegrees(angle, at, 9.5f);
            canvas.DrawOval(at, 9.5f, 4.9f, 3, paint);
            canvas.Restore();
        }
        canvas.Restore();
    }

    // --- Les caractères que nos polices n'ont pas

    private static SKFont Font(SKTypeface face, float size) => new(face, size) { Subpixel = true, Hinting = SKFontHinting.None };

    private static float Width(string text, SKTypeface face, float size)
    {
        using var font = Font(face, size);
        return font.MeasureText(text);
    }

    /// <summary>
    /// Un nom peut contenir du grec ou un dessin, absents de nos polices : ce morceau prend une police du serveur s'il
    /// en a une qui convient, et disparaît sinon. Un carré vide ne dirait rien.
    /// </summary>
    private static List<(string Text, SKTypeface Face)> Runs(string text, SKTypeface face)
    {
        // L'espace fine des milliers n'est pas dans nos polices.
        text = text.Replace('\u202f', '\u00a0');
        using var font = new SKFont(face);
        if (font.ContainsGlyphs(text)) return [(text, face)];
        var runs = new List<(StringBuilder Text, SKTypeface Face)>();
        foreach (var rune in text.EnumerateRunes())
        {
            var own = font.ContainsGlyph(rune.Value) ? face : SKFontManager.Default.MatchCharacter(rune.Value);
            if (own is null) continue;
            if (runs.Count == 0 || runs[^1].Face != own) runs.Add((new StringBuilder(), own));
            runs[^1].Text.Append(rune.ToString());
        }
        return runs.ConvertAll(r => (r.Text.ToString(), r.Face));
    }
}
