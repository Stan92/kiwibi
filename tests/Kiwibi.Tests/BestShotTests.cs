using Kiwibi.Core.Cameras;
using Kiwibi.Gateway.Cameras;
using SkiaSharp;

namespace Kiwibi.Tests;

public class BestShotTests
{
    /// <summary>Un passage mesuré devant une vraie caméra, une image par demi-seconde : part changée et place, sur 100.</summary>
    private static Glance[] Passage(double from, params (double Share, double Place)[] steps) =>
        [.. steps.Select((s, i) => new Glance(TimeSpan.FromSeconds(from + i * 0.5), s.Share / 100, s.Place / 100, 50_000))];

    /// <summary>Joue le passage comme la passerelle : l'heure de l'envoi, et celle de la photo.</summary>
    private static (double Sent, double Photo) Play(Glance[] all, double seen)
    {
        for (var now = seen; ; now += 0.25)
        {
            var (at, until) = (TimeSpan.FromSeconds(seen), TimeSpan.FromSeconds(now));
            Glance[] known = [.. all.Where(g => g.At <= until && g.At >= at - BestShot.Before)];
            if (BestShot.IsOver(known, at, until)) return (now, BestShot.Choose(known) is >= 0 and var i ? known[i].At.TotalSeconds : -1);
        }
    }

    [Fact]
    public void Venue_de_pres_la_personne_est_reprise_avant_le_signalement()
    {
        var (sent, photo) = Play(Passage(7.5, (2.7, 2), (19.6, 10), (25.6, 23), (25, 37), (19, 47), (14.2, 50), (8.1, 59), (8.3, 66), (6.4, 69)), 9.5);
        Assert.Equal(9, photo);
        Assert.InRange(sent, 9.5, 10.5);        // presque sans attendre
    }

    [Fact]
    public void Venue_de_loin_on_attend_qu_elle_approche()
    {
        var (sent, photo) = Play(Passage(25.5, (1.2, 94), (1.2, 92), (1.2, 91), (1.9, 87), (3.4, 82), (4.9, 73), (6.4, 70), (9.1, 66), (11.8, 63), (12.8, 61), (19.4, 51), (25.1, 43), (30.1, 29), (36.6, 24)), 27);
        Assert.Equal(31, photo);                // 25 % de l'image, contre 2 % au signalement
        Assert.Equal(31, sent);                 // quatre secondes, jamais plus
    }

    [Fact]
    public void Entre_deux_images_qui_se_valent_la_plus_nette_l_emporte()
    {
        Glance At(double t, double share, int bytes) => new(TimeSpan.FromSeconds(t), share, 0.5, bytes);
        Assert.Equal(1, BestShot.Choose([At(0, .25, 40_000), At(.25, .24, 52_000), At(.5, .10, 90_000)]));
    }

    [Fact]
    public void Une_lumiere_qui_s_allume_ou_un_decor_vide_ne_disent_rien()
    {
        Glance At(double t, double share) => new(TimeSpan.FromSeconds(t), share, 0.5, 40_000);
        Assert.Equal(-1, BestShot.Choose([At(0, 0), At(.25, .95), At(.5, .004)]));
        Assert.Equal(-1, BestShot.Choose([]));
        Assert.False(BestShot.IsOver([At(0, .95)], TimeSpan.Zero, TimeSpan.FromSeconds(3)));
        Assert.True(BestShot.IsOver([], TimeSpan.Zero, BestShot.Longest));
    }

    [Fact]
    public void Le_decor_s_apprend_et_oublie_qui_ne_fait_que_passer()
    {
        var backdrop = new Backdrop();
        byte[] empty = [.. Enumerable.Repeat((byte)80, 100)], someone = [.. empty.Select((v, i) => i % 10 >= 8 ? (byte)200 : v)];
        Assert.Equal((0, 0.5), backdrop.Compare(someone, 10));      // pas encore connu
        for (var i = 0; i < 10; i++) backdrop.Learn(i == 6 ? someone : empty, TimeSpan.FromSeconds(2 * i));
        var (share, place) = backdrop.Compare(someone, 10);
        Assert.Equal(0.2, share, 3);
        Assert.Equal(0.9, place, 3);
        Assert.Equal((0, 0.5), backdrop.Compare(empty, 10));
        Assert.Equal((0, 0.5), backdrop.Compare(new byte[50], 10)); // autre format
    }

    /// <summary>Une horloge que l'essai fait avancer, et dont les attentes rendent la main aussitôt.</summary>
    private sealed class Clock(Action<Clock> passes) : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long GetTimestamp() => Milliseconds;
        public override long TimestampFrequency => 1000;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Milliseconds += (long)dueTime.TotalMilliseconds;
            passes(this);
            return System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private static byte[] Picture(int left, int width)
    {
        using var bitmap = new SKBitmap(896, 512);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(90, 90, 90));
            canvas.DrawRect(left, 100, width, 400, new SKPaint { Color = new SKColor(220, 200, 180) });
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    [Fact]
    public async Task De_vraies_images_JPEG_donnent_la_photo_ou_la_personne_est_la_plus_grande()
    {
        byte[][] coming = [.. Enumerable.Range(1, 12).Select(i => Picture(800 - 40 * i, 20 * i))];
        Passing? passing = null;
        var next = 0;
        var clock = new Clock(_ => passing!.Add(coming[Math.Min(next++, coming.Length - 1)]));
        passing = new Passing(clock);
        Assert.Null(await new Passing(new Clock(_ => { })).BestAsync(default));     // pas de vidéo du tout
        for (var i = 0; i < 60; i++)
        {
            passing.Add(Picture(0, 0));
            clock.Milliseconds += 250;
        }
        var photo = await passing.BestAsync(default);
        Assert.InRange(Array.IndexOf(coming, photo), 9, 11);
        passing.Add([1, 2, 3]);                 // une image abîmée n'arrête rien
    }
}
