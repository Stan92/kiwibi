using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Simulator;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

public class NoticingRuleTests
{
    private static readonly DateTimeOffset Night = new(2026, 12, 30, 2, 0, 0, TimeSpan.Zero);
    private static readonly Guid Home = Guid.NewGuid(), Office = Guid.NewGuid();
    private static Fallen Fell(string device, double minute, Guid? place = null) => new(device, place ?? Home, Night.AddMinutes(minute));

    [Theory]
    [InlineData(Comparison.Above, 18, 23, 22, 18, 4)]
    [InlineData(Comparison.Below, 18, 23, 20, 23, 3)]
    public void Une_variation_part_du_point_le_plus_eloigne(Comparison way, double low, double high, double latest, double from, double size) =>
        Assert.Equal((from, size), Variations.Of(way, low, high, latest));

    [Theory]
    [InlineData(3, false, true)]
    [InlineData(2.9, false, false)]
    [InlineData(1.5, true, true)]    // ouverte, elle dure jusqu'à la moitié
    [InlineData(1.4, true, false)]
    public void Une_variation_ouverte_ne_se_ferme_pas_au_premier_recul(double size, bool open, bool holds) =>
        Assert.Equal(holds, Variations.Holds(size, 3, open));

    [Fact]
    public void Une_maison_coupee_et_son_appareil_font_une_seule_coupure()
    {
        // Un Zigbee2MQTT coupé et son unique appareil : une seule coupure. Deux de ses appareils sans lui : deux pannes.
        Assert.Equal(2, Assert.Single(Outages.Find([Fell("maison", 0), Fell("lampe", 0.2) with { Through = "maison" }])).Count);
        Assert.Empty(Outages.Find([Fell("lampe", 0) with { Through = "maison" }, Fell("prise", 0.2) with { Through = "maison" }]));
    }

    [Fact]
    public void Trois_appareils_d_un_meme_lieu_en_trois_minutes_font_une_coupure()
    {
        var found = Assert.Single(Outages.Find([Fell("c", 2.9), Fell("a", 0), Fell("b", 1), Fell("bureau", 1, Office), Fell("d", 3.5)]));
        Assert.Equal(["a", "b", "c"], found.Select(f => f.DeviceId));
    }

    [Fact]
    public void Deux_appareils_ou_des_departs_espaces_n_en_font_pas() =>
        Assert.Empty(Outages.Find([Fell("a", 0), Fell("b", 1), Fell("c", 10), Fell("d", 14), Fell("x", 0, Office), Fell("y", 0, Office)]));

    [Fact]
    public void Une_carte_muette_depuis_plus_longtemps_ne_cache_pas_la_coupure_qui_suit() =>
        Assert.Equal(["b", "c", "d"], Assert.Single(Outages.Find([Fell("a", 0), Fell("b", 5), Fell("c", 5), Fell("d", 6)])).Select(f => f.DeviceId));

    [Fact]
    public void La_cause_ne_se_dit_que_si_toutes_les_cartes_disent_la_meme_chose()
    {
        Assert.Equal(OutageCause.Power, Outages.Cause(["power_on", "brownout", "power_on"]));
        Assert.Equal(OutageCause.Network, Outages.Cause(["", "", ""]));
        Assert.Equal(OutageCause.Unknown, Outages.Cause(["power_on", "", "power_on"]));
        Assert.Equal(OutageCause.Unknown, Outages.Cause(["", null, ""]));
        Assert.Equal(OutageCause.Unknown, Outages.Cause([]));
    }
}

