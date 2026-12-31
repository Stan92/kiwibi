using Kiwibi.Core.Languages;
using Kiwibi.Core.Scenarios;
using Kiwibi.Core.Schedules;
using Kiwibi.Core.Sky;

namespace Kiwibi.Tests;

public class SunTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private const double Latitude = 48.8566, Longitude = 2.3522;

    private static DateTimeOffset At(string instant) => DateTimeOffset.Parse(instant);

    private static void Near(string expected, DateTimeOffset? actual) =>
        Assert.True(actual is { } at && (at - At(expected)).Duration() <= TimeSpan.FromMinutes(2), $"attendu {expected}, calculé {actual:O}");

    // Cas connus : aux équinoxes et aux solstices, à Paris, à l'équateur, dans l'hémisphère sud et loin de Greenwich.
    [Theory]
    [InlineData("2026-06-21", "Europe/Paris", 48.8566, 2.3522, "2026-06-21T05:47+02:00", "2026-06-21T21:58+02:00")]
    [InlineData("2026-12-21", "Europe/Paris", 48.8566, 2.3522, "2026-12-21T08:41+01:00", "2026-12-21T16:56+01:00")]
    [InlineData("2026-12-21", "Australia/Sydney", -33.8688, 151.2093, "2026-12-21T05:41+11:00", "2026-12-21T20:06+11:00")]
    [InlineData("2026-06-21", "America/New_York", 40.7128, -74.0060, "2026-06-21T05:25-04:00", "2026-06-21T20:31-04:00")]
    public void Le_lever_et_le_coucher_suivent_le_lieu_et_le_jour(string day, string zone, double latitude, double longitude, string rise, string set)
    {
        var sun = Sun.Of(DateOnly.Parse(day), TimeZoneInfo.FindSystemTimeZoneById(zone), latitude, longitude);
        Near(rise, sun.Rise);
        Near(set, sun.Set);
        Assert.True(sun.Dawn < sun.Rise && sun.Set < sun.Dusk);
    }

    [Theory]
    [InlineData("Pacific/Kiritimati", 1.87, -157.4)]
    [InlineData("Pacific/Auckland", -36.85, 174.76)]
    [InlineData("Pacific/Honolulu", 21.3, -157.86)]
    [InlineData("Europe/Paris", 48.8566, 2.3522)]
    public void Le_soleil_du_jour_est_bien_celui_de_ce_jour_la_partout(string zone, double latitude, double longitude)
    {
        var place = TimeZoneInfo.FindSystemTimeZoneById(zone);
        for (var day = new DateOnly(2026, 1, 1); day.Year == 2026; day = day.AddDays(1))
        {
            var sun = Sun.Of(day, place, latitude, longitude);
            Assert.Equal(day, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(sun.Rise!.Value, place).DateTime));
            Assert.Equal(day, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(sun.Set!.Value, place).DateTime));
            // Les deux calculs se tiennent : à l'instant trouvé, le soleil est à l'horizon.
            Assert.InRange(Sun.Height(sun.Set.Value, latitude, longitude), Sun.Horizon - 0.25, Sun.Horizon + 0.25);
        }
    }

    [Fact]
    public void Il_fait_nuit_apres_la_fin_de_la_clarte_et_non_des_le_coucher()
    {
        var sun = Sun.Of(new DateOnly(2026, 12, 29), Paris, Latitude, Longitude);
        Assert.False(Sun.IsNight(sun.Set!.Value.AddMinutes(10), Latitude, Longitude));
        Assert.False(Sun.IsNight(sun.Dusk!.Value.AddMinutes(-2), Latitude, Longitude));
        Assert.True(Sun.IsNight(sun.Dusk.Value.AddMinutes(2), Latitude, Longitude));
        Assert.True(Sun.IsNight(sun.Dawn!.Value.AddMinutes(-2), Latitude, Longitude));
        Assert.False(Sun.IsNight(sun.Dawn.Value.AddMinutes(2), Latitude, Longitude));
        Assert.InRange((sun.Dusk.Value - sun.Set.Value).TotalMinutes, 25, 45);
    }

    [Fact]
    public void Une_programmation_suit_le_soleil_avec_son_decalage()
    {
        var timetable = Timetable.Read(null, "1234567", null, new SunTime(SunEvent.Set, -15, Latitude, Longitude)).Value!;
        var times = timetable.Upcoming(At("2026-12-21T10:00+01:00"), Paris, 3);
        Near("2026-12-21T16:41+01:00", times[0]);
        Assert.Equal([21, 22, 23], times.Select(t => TimeZoneInfo.ConvertTime(t, Paris).Day));
        // L'instant même est déjà passé, et reste reconnu comme l'une de ses fois.
        Assert.Equal(times[1], timetable.Next(times[0], Paris));
        Assert.True(ScheduleCalendarRules.IsOneOf(timetable, Paris, times[1]));
        // Seulement le week-end.
        var weekend = timetable with { Days = "67" };
        Assert.Equal(26, TimeZoneInfo.ConvertTime(weekend.Next(At("2026-12-21T10:00+01:00"), Paris)!.Value, Paris).Day);
    }

    [Fact]
    public void Au_dela_du_cercle_polaire_rien_ne_part_les_jours_sans_coucher()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo");
        var tromso = new SunTime(SunEvent.Set, 0, 69.6492, 18.9553);
        Assert.Null(Sun.Of(new DateOnly(2026, 6, 21), zone, tromso.Latitude, tromso.Longitude).Set);
        var next = Timetable.Read(null, "1234567", null, tromso).Value!.Next(At("2026-06-01T12:00+02:00"), zone);
        Assert.Equal(7, next!.Value.Month);
        Assert.Null(Timetable.Read("2026-06-21", null, null, tromso).Value!.Next(At("2026-06-01T12:00+02:00"), zone));
        // En décembre, le soleil ne se lève pas : il ne fait pas nuit à midi pour autant.
        Assert.False(Sun.IsNight(At("2026-12-21T11:40+01:00"), tromso.Latitude, tromso.Longitude));
    }

    [Theory]
    [InlineData(121)]
    [InlineData(-121)]
    public void Un_decalage_de_plus_de_deux_heures_est_refuse(int offset) =>
        Assert.NotNull(Timetable.Read(null, "1", null, new SunTime(SunEvent.Rise, offset, Latitude, Longitude)).Error);

    [Theory]
    [InlineData("5", "2026-12-18T21:00+01:00", true)]    // vendredi soir
    [InlineData("5", "2026-12-19T05:00+01:00", true)]    // encore la nuit de vendredi
    [InlineData("5", "2026-12-18T05:00+01:00", false)]   // celle de jeudi
    [InlineData("5", "2026-12-18T17:05+01:00", false)]   // le soleil est couché, il fait encore clair
    [InlineData("5", "2026-12-18T14:00+01:00", false)]
    public void La_nuit_appartient_au_jour_ou_elle_commence(string days, string at, bool expected)
    {
        var window = TimeWindow.Read(days, null, null, night: true).Value!;
        Assert.Equal(expected, window.Contains(At(at), Paris, (Latitude, Longitude)));
        Assert.False(window.Contains(At(at), Paris));   // sans position, on ne sait pas
    }

    [Fact]
    public void La_nuit_et_des_heures_ne_vont_pas_ensemble() => Assert.NotNull(TimeWindow.Read("1", "18:00", "20:00", night: true).Error);
}

public class MessageTextTests
{
    [Fact]
    public void Les_valeurs_s_ecrivent_dans_la_langue_de_qui_recoit()
    {
        var text = MessageText.Fill("{appareil} : {valeur} à {heure} {autre}", "Cave {1}", 8, new Quantity(21.5, 1, "°C"));
        Assert.Equal("Cave {1} : 21,5\u00a0°C à 8 {autre}", text.In(Language.French));
        Assert.Equal("Cave {1} : 21.5\u00a0°C à 8 {autre}", text.In(Language.English));
        Assert.Equal("Cave: ?", MessageText.Fill("{device}: {value}", "Cave", 8, null).In(Language.English));
    }

    [Fact]
    public void Un_message_est_court_et_ne_dit_une_valeur_que_s_il_y_en_a_une()
    {
        Assert.Equal("Bonjour à tous", MessageText.Read("  Bonjour\nà tous ", false).Value);
        Assert.NotNull(MessageText.Read(" ", false).Error);
        Assert.NotNull(MessageText.Read(new string('a', 201), false).Error);
        Assert.NotNull(MessageText.Read("Il fait {valeur}", false).Error);
        Assert.Null(MessageText.Read("Il fait {valeur}", true).Error);
    }
}
