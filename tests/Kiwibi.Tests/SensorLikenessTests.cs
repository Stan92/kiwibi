using Kiwibi.Core.Sensors;

namespace Kiwibi.Tests;

/// <summary>Ce qui rapproche des capteurs, et ce qui en met un à part.</summary>
public sealed class SensorLikenessTests
{
    private static readonly ValueRule Temperature = new("up", "TempC_SHT", ValueUse.Measure, "temperature", Unit: "°C");
    private static readonly ValueRule Probe = new("up", "TempC_DS", ValueUse.Ignore);

    private static SensorSample Sensor(string id, params (string Topic, string Path, double Value)[] seen) =>
        new(id, $"Capteur {id}", [.. seen.Select(v => new SeenValue(v.Topic, v.Path, [v.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)], [v.Value]))]);

    private static SensorSample Lht(string id, double inside, double probe = 327.67) => Sensor(id, ("up", "TempC_SHT", inside), ("up", "TempC_DS", probe));

    [Fact]
    public void Les_memes_valeurs_font_la_meme_cle_ou_qu_elles_arrivent()
    {
        var one = SensorLikeness.KeyOf(Sensor("a", ("tele/cave/SENSOR", "temp", 1), ("tele/cave/SENSOR", "hum", 2)).Seen);
        Assert.Equal(one, SensorLikeness.KeyOf(Sensor("b", ("tele/bureau/SENSOR", "hum", 3), ("tele/bureau/SENSOR", "temp", 4)).Seen));
        Assert.NotEqual(one, SensorLikeness.KeyOf(Sensor("c", ("tele/cave/SENSOR", "temp", 1)).Seen));
        Assert.Null(SensorLikeness.KeyOf([]));
    }

    [Fact]
    public void Les_exemples_viennent_de_capteurs_differents_et_le_sens_est_celui_de_la_majorite()
    {
        var values = SensorLikeness.Values([Lht("1", 3), Lht("2", 8, -18.5), Lht("3", 12), Lht("4", 20), Lht("5", 24)]);
        var (inside, probe) = (values.Single(v => v.Rule.Path == "TempC_SHT"), values.Single(v => v.Rule.Path == "TempC_DS"));
        Assert.Equal([("Capteur 1", "3"), ("Capteur 3", "12"), ("Capteur 5", "24")], inside.Samples);
        Assert.Equal(("temperature", ValueUse.Ignore), (inside.Rule.Measure, probe.Rule.Use));
    }

    [Fact]
    public void Une_sonde_branchee_chez_un_seul_le_met_a_part()
    {
        Assert.Equal(["2"], SensorLikeness.Extras([Lht("1", 3), Lht("2", 8, -18.5), Lht("3", 12)], [Temperature, Probe]).Keys);
        // Lue par la règle, ou présente chez la plupart : la personne l'a vue et a choisi.
        Assert.Empty(SensorLikeness.Extras([Lht("1", 3), Lht("2", 8, -18.5)], [Temperature, Probe with { Use = ValueUse.Measure, Measure = "temperature", Unit = "°C" }]));
        Assert.Empty(SensorLikeness.Extras([Lht("1", 3, 4), Lht("2", 8, -18.5), Lht("3", 12)], [Temperature, Probe]));
        // Inconnue de la règle : elle n'a jamais été montrée.
        Assert.Equal(["2"], SensorLikeness.Extras([Lht("2", 8, -18.5)], [Temperature]).Keys);
    }

    [Fact]
    public void La_regle_s_ecrit_aux_adresses_de_chaque_capteur()
    {
        ValueRule[] rules = [new("tele/cave/SENSOR", "temp", ValueUse.Measure, "temperature", Unit: "°C", Code: "temperature"), new("tele/cave/STATE", "hum", ValueUse.Measure, "humidity", Unit: "%")];
        var seen = Sensor("b", ("tele/bureau/SENSOR", "temp", 4)).Seen;
        var mine = Assert.Single(SensorLikeness.For(rules, seen, relayed: false));
        Assert.Equal(("tele/bureau/SENSOR", null), (mine.Topic, mine.Code));
        // Derrière un serveur LoRaWAN, ce qui n'est pas encore arrivé se lira plus tard.
        Assert.Equal(2, SensorLikeness.For(rules, seen, relayed: true).Count);
        Assert.False(SensorLikeness.Fits(new SensorRule(null, rules), seen));
        // Deux adresses possibles : laquelle ? Aucune.
        Assert.Empty(SensorLikeness.For(rules[..1], Sensor("c", ("tele/a/SENSOR", "temp", 1), ("tele/b/SENSOR", "temp", 2)).Seen, relayed: false));
    }

    [Fact]
    public void Un_capteur_corrige_a_part_ne_lit_plus_comme_les_autres()
    {
        var rule = new SensorRule("LHT52", [Temperature with { Code = "temperature" }, Probe]);
        Assert.True(SensorLikeness.SameReading(rule, new SensorRule("LHT52", [Temperature with { Code = "autre" }])));
        Assert.False(SensorLikeness.SameReading(rule, new SensorRule("LHT52", [Temperature with { Add = -3 }])));
    }
}
