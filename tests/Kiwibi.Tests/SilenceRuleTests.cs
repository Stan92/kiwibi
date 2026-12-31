using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Xunit;

namespace Kiwibi.Tests;

/// <summary>« Aucun signe » : les heures surveillées, le décompte et le repère, sans base ni carte.</summary>
public class SilenceRuleTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly WatchHours Day = new(new(8, 0), new(21, 0), Paris);
    private static readonly WatchHours Night = new(new(22, 0), new(7, 0), Paris);
    private static readonly WatchHours Always = new(new(0, 0), new(0, 0), Paris);

    /// <summary>À l'heure de Paris.</summary>
    private static DateTimeOffset At(string local) => new(DateTime.Parse(local), Paris.GetUtcOffset(DateTime.Parse(local)));

    [Fact]
    public void Le_decompte_part_du_debut_de_la_plage_apres_une_nuit_calme()
    {
        var bed = At("2026-12-29 22:10");
        Assert.Null(Silences.CountsFrom(Day, At("2026-12-30 07:59"), bed));
        Assert.Equal(At("2026-12-30 08:00"), Silences.CountsFrom(Day, At("2026-12-30 11:00"), bed));
        // Un signe du matin, puis le retour d'une carte : le plus récent l'emporte.
        Assert.Equal(At("2026-12-30 09:12"), Silences.CountsFrom(Day, At("2026-12-30 11:00"), At("2026-12-30 09:12"), null));
        Assert.Equal(At("2026-12-30 10:00"), Silences.CountsFrom(Day, At("2026-12-30 11:00"), At("2026-12-30 09:12"), At("2026-12-30 10:00")));
        Assert.Null(Silences.CountsFrom(Day, At("2026-12-30 21:00"), bed));
    }

    [Fact]
    public void Une_plage_qui_passe_minuit_a_commence_la_veille()
    {
        Assert.Equal((At("2026-12-29 22:00"), At("2026-12-30 07:00")), Night.At(At("2026-12-30 03:00")));
        Assert.Equal((At("2026-12-30 22:00"), At("2026-12-31 07:00")), Night.At(At("2026-12-30 23:00")));
        Assert.Null(Night.At(At("2026-12-30 12:00")));
        Assert.Equal((9 * 60, 13 * 60, 24 * 60), (Night.Minutes, Day.Minutes, Always.Minutes));
    }

    [Fact]
    public void Au_changement_d_heure_la_plage_garde_ses_heures_du_mur()
    {
        // Le 28 mars 2027, deux heures deviennent trois heures ; le 31 octobre, l'heure recule.
        var spring = new WatchHours(new(2, 30), new(21, 0), Paris).At(At("2027-03-28 12:00"))!.Value;
        Assert.Equal(new DateTimeOffset(2027, 3, 28, 1, 30, 0, TimeSpan.Zero), spring.Start.ToUniversalTime());
        Assert.Equal(TimeSpan.FromHours(8), Night.At(At("2027-03-28 05:00")) is { } s ? s.End - s.Start : default);
        Assert.Equal(TimeSpan.FromHours(10), Night.At(At("2027-10-31 05:00")) is { } a ? a.End - a.Start : default);
    }

    [Fact]
    public void Jour_et_nuit_le_decompte_ne_repart_que_d_un_signe()
    {
        Assert.Equal(At("2026-12-29 22:10"), Silences.CountsFrom(Always, At("2026-12-30 03:00"), At("2026-12-29 22:10")));
        var signs = new[] { At("2026-12-28 10:00"), At("2026-12-29 12:00") };
        Assert.Equal((TimeSpan.FromHours(26), 2), Silences.Replay(signs, Always, 24 * 60 - 60, signs[0], At("2026-12-30 12:00")));
    }

    [Fact]
    public void Le_repere_dit_le_plus_long_silence_et_combien_de_fois_on_aurait_ete_prevenu()
    {
        DateTimeOffset[] signs =
        [
            At("2026-12-27 08:30"), At("2026-12-27 11:40"), At("2026-12-27 15:00"), At("2026-12-27 19:00"),
            // La nuit ne compte pas : 13 heures sans signe, mais une seule à partir de 8 h.
            At("2026-12-28 09:00"), At("2026-12-28 14:30"), At("2026-12-28 18:00"), At("2026-12-28 20:30"),
        ];
        var (from, to) = (signs[0], At("2026-12-28 21:00"));
        Assert.Equal((TimeSpan.FromHours(5.5), 1), Silences.Replay(signs, Day, 5 * 60, from, to));
        Assert.Equal((TimeSpan.FromHours(5.5), 0), Silences.Replay(signs, Day, 6 * 60, from, to));
    }

    [Fact]
    public void Un_silence_de_plusieurs_jours_ne_previent_qu_une_fois()
    {
        DateTimeOffset[] signs = [At("2026-12-26 20:00"), At("2026-12-29 10:00")];
        Assert.Equal((TimeSpan.FromHours(13), 1), Silences.Replay(signs, Day, 4 * 60, signs[0], At("2026-12-29 12:00")));
        // Un signe dans la nuit : deux silences, donc deux messages.
        Assert.Equal(2, Silences.Replay([signs[0], At("2026-12-28 03:00"), signs[1]], Day, 4 * 60, signs[0], At("2026-12-29 12:00")).Times);
    }

    [Fact]
    public void Une_cle_se_relit_et_une_cle_inventee_est_refusee()
    {
        Assert.Equal(new Sign("cave", "motion"), Sign.Parse("cave/motion"));
        Assert.Equal(new Sign("pont", "door.contact", "24d6"), Sign.Parse(new Sign("pont", "door.contact", "24d6").Key));
        foreach (var bad in new[] { null, "", "cave", "cave/battery", "/motion", "pont/door/24d6", "pont/door.contact/", "pont/door.contact/24D6", "a/b/c/d" })
            Assert.Null(Sign.Parse(bad));
    }

    [Fact]
    public void Une_porte_qui_change_est_un_signe_mais_pas_une_carte_qui_redemarre()
    {
        var kinds = DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(ElementRuleTests.Doors)).Value!.Kinds!;
        static Element Door(string? contact, string battery = "80") => new("24d6", "door", "Entrée", true,
            contact is null ? [] : new() { ["contact"] = contact, ["battery"] = battery });
        Assert.Equal([("24d6", "door.contact", "closed")], Signs.Changes(kinds, [Door("open")], [Door("closed")]));
        Assert.Empty(Signs.Changes(kinds, [Door(null)], [Door("closed")]));
        Assert.Empty(Signs.Changes(kinds, [Door("open")], [Door(null)]));
        Assert.Empty(Signs.Changes(kinds, [Door("open")], [Door("open", "79")]));
        Assert.Empty(Signs.Changes(kinds, [], [Door("open")]));
    }

    [Fact]
    public void Un_detecteur_de_presence_est_un_signe_mais_pas_une_lampe_ni_une_alarme_de_pile()
    {
        static ElementState Yes(string code, bool alert = false) => new(code, code, ParameterKind.Switch, null, [], alert);
        var sensor = new ElementKind("pir", "Détecteur", null, [], [Yes("low", alert: true), Yes("seen")], "motion");
        Assert.Equal("seen", Signs.Of(sensor)!.Code);
        Assert.True(Signs.IsPresence(sensor, Signs.Of(sensor)!));
        Assert.Null(Signs.Of(new ElementKind("light", "Ampoule", null, [], [Yes("on")], "light")));
    }
}
