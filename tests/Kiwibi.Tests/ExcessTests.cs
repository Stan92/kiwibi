using Kiwibi.Core.Alerts;

namespace Kiwibi.Tests;

public class ExcessTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 2, 2, 0, 0, TimeSpan.Zero);

    private static List<Excess> Find(int minutes, params (int Minute, double Value, double High)[] said) =>
        Excesses.Find([.. said.Select(s => new Sample(Start.AddMinutes(s.Minute), s.Value, s.Value, s.High))], Comparison.Above, 8, minutes);

    private static (int, int, double, bool) Short(Excess e) => ((int)(e.Since - Start).TotalMinutes, (int)(e.Until - Start).TotalMinutes, e.Peak, e.Ongoing);

    [Fact]
    public void Un_depassement_compte_s_il_a_dure_assez()
    {
        (int, double, double)[] night = [(0, 4, 4), (5, 9, 9), (10, 11, 11), (15, 9, 9), (20, 5, 5), (25, 9, 9), (30, 4, 4)];
        Assert.Equal((5, 20, 11, false), Short(Assert.Single(Find(10, night))));
        Assert.Empty(Find(20, night));
    }

    [Fact]
    public void Une_pointe_ne_compte_que_si_un_instant_suffit()
    {
        (int, double, double)[] calm = [(0, 4, 4), (1, 4, 9.2), (2, 4.1, 4.1)];
        Assert.Empty(Find(1, calm));
        Assert.Equal((1, 2, 9.2, false), Short(Assert.Single(Find(0, calm))));
        // La minute se termine bien : c'est fini, même sans ligne suivante.
        Assert.False(Assert.Single(Find(0, calm[..2])).Ongoing);
    }

    [Fact]
    public void Deux_pointes_proches_n_en_font_qu_une_et_ce_qui_dure_encore_se_sait()
    {
        Assert.Equal([(0, 11, 12, false), (40, 45, 9, true)],
            Find(0, (0, 9, 9), (5, 4, 4), (10, 12, 12), (11, 4, 4), (20, 4, 4), (30, 4, 4), (40, 9, 9), (45, 9, 9)).Select(Short));
    }

    [Fact]
    public void Un_silence_ne_prouve_pas_que_le_probleme_a_dure() =>
        Assert.Empty(Find(30, (0, 4, 4), (5, 9, 9), (10, 9, 9), (15, 9, 9), (120, 9, 9), (125, 4, 4)));

    [Fact]
    public void Au_dessous_du_seuil_c_est_la_plus_basse_qui_compte() =>
        Assert.Equal(-3, Assert.Single(Excesses.Find([new(Start, 2, -3, 2), new(Start.AddMinutes(1), 2, 2, 2)], Comparison.Below, 0, 0)).Peak);
}
