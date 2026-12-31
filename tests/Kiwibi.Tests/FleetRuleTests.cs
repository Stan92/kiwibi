using Kiwibi.Core.Fleet;

namespace Kiwibi.Tests;

public sealed class FleetRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly FleetThresholds Limits = FleetThresholds.Default;

    private static FleetFacts Healthy() => new(true, Now, 0, 0, 1, "1.1.0", "1.1.0", FleetHealth.LatestSdk, null);

    [Fact]
    public void Une_carte_sans_souci_est_en_bon_etat() =>
        Assert.Equal(new FleetVerdict(FleetState.Good, []).State, FleetHealth.Judge(Healthy(), Limits, Now).State);

    [Theory]
    [InlineData(4, 9, FleetState.Good)]
    [InlineData(5, 5, FleetState.Watch)]
    [InlineData(0, 10, FleetState.Watch)]
    public void Les_coupures_se_comptent_sur_un_jour_et_sur_une_semaine(int day, int week, FleetState expected)
    {
        var verdict = FleetHealth.Judge(Healthy() with { CutsDay = day, CutsWeek = week }, Limits, Now);
        Assert.Equal(expected, verdict.State);
        Assert.Equal(expected == FleetState.Watch, verdict.Reasons.Contains(FleetReason.Cuts));
    }

    [Fact]
    public void Une_carte_absente_ou_a_la_batterie_faible_est_un_probleme_qui_passe_avant_le_reste()
    {
        var absent = FleetHealth.Judge(Healthy() with { Online = false, LastSeenAt = Now.AddHours(-24), CutsDay = 9 }, Limits, Now);
        Assert.Equal(FleetState.Problem, absent.State);
        Assert.Equal([FleetReason.Cuts, FleetReason.Absent], absent.Reasons);

        Assert.Equal(FleetState.Good, FleetHealth.Judge(Healthy() with { Online = false, LastSeenAt = Now.AddHours(-23) }, Limits, Now).State);
        Assert.Equal(FleetState.Problem, FleetHealth.Judge(Healthy() with { Battery = 19.5 }, Limits, Now).State);
        Assert.Equal(FleetState.Good, FleetHealth.Judge(Healthy() with { Battery = 20 }, Limits, Now).State);
    }

    [Fact]
    public void Le_temps_en_ligne_le_programme_et_le_sdk_mettent_a_surveiller()
    {
        Assert.Equal([FleetReason.OnlineTime], FleetHealth.Judge(Healthy() with { OnlineShare = 0.89 }, Limits, Now).Reasons);
        Assert.Empty(FleetHealth.Judge(Healthy() with { OnlineShare = 0.9 }, Limits, Now).Reasons);
        Assert.Empty(FleetHealth.Judge(Healthy() with { OnlineShare = null }, Limits, Now).Reasons);
        Assert.Equal([FleetReason.OldProgram, FleetReason.OldSdk],
            FleetHealth.Judge(Healthy() with { Version = "1.0.9", NewestVersion = "1.1.0", Sdk = "0.7.0" }, Limits, Now).Reasons);
        Assert.Equal(FleetState.Watch, FleetHealth.Judge(Healthy() with { Sdk = "0.7.0" }, Limits, Now).State);
    }

    [Theory]
    [InlineData("1.2.0", "1.10.0", true)]
    [InlineData("1.10.0", "1.2.0", false)]
    [InlineData("1.2.0", "1.2.0", false)]
    [InlineData("3628ec0-dirty", "1.2.0", false)]
    [InlineData("1.2", "1.2.1", false)]
    [InlineData(null, "1.2.1", false)]
    [InlineData("1.2.0", null, false)]
    public void Les_versions_se_comparent_nombre_par_nombre(string? version, string? than, bool older) =>
        Assert.Equal(older, Versions.IsOlder(version, than));

    [Fact]
    public void La_version_la_plus_recente_ignore_les_formes_inconnues() =>
        Assert.Equal("1.10.0", Versions.Newest(["1.2.0", "abc", null, "1.10.0", "1.9.9"]));

    [Fact]
    public void La_part_en_ligne_suit_les_passages()
    {
        var from = Now.AddDays(-5);
        // En ligne au début, coupée du 1er au 2e jour : 4 jours sur 5.
        Assert.Equal(0.8, FleetHealth.OnlineShare(true, [(from.AddDays(1), false), (from.AddDays(2), true)], from, Now)!.Value, 6);
        // Rien n'a changé : tout ou rien.
        Assert.Equal(1, FleetHealth.OnlineShare(true, [], from, Now));
        Assert.Equal(0, FleetHealth.OnlineShare(false, [], from, Now));
        // État de départ inconnu : on compte depuis le premier passage (en ligne pendant les 3 derniers jours).
        Assert.Equal(1, FleetHealth.OnlineShare(null, [(from.AddDays(2), true)], from, Now));
        Assert.Null(FleetHealth.OnlineShare(null, [], from, Now));
        // Moins d'un jour : une carte toute neuve n'est pas jugée.
        Assert.Null(FleetHealth.OnlineShare(false, [(Now.AddHours(-1), true)], Now.AddHours(-2), Now));
        Assert.Null(FleetHealth.OnlineShare(null, [(Now.AddHours(-1), true)], from, Now));
    }

    [Theory]
    [InlineData(2.0, 5, 1.0, 5, true)]
    [InlineData(1.9, 5, 1.0, 5, false)]
    [InlineData(2.0, 4, 1.0, 5, false)]
    [InlineData(2.0, 5, 1.0, 4, false)]
    [InlineData(0.0, 9, 0.0, 9, false)]
    [InlineData(0.5, 9, 0.0, 9, true)]
    public void Une_version_se_coupe_plus_seulement_avec_assez_de_cartes(double cuts, int cards, double before, int beforeCards, bool more) =>
        Assert.Equal(more, FleetHealth.CutsMore(cuts, cards, before, beforeCards));

    [Fact]
    public void Les_seuils_restent_dans_des_bornes()
    {
        Assert.Null(Limits.Problem());
        Assert.Equal("cuts", (Limits with { CutsPerDay = 0 }).Problem());
        Assert.Equal("online", (Limits with { OnlinePercent = 101 }).Problem());
        Assert.Equal("absent", (Limits with { AbsentHours = FleetThresholds.MaxHours + 1 }).Problem());
        Assert.Equal("battery", (Limits with { BatteryPercent = 0 }).Problem());
        Assert.Equal("crashes", (Limits with { CrashesPerWeek = 0 }).Problem());
        Assert.Equal("wifi", (Limits with { WeakWifiDbm = -20 }).Problem());
        Assert.Equal("wifi", (Limits with { WeakWifiDbm = -101 }).Problem());
    }

    [Fact]
    public void Des_plantages_repetes_ou_un_Wi_Fi_faible_sont_a_surveiller()
    {
        var crashing = FleetHealth.Judge(Healthy() with { Crashes = 3 }, Limits, Now);
        Assert.Equal(FleetState.Watch, crashing.State);
        Assert.Equal([FleetReason.Crashes], crashing.Reasons);
        Assert.Equal(FleetState.Good, FleetHealth.Judge(Healthy() with { Crashes = 2, Wifi = -75 }, Limits, Now).State);
        var weak = FleetHealth.Judge(Healthy() with { Wifi = -76 }, Limits, Now);
        Assert.Equal([FleetReason.WeakWifi], weak.Reasons);
    }

    [Theory]
    [InlineData("crash", true)]
    [InlineData("watchdog", true)]
    [InlineData("brownout", true)]
    [InlineData("power_on", false)]
    [InlineData("software", false)]
    [InlineData(null, false)]
    public void Seuls_les_demarrages_subis_sont_des_plantages(string? reason, bool crash) => Assert.Equal(crash, Restarts.IsCrash(reason));

    [Fact]
    public void Le_demarrage_ne_bouge_pas_pour_quelques_secondes_d_ecart()
    {
        var first = Restarts.StartedAt(Now, 600, null);
        Assert.Equal(Now.AddMinutes(-10), first);
        Assert.Equal(first, Restarts.StartedAt(Now.AddMinutes(5).AddSeconds(3), 900, first));
        Assert.Equal(Now.AddMinutes(5), Restarts.StartedAt(Now.AddMinutes(5).AddSeconds(12), 12, first));
    }
}
