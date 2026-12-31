namespace Kiwibi.Core.Vision;

/// <summary>
/// Prépare une image pour le modèle YOLOX et lit sa réponse. Le modèle veut un carré de 640 points : l'image y est
/// posée en haut à gauche, sans la déformer, et le reste est gris. Il répond par une liste de propositions de
/// 85 nombres : un rectangle (4), la certitude qu'il contient quelque chose, puis une certitude par sorte d'objet,
/// la personne en premier.
/// </summary>
public static class Yolox
{
    public const int Side = 640;
    public const int InputLength = 3 * Side * Side;
    public const int RowLength = 85;
    private const float Grey = 114;

    /// <summary>La taille de l'image une fois réduite pour tenir dans le carré, proportions gardées.</summary>
    public static (int Width, int Height) Fit(int width, int height)
    {
        var ratio = Math.Min((double)Side / width, (double)Side / height);
        return (Math.Clamp((int)(width * ratio), 1, Side), Math.Clamp((int)(height * ratio), 1, Side));
    }

    /// <summary>
    /// Remplit l'entrée du modèle : trois plans (bleu, vert, rouge) de Side × Side valeurs de 0 à 255.
    /// </summary>
    /// <param name="pixels">L'image déjà réduite, quatre octets par point : bleu, vert, rouge, opacité.</param>
    /// <param name="stride">Le nombre d'octets d'une ligne de l'image.</param>
    public static void Fill(ReadOnlySpan<byte> pixels, int width, int height, int stride, Span<float> input)
    {
        if (width > Side || height > Side || input.Length != InputLength || pixels.Length < (height - 1) * stride + width * 4)
            throw new ArgumentException("L'image ne tient pas dans l'entrée du modèle.");
        input.Fill(Grey);
        for (var y = 0; y < height; y++)
        {
            var line = pixels.Slice(y * stride, width * 4);
            for (var color = 0; color < 3; color++)
            {
                var target = input.Slice(color * Side * Side + y * Side, width);
                for (var x = 0; x < width; x++) target[x] = line[x * 4 + color];
            }
        }
    }

    /// <summary>Le meilleur score « personne » de la réponse, de 0 à 99.</summary>
    public static int PersonScore(ReadOnlySpan<float> rows)
    {
        var best = 0f;
        for (var i = 0; i + RowLength <= rows.Length; i += RowLength) best = Math.Max(best, rows[i + 4] * rows[i + 5]);
        return Math.Clamp((int)MathF.Round(best * 100), 0, 99);
    }
}

/// <summary>
/// Le second avis du serveur sur une photo où l'IA d'une carte voit une personne. Le serveur ne fait que démentir :
/// une carte n'envoie que les photos où elle croit voir quelqu'un.
/// </summary>
public static class SecondOpinion
{
    public const string Person = "person";
    public const string Motion = "motion";
    /// <summary>La donnée de l'événement qui garde le score du serveur.</summary>
    public const string ServerScore = "server_score";

    /// <summary>Note le score du serveur dans les détails, et rend l'événement à garder : sous le seuil, un simple mouvement.</summary>
    public static string Review(IDictionary<string, string> data, int score, int threshold)
    {
        data[ServerScore] = score.ToString();
        return score >= threshold ? Person : Motion;
    }
}
