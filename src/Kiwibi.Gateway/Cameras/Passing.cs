using Kiwibi.Core.Cameras;
using SkiaSharp;

namespace Kiwibi.Gateway.Cameras;

/// <summary>Retient les images des dernières secondes, en mémoire seulement, et rend la meilleure d'un passage.</summary>
public sealed class Passing(TimeProvider clock)
{
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(250);

    private sealed record Shot(byte[] Jpeg, Glance Glance);

    private readonly Lock _lock = new();
    private readonly Queue<Shot> _shots = new();
    private readonly Backdrop _backdrop = new();
    private readonly long _start = clock.GetTimestamp();

    private TimeSpan Now => clock.GetElapsedTime(_start);

    public void Add(byte[] jpeg)
    {
        var (now, small) = (Now, Shrink(jpeg));
        lock (_lock)
        {
            // Comparée avant d'être apprise : elle ne doit pas se cacher elle-même.
            var (share, place) = small is { } s ? _backdrop.Compare(s.Gray, s.Width) : (0, 0.5);
            if (small is { } known) _backdrop.Learn(known.Gray, now);
            _shots.Enqueue(new Shot(jpeg, new Glance(now, share, place, jpeg.Length)));
            while (now - _shots.Peek().Glance.At > BestShot.Before + BestShot.Longest) _shots.Dequeue();
        }
    }

    /// <summary>La meilleure image autour de maintenant : en une demi-seconde si la personne est déjà passée au plus près, quatre au plus.</summary>
    public async Task<byte[]?> BestAsync(CancellationToken stop)
    {
        var seen = Now;
        while (true)
        {
            Shot[] shots;
            lock (_lock) shots = [.. _shots.Where(s => s.Glance.At >= seen - BestShot.Before)];
            Glance[] glances = [.. shots.Select(s => s.Glance)];
            if (BestShot.IsOver(glances, seen, Now))
                // Rien à comparer (décor inconnu, lumière qui vient de changer) : l'image du signalement, comme avant.
                return BestShot.Choose(glances) is >= 0 and var best ? shots[best].Jpeg : shots.MinBy(s => (s.Glance.At - seen).Duration())?.Jpeg;
            await Task.Delay(Look, clock, stop);
        }
    }

    /// <summary>L'image en gris, huit fois plus petite : le format JPEG le permet sans tout décoder. Null si elle est illisible.</summary>
    private static (byte[] Gray, int Width)? Shrink(byte[] jpeg)
    {
        using var data = SKData.CreateCopy(jpeg);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;
        var size = codec.GetScaledDimensions(1 / 8f);
        using var small = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        if (codec.GetPixels(small.Info, small.GetPixels()) != SKCodecResult.Success) return null;
        var pixels = small.GetPixelSpan();
        var gray = new byte[size.Width * size.Height];
        for (var i = 0; i < gray.Length; i++) gray[i] = (byte)((pixels[4 * i] + 2 * pixels[4 * i + 1] + pixels[4 * i + 2]) / 4);
        return (gray, size.Width);
    }
}
