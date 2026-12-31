using Kiwibi.Core.Modes;

namespace Kiwibi.Tests;

public sealed class HouseModeRuleTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly NightHours Night = new(new(23, 0), new(7, 0), Paris);

    /// <summary>Une heure de Paris, en janvier 2027 (UTC+1).</summary>
    private static DateTimeOffset At(int day, int hour, int minute = 0) => new(2027, 1, day, hour, minute, 0, TimeSpan.FromHours(1));

    [Fact]
    public void L_heure_passe_de_Present_a_Nuit_et_revient()
    {
        Assert.Null(HouseModes.Next(HouseMode.Present, At(10, 12), null, Night, At(10, 22, 59)));
        Assert.Equal(HouseMode.Night, HouseModes.Next(HouseMode.Present, At(10, 12), null, Night, At(10, 23)));
        Assert.Null(HouseModes.Next(HouseMode.Night, At(10, 23), null, Night, At(11, 6, 59)));
        Assert.Equal(HouseMode.Present, HouseModes.Next(HouseMode.Night, At(10, 23), null, Night, At(11, 7)));
    }

    [Theory]
    [InlineData(HouseMode.Away)]
    [InlineData(HouseMode.Vacation)]
    public void Une_maison_vide_le_reste_quelle_que_soit_l_heure(HouseMode mode)
    {
        Assert.True(mode.IsEmpty());
        Assert.Null(HouseModes.Next(mode, At(10, 12), null, Night, At(10, 23, 30)));
        Assert.Null(HouseModes.Next(mode, At(10, 12), null, Night, At(12, 9)));
    }

    [Fact]
    public void Un_choix_fait_pendant_la_nuit_tient_jusqu_a_l_heure_suivante()
    {
        Assert.Null(HouseModes.Next(HouseMode.Present, At(10, 23, 30), null, Night, At(11, 3)));
        Assert.Equal(HouseMode.Night, HouseModes.Next(HouseMode.Present, At(10, 23, 30), null, Night, At(11, 23, 5)));
        // Une sieste : « Nuit » choisi l'après-midi dure jusqu'au matin.
        Assert.Null(HouseModes.Next(HouseMode.Night, At(10, 14), null, Night, At(10, 23, 5)));
    }

    [Fact]
    public void Apres_un_arret_de_plusieurs_jours_seule_la_derniere_heure_compte()
    {
        Assert.Null(HouseModes.Next(HouseMode.Present, At(5, 12), null, Night, At(10, 12)));
        Assert.Equal(HouseMode.Night, HouseModes.Next(HouseMode.Present, At(5, 12), null, Night, At(10, 2)));
    }

    [Fact]
    public void Un_mode_date_se_termine_seul_dans_celui_du_moment()
    {
        Assert.Null(HouseModes.Next(HouseMode.Vacation, At(1, 12), At(10, 18), Night, At(10, 17, 59)));
        Assert.Equal(HouseMode.Present, HouseModes.Next(HouseMode.Vacation, At(1, 12), At(10, 18), Night, At(10, 18)));
        Assert.Equal(HouseMode.Night, HouseModes.Next(HouseMode.Vacation, At(1, 12), At(10, 18), Night, At(10, 23, 30)));
        Assert.Equal(HouseMode.Present, HouseModes.Next(HouseMode.Away, At(1, 12), At(10, 23, 30), null, At(10, 23, 30)));
    }

    [Fact]
    public void Les_changements_d_heure_ne_font_rien_sauter()
    {
        // 28 mars 2027 : à 2 h, il est 3 h.
        var early = new NightHours(new(2, 30), new(7, 0), Paris);
        var before = new DateTimeOffset(2027, 3, 28, 1, 59, 0, TimeSpan.FromHours(1));
        Assert.Null(HouseModes.Next(HouseMode.Present, before.AddHours(-6), null, early, before));
        Assert.Equal(HouseMode.Night, HouseModes.Next(HouseMode.Present, before.AddHours(-6), null, early, before.AddHours(1)));
    }
}
