using Kiwibi.Core.Alerts;

namespace Kiwibi.Tests;

public sealed class QuietDigestTests
{
    private static readonly DateTimeOffset Night = new(2026, 12, 25, 1, 0, 0, TimeSpan.Zero);

    private static HeldAlert Held(string device, AlertKind kind, int minute, int? end = null) =>
        new(Guid.CreateVersion7(), device, kind, Night.AddMinutes(minute), end is { } e ? Night.AddMinutes(e) : null);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Un_seul_envoi_retenu_part_seul_deux_partent_en_resume(int held, bool digest) =>
        Assert.Equal(digest, QuietDigest.Needed(held));

    [Fact]
    public void Ce_qui_dure_encore_vient_d_abord_puis_ce_qui_s_est_termine_puis_les_messages()
    {
        var hot = Held("four", AlertKind.Measure, 50);
        var motion = Held("cam", AlertKind.Event, 10, 15);
        var cold = Held("cave", AlertKind.Measure, 5, 40);
        var flood = Held("cave", AlertKind.Event, 30);
        var note = Guid.CreateVersion7();

        var digest = QuietDigest.Of([hot, motion, cold, flood], [note]);

        Assert.Equal([flood, hot], digest.Ongoing.Shown.Select(l => l.Alert));
        Assert.Equal([cold, motion], digest.Past.Shown.Select(l => l.Alert));
        Assert.Equal([note], digest.Notices.Shown);
        Assert.Equal(4, digest.Alerts);
    }

    [Fact]
    public void Une_absence_et_son_retour_tiennent_sur_une_ligne()
    {
        var gone = Held("cave", AlertKind.Offline, 70, 85);
        var back = Held("cave", AlertKind.Online, 85, 95);
        var elsewhere = Held("four", AlertKind.Online, 90, 100);   // aucune absence retenue cette nuit

        var digest = QuietDigest.Of([back, elsewhere, gone], []);

        Assert.Empty(digest.Ongoing.Shown);
        Assert.Equal([new DigestLine(gone, back), new DigestLine(elsewhere)], digest.Past.Shown);
        Assert.Equal(3, digest.Alerts);
    }

    [Fact]
    public void Une_absence_toujours_en_cours_n_a_pas_de_retour()
    {
        var gone = Held("cave", AlertKind.Offline, 10);
        var earlier = Held("cave", AlertKind.Online, 5, 7);   // avant l'absence : ce n'est pas son retour

        var digest = QuietDigest.Of([gone, earlier], []);

        Assert.Equal([new DigestLine(gone)], digest.Ongoing.Shown);
        Assert.Equal([new DigestLine(earlier)], digest.Past.Shown);
    }

    [Fact]
    public void Au_dela_de_vingt_lignes_le_reste_est_compte()
    {
        var many = Enumerable.Range(0, 27).Select(i => Held($"d{i}", AlertKind.Measure, i)).ToList();

        var digest = QuietDigest.Of(many, Enumerable.Range(0, 3).Select(_ => Guid.CreateVersion7()));

        Assert.Equal(QuietDigest.MaxLines, digest.Ongoing.Shown.Count);
        Assert.Equal(7, digest.Ongoing.More);
        Assert.Equal(27, digest.Ongoing.Count);
        Assert.Equal(many[0], digest.Ongoing.Shown[0].Alert);
        Assert.Equal((3, 0), (digest.Notices.Shown.Count, digest.Notices.More));
    }
}