/// <summary>Une mesure qui change vite, une alerte urgente, et plusieurs appareils muets en même temps.</summary>
public partial class AlertTests
{
    private async Task<SimulatedDevice[]> FleetAsync(HttpClient user, Guid place, params string[] names)
    {
        var cards = new List<SimulatedDevice>();
        foreach (var name in names)
        {
            var access = await DeviceAsync(user, place, name);
            var card = cloud.Connectable(access);
            await card.ConnectAsync();
            await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), $"« {name} » en ligne");
            cards.Add(card);
        }
        return [.. cards];
    }

    private static async Task CutAsync(HttpClient user, IEnumerable<SimulatedDevice> cards)
    {
        foreach (var card in cards) await card.DisconnectAsync();
        await CloudFixture.UntilAsync(async () => !(await Task.WhenAll(cards.Select(c => OnlineAsync(user, c.Id)))).Any(on => on), "la coupure");
    }

    private static async Task BackAsync(HttpClient user, IEnumerable<SimulatedDevice> cards)
    {
        foreach (var card in cards) await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await Task.WhenAll(cards.Select(c => OnlineAsync(user, c.Id)))).All(on => on), "le retour");
    }

    private List<Written> AlertsTo(string email) => [.. cloud.Mails.AllTo(email).Where(m => m.Subject.StartsWith("Alerte"))];

    [Fact]
    public async Task Une_coupure_de_plusieurs_appareils_ne_fait_qu_un_message_et_une_ligne()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var cards = await FleetAsync(user, place, "Cave", "Salon", "Grenier");
        // Deux règles qui regardent les mêmes cartes : toujours un seul message.
        await RuleAsync(user, new("Muet", place, null, AlertKind.Offline, null, null, null, 3));
        await RuleAsync(user, new("Muet longtemps", place, null, AlertKind.Offline, null, null, null, 5));
        await RuleAsync(user, new("De retour", place, null, AlertKind.Online, null, null, null, 0));
        await RunAsync(DateTimeOffset.UtcNow);

        await CutAsync(user, cards);
        var start = DateTimeOffset.UtcNow;
        await RunAsync(start.AddMinutes(4));
        await RunAsync(start.AddMinutes(6));

        var mail = Assert.Single(AlertsTo(email));
        Assert.Equal("Alerte : Maison : 3 appareils ne répondent plus", mail.Subject);
        Assert.Equal("Cave, Grenier, Salon", mail.Content.Paragraphs[0]);
        Assert.Contains("sans doute Internet ou le courant", mail.Content.Paragraphs[2]);
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal((3, 3, true, null), (alert.Outage!.Devices.Count, alert.Outage.Total, alert.Outage.Whole, alert.Outage.EndedAt));
        Assert.Equal(1, await OpenAsync(user));

        await BackAsync(user, cards);
        foreach (var card in cards) await card.ReportAsync("restarted", new() { ["reason"] = "power_on" });
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db =>
            await db.Events.IgnoreQueryFilters().CountAsync(e => cards.Select(c => c.Id).Contains(e.DeviceId) && e.Signal == "restarted") == 3), "les redémarrages");
        await RunAsync(start.AddMinutes(7));
        Assert.Single(AlertsTo(email));   // on attend de savoir si tout est revenu
        await RunAsync(start.AddMinutes(8));

        var mails = AlertsTo(email);
        Assert.Equal(2, mails.Count);
        Assert.Equal("Alerte : Maison : 3 appareils sont revenus", mails[1].Subject);
        Assert.Contains("Sans doute une coupure de courant", mails[1].Content.Paragraphs[2]);
        Assert.Equal(0, await cloud.QueryAsync(db => db.Outages.IgnoreQueryFilters().CountAsync(o => o.PlaceId == place && o.EndedAt == null)));
        await RunAsync(start.AddMinutes(40));
        Assert.Equal(0, await OpenAsync(user));
        Assert.Equal(OutageCause.Power, Assert.Single(await AlertsAsync(user)).Outage!.Cause);
        foreach (var card in cards) await card.DisposeAsync();
    }

    [Fact]
    public async Task L_appareil_qui_ne_revient_pas_est_annonce_seul()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var cards = await FleetAsync(user, place, "Cave", "Salon", "Grenier", "Garage");
        await RuleAsync(user, new("Muet", place, null, AlertKind.Offline, null, null, null, 3));

        await CutAsync(user, cards[..3]);
        var start = DateTimeOffset.UtcNow;
        await RunAsync(start.AddMinutes(4));
        var mail = Assert.Single(AlertsTo(email));
        // « Garage » répond toujours : ce n'est pas tout le lieu, on ne suppose rien.
        Assert.Equal("3 appareils sur 4 dans ce lieu.", mail.Content.Paragraphs[2]);

        await BackAsync(user, cards[1..3]);
        await RunAsync(start.AddMinutes(5));
        Assert.Single(await AlertsAsync(user, open: true));
        await RunAsync(start.AddMinutes(16));

        Assert.Equal("Alerte : Muet", AlertsTo(email)[^1].Subject);
        Assert.Equal("Cave, Maison", AlertsTo(email)[^1].Content.Paragraphs[0]);
        Assert.Equal(2, AlertsTo(email).Count);
        var left = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal(("Cave", null), (left.DeviceName, left.Outage));
        foreach (var card in cards) await card.DisposeAsync();
    }

    [Fact]
    public async Task Une_alerte_urgente_previent_la_nuit_sauf_qui_ne_le_veut_pas()
    {
        var (bossEmail, sleeperEmail) = (NewEmail(), NewEmail());
        var boss = await cloud.NewUserAsync(bossEmail);
        var place = await PlaceAsync(boss);
        var sleeper = await MemberAsync(boss, sleeperEmail, MemberRole.User, place);
        string Hour(int offset) => DateTimeOffset.UtcNow.AddHours(offset).ToString("HH:00");
        await StatusAsync(HttpStatusCode.NoContent, boss.PutAsJsonAsync("/api/me/alerts", new SetAlertPreference(Hour(-1), Hour(3), "UTC")));
        await StatusAsync(HttpStatusCode.NoContent, sleeper.PutAsJsonAsync("/api/me/alerts", new SetAlertPreference(Hour(-1), Hour(3), "UTC", UrgentAnytime: false)));

        var access = await DeviceAsync(boss, place);
        await RuleAsync(boss, new("Fuite", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 30, 0, Urgent: true));
        await RuleAsync(boss, new("Tiède", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 20, 0));
        var mine = await ReadAsync<AlertPreferenceView>(sleeper.GetAsync("/api/me/alerts"));
        Assert.False(mine.UrgentAnytime);
        Assert.Equal(["Fuite"], mine.UrgentRules);

        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 35 });
        await CloudFixture.UntilAsync(async () => { await RunAsync(DateTimeOffset.UtcNow); return await OpenAsync(boss) == 2; }, "les deux alertes");

        Assert.Equal("Alerte urgente : Fuite", Assert.Single(AlertsTo(bossEmail)).Subject);
        Assert.Empty(AlertsTo(sleeperEmail));
    }

    [Fact]
    public async Task Une_mesure_qui_monte_vite_previent_puis_dit_ou_elle_en_est()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Congélateur");
        foreach (var refused in new AlertRuleRequest[]
                 {
                     new("Trop court", null, access.DeviceId, AlertKind.Change, "temperature", Comparison.Above, 3, 5),
                     new("Sans écart", null, access.DeviceId, AlertKind.Change, "temperature", Comparison.Above, 0, 60),
                     new("Sans sens", null, access.DeviceId, AlertKind.Change, "temperature", null, 3, 60),
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, refused));
        await RuleAsync(user, new("Se réchauffe", null, access.DeviceId, AlertKind.Change, "temperature", Comparison.Above, 3, 60));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();

        async Task MeasureAsync(double value)
        {
            await device.MeasureAsync(new() { ["temperature"] = value });
            await CloudFixture.UntilAsync(async () =>
                (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Latest.Any(l => l.Value == value), $"la mesure {value}");
            await RunAsync(DateTimeOffset.UtcNow);
        }

        await MeasureAsync(-18);
        await MeasureAsync(-16);
        Assert.Empty(await AlertsAsync(user));
        await MeasureAsync(-14.5);
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal((AlertKind.Change, -18d, -14.5, 60), (alert.Kind, alert.Before, alert.Value, alert.Minutes));
        Assert.Contains("monte vite, de -18\u00a0°C à -14,5\u00a0°C en moins de 1 heure", AlertTo(email)!.Content.Paragraphs[1]);

        await MeasureAsync(-16.2);   // plus de la moitié du mouvement est encore là
        Assert.Equal(1, await OpenAsync(user));
        await MeasureAsync(-17);
        Assert.Equal(0, await OpenAsync(user));
        Assert.Equal(-17, Assert.Single(await AlertsAsync(user)).Value);
    }

    [Fact]
    public async Task Les_sept_derniers_jours_disent_si_une_variation_est_habituelle()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Congélateur");
        var other = await DeviceAsync(user, place, "Salon");
        Task<HttpResponseMessage> Asked(bool rises, string where) =>
            user.GetAsync($"/api/alert-rules/changes?signal=temperature&rises={rises}&minutes=60&threshold=3&{where}");
        Assert.Equal("null", await (await Asked(true, $"device={access.DeviceId}")).Content.ReadAsStringAsync());   // rien à en dire

        // Trois jours à −18 °C, une mesure toutes les dix minutes ; deux dégivrages d'une demi-heure, à −14 °C.
        var account = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId).Select(d => d.AccountId).SingleAsync());
        var from = DateTimeOffset.UtcNow.AddDays(-3);
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "ReceivedAt", "Value")
            SELECT {account}, {access.DeviceId}, 'm' || n, 'temperature', {from} + n * interval '10 minutes', now(), CASE WHEN n % 200 BETWEEN 100 AND 102 THEN -14 ELSE -18 END
            FROM generate_series(0, 400) AS n
            """));
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "ReceivedAt", "Value")
            SELECT {account}, {other.DeviceId}, 'm' || n, 'temperature', {from} + n * interval '10 minutes', now(), 20 FROM generate_series(0, 400) AS n
            """));

        var up = await ReadAsync<RecentChangesView>(Asked(true, $"device={access.DeviceId}"));
        Assert.Equal((4d, null, 2, 3), (up.Largest, up.DeviceName, up.Times, up.Days));
        var whole = await ReadAsync<RecentChangesView>(Asked(false, $"place={place}"));
        Assert.Equal((4d, "Congélateur", 2), (whole.Largest, whole.DeviceName, whole.Times));
        // Un autre compte n'en voit rien.
        var stranger = await cloud.NewUserAsync();
        Assert.Equal("null", await stranger.GetStringAsync($"/api/alert-rules/changes?signal=temperature&rises=true&minutes=60&device={access.DeviceId}"));
    }
}
