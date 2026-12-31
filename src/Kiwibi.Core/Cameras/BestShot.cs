namespace Kiwibi.Core.Cameras;

/// <summary>Une image du passage : quand, ce qui y a changé par rapport au décor, et son poids en octets.</summary>
/// <param name="Share">La part de l'image qui diffère du décor, de 0 à 1.</param>
/// <param name="Place">Le milieu de ce qui a changé, de 0 (à gauche) à 1 (à droite).</param>
public readonly record struct Glance(TimeSpan At, double Share, double Place, int Bytes);

/// <summary>
/// Choisit, parmi les images d'un passage, celle où l'on voit le mieux la personne. La caméra la signale parfois quand
/// elle est déjà passée au plus près, parfois quand elle est encore au fond : il faut regarder un peu avant, et attendre
/// tant qu'elle approche.
/// </summary>
public static class BestShot
{
    /// <summary>Ce que l'on reprend avant le signalement, et ce que l'on attend au plus après lui.</summary>
    public static readonly TimeSpan Before = TimeSpan.FromSeconds(1.5), Longest = TimeSpan.FromSeconds(4);
    /// <summary>Rien de mieux depuis ce temps : la personne s'éloigne ou ne bouge plus.</summary>
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(1);

    /// <summary>En dessous, il n'y a personne ; au-dessus, c'est la lumière qui a changé, pas quelqu'un qui passe.</summary>
    private const double Least = 0.01, Most = 0.75;
    /// <summary>Plus près, on ne voit plus qu'une partie de la personne : ce n'est pas mieux.</summary>
    private const double Enough = 0.4;
    /// <summary>Des images qui se valent, à ce rapport près : la plus lourde l'emporte, une image floue se comprime mieux.</summary>
    private const double Alike = 0.9;

    /// <summary>Ce que vaut une image : la personne y est grande, et pas coupée par un bord. 0 : on ne sait rien en dire.</summary>
    public static double Score(Glance glance) =>
        glance.Share is < Least or > Most ? 0 : Math.Min(glance.Share, Enough) * (1 - Math.Abs(glance.Place - 0.5));

    /// <summary>La place de la meilleure image, ou -1 si aucune ne montre quelque chose.</summary>
    public static int Choose(IReadOnlyList<Glance> glances)
    {
        var best = glances.Select(Score).DefaultIfEmpty(0).Max();
        if (best <= 0) return -1;
        return Enumerable.Range(0, glances.Count).Where(i => Score(glances[i]) >= best * Alike).MaxBy(i => glances[i].Bytes);
    }

    /// <summary>Vrai s'il ne sert plus d'attendre. <paramref name="seen"/> : l'heure du signalement.</summary>
    public static bool IsOver(IReadOnlyList<Glance> glances, TimeSpan seen, TimeSpan now)
    {
        if (now - seen >= Longest) return true;
        if (glances.Count == 0) return false;
        var peak = glances.MaxBy(Score);
        return Score(peak) > 0 && now - peak.At >= Settled && now - seen >= Settled / 2;
    }
}

/// <summary>
/// Le décor, tel qu'il est d'habitude : pour chaque point, la valeur du milieu sur la dernière minute. Quelqu'un qui
/// passe ne le change pas ; un meuble déplacé en fait partie au bout d'une demi-minute.
/// </summary>
public sealed class Backdrop
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2);
    private const int Kept = 30, Needed = 5;
    /// <summary>L'écart à partir duquel un point a changé, sur 255. En dessous : le bruit de la caméra.</summary>
    private const int Changed = 25;

    private readonly Queue<byte[]> _samples = new();
    private TimeSpan? _last;
    private byte[]? _usual;

    public void Learn(byte[] gray, TimeSpan at)
    {
        if (_last is { } last && at - last < Between) return;
        // La caméra a changé de format : tout est à réapprendre.
        if (_samples.TryPeek(out var known) && known.Length != gray.Length) _samples.Clear();
        _last = at;
        _samples.Enqueue(gray);
        if (_samples.Count > Kept) _samples.Dequeue();
        _usual = _samples.Count < Needed ? null : Middle([.. _samples]);
    }

    /// <summary>La part de l'image qui a changé et sa place ; (0, 0,5) tant que le décor n'est pas connu.</summary>
    public (double Share, double Place) Compare(byte[] gray, int width)
    {
        if (_usual is not { } usual || usual.Length != gray.Length) return (0, 0.5);
        var (count, columns) = (0, 0L);
        for (var i = 0; i < gray.Length; i++)
        {
            if (Math.Abs(gray[i] - usual[i]) <= Changed) continue;
            count++;
            columns += i % width;
        }
        return count == 0 ? (0, 0.5) : ((double)count / gray.Length, (columns + count / 2.0) / count / width);
    }

    private static byte[] Middle(byte[][] samples)
    {
        var (usual, column) = (new byte[samples[0].Length], new byte[samples.Length]);
        for (var i = 0; i < usual.Length; i++)
        {
            for (var s = 0; s < samples.Length; s++) column[s] = samples[s][i];
            Array.Sort(column);
            usual[i] = column[column.Length / 2];
        }
        return usual;
    }
}
