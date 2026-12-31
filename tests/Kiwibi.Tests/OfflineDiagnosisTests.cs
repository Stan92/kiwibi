using Kiwibi.Core.Diagnosis;
using Kiwibi.Core.Fleet;

namespace Kiwibi.Tests;

/// <summary>Pourquoi une carte n'est pas en ligne : la cause la plus sûre d'abord.</summary>
public class OfflineDiagnosisTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly OfflineFacts Seen = new(true, Now.AddHours(-2), 0, null, null, null, null, null, null);

    private static OfflineDiagnosis Diagnose(OfflineFacts facts) => Offline.Diagnose(facts, FleetThresholds.Default, Now);

    [Fact]
    public void Une_carte_deliee_passe_avant_ses_refus() =>
        Assert.Equal(OfflineCause.NotLinked, Diagnose(Seen with { Linked = false, Refused = 5 }).Cause);

    [Fact]
    public void Des_refus_disent_que_la_cle_est_mauvaise_meme_si_elle_ne_s_est_jamais_connectee()
    {
        var found = Diagnose(Seen with { LastSeenAt = null, Refused = 12 });
        Assert.Equal(OfflineCause.KeyRefused, found.Cause);
        Assert.Empty(found.Others);
        Assert.Contains(found.Steps, s => s.ForManagers);
    }

    [Fact]
    public void Jamais_vue_et_aucun_essai() =>
        Assert.Equal(OfflineCause.NeverConnected, Diagnose(Seen with { LastSeenAt = null }).Cause);

    [Fact]
    public void Un_redemarrage_n_est_une_cause_qu_apres_dix_minutes()
    {
        Assert.Equal(OfflineCause.Unknown, Diagnose(Seen with { RestartAskedAt = Now.AddMinutes(-3) }).Cause);
        Assert.Equal(OfflineCause.NotBackAfterRestart, Diagnose(Seen with { RestartAskedAt = Now.AddMinutes(-30) }).Cause);
    }

    [Fact]
    public void Plusieurs_causes_la_premiere_en_tete_les_autres_ensuite()
    {
        var found = Diagnose(Seen with { Battery = 5, LastRestartReason = "brownout", Wifi = -90 });
        Assert.Equal(OfflineCause.BatteryEmpty, found.Cause);
        Assert.Equal([OfflineCause.PowerDrop, OfflineCause.WeakWifi], found.Others);
    }

    [Fact]
    public void Un_plantage_ordinaire_n_est_pas_une_chute_de_tension() =>
        Assert.Equal(OfflineCause.Unknown, Diagnose(Seen with { LastRestartReason = "crash", Wifi = -60, Battery = 80 }).Cause);

    [Fact]
    public void Chaque_cause_a_un_nom_une_explication_et_des_conseils()
    {
        foreach (var cause in Enum.GetValues<OfflineCause>())
        {
            Assert.NotEmpty(Offline.Name(cause).In("fr"));
            Assert.NotEmpty(Offline.Explain(cause).In("en"));
        }
    }

    [Fact]
    public void L_erreur_vue_par_la_carte_passe_apres_les_causes_sures_et_ne_double_pas_la_cle_refusee()
    {
        var seen = Seen with { CardError = "wifi_password" };
        var alone = Diagnose(seen);
        Assert.Equal(OfflineCause.WifiPassword, alone.Cause);
        Assert.Contains(alone.Steps, s => s.Text.ToString().Contains("mot de passe Wi-Fi"));

        var weak = Diagnose(seen with { Wifi = -90 });
        Assert.Equal(OfflineCause.WeakWifi, weak.Cause);
        Assert.Equal([OfflineCause.WifiPassword], weak.Others);

        var refused = Diagnose(seen with { Refused = 3, CardError = "mqtt_refused" });
        Assert.Equal(OfflineCause.KeyRefused, refused.Cause);
        Assert.Empty(refused.Others);

        Assert.Equal(OfflineCause.Unknown, Diagnose(seen with { CardError = "bluetooth" }).Cause);
    }
}
