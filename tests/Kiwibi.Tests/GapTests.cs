using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Readings;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Readings;

namespace Kiwibi.Tests;

/// <summary>Ce qui manque à une courbe : combien, quand, et pourquoi seulement si Kiwibi le sait.</summary>
[Collection(nameof(CloudCollection))]
public class GapTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    [Theory]
    [InlineData(19, 60, 60, null)]      // trop peu de mesures
    [InlineData(500, 30, 31, 10)]       // toutes les 30 secondes : dix minutes de silence
    [InlineData(500, 900, 900, 45)]     // tous les quarts d'heure
    [InlineData(500, 1800, 7200, 240)]  // se tait souvent deux heures : ce n'est pas un trou
    [InlineData(500, 300, 7200, 50)]    // quelques coupures de deux heures ne sont pas son rythme
    public void Un_trou_se_juge_d_apres_le_rythme(int gaps, double common, double rare, int? minutes) =>
        Assert.Equal(minutes, ReadingRhythm.Limit(gaps, common, rare)?.TotalMinutes);

    private async Task<(HttpClient User, Guid Place, string Id)> DeviceAsync()
    {
        var user = await cloud.NewUserAsync();
        var place = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Magasin", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        var key = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Chambre froide", place, null))).Content.ReadFromJsonAsync<DeviceKeyView>(Json))!;
        return (user, place, key.DeviceId);
    }

    /// <summary>Une mesure toutes les cinq minutes, du plus ancien au plus récent, sauf pendant ces trous (en heures avant maintenant).</summary>
    private Task MeasuredAsync(string id, double since, params (double From, double To)[] holes) => cloud.AsAccountOfAsync(id, async db =>
    {
        for (var minute = since * 60; minute >= 0; minute -= 5)
            if (!holes.Any(h => minute < h.From * 60 && minute > h.To * 60))
                db.Measurements.Add(new Measurement { DeviceId = id, MessageId = Guid.NewGuid().ToString("N"), Metric = "temperature", Value = 4, At = _now.AddMinutes(-minute), ReceivedAt = _now });
        await db.SaveChangesAsync();
    });

    private static async Task<GapsView> GapsAsync(HttpClient user, string id, int hours = 24) =>
        (await user.GetFromJsonAsync<GapsView>($"/api/devices/{id}/gaps?metric=temperature&hours={hours}", Json))!;

    [Fact]
    public async Task Rien_ne_manque_et_sans_rythme_connu_rien_n_est_dit()
    {
        var (user, _, id) = await DeviceAsync();
        Assert.Equal((false, 0), ((await GapsAsync(user, id)).Judged, (await GapsAsync(user, id)).Readings));
        // Ses premières mesures ont trois heures : avant elles, rien ne manque.
        await MeasuredAsync(id, 3);
        var found = await GapsAsync(user, id);
        Assert.Equal((true, 300, 37, 0, 0), (found.Judged, found.EverySeconds, found.Readings, found.Missing, found.Count));

        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"/api/devices/{id}/gaps?metric=temperature&hours=5")).StatusCode);
        var other = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/devices/{id}/gaps?metric=temperature&hours=24")).StatusCode);
    }

    [Fact]
    public async Task Chaque_trou_a_sa_cause_ou_dit_qu_on_ne_sait_pas()
    {
        var (user, place, id) = await DeviceAsync();
        await MeasuredAsync(id, 30, (25, 23), (20, 18), (15, 14), (10, 9), (7.5, 6.5), (5, 4), (1, -1));
        await cloud.AsAccountOfAsync(id, async db =>
        {
            void Move(double hour, EventType type) => db.Events.Add(new DeviceEvent { DeviceId = id, Type = type, At = _now.AddHours(-hour) });
            Move(30, EventType.Online);
            Move(19.9, EventType.Offline);
            Move(18, EventType.Online);
            Move(14.9, EventType.Offline);
            Move(14, EventType.Online);
            db.Outages.Add(new Outage { PlaceId = place, Since = _now.AddHours(-14.9), EndedAt = _now.AddHours(-14), Devices = [id, "autre"], Total = 2, Cause = OutageCause.Network });
            // Celle-ci ne le concerne pas.
            db.Outages.Add(new Outage { PlaceId = place, Since = _now.AddHours(-10), EndedAt = _now.AddHours(-9), Devices = ["autre", "encore"], Total = 3, Cause = OutageCause.Power });
            db.ReadingHours.Add(new ReadingHour { DeviceId = id, Hour = new DateTimeOffset(_now.AddHours(-7).UtcDateTime.Date.AddHours(_now.AddHours(-7).Hour), TimeSpan.Zero), Lost = 120 });
            db.ReadingHours.Add(new ReadingHour { DeviceId = id, Hour = new DateTimeOffset(_now.AddHours(-4.5).UtcDateTime.Date.AddHours(_now.AddHours(-4.5).Hour), TimeSpan.Zero), Skipped = 12 });
            await db.SaveChangesAsync();
        });

        var found = await GapsAsync(user, id);
        Assert.Equal([GapCause.Unknown, GapCause.Offline, GapCause.Network, GapCause.Unknown, GapCause.BoxFull, GapCause.TooMany, GapCause.Unknown], found.Gaps.Select(g => g.Cause));
        Assert.Equal([false, false, false, false, false, false, true], found.Gaps.Select(g => g.Ongoing));
        Assert.Equal((7, 12, 0, 120, null), (found.Count, found.Skipped, found.Late, found.Lost, found.KeptSeconds));
        // Le premier a commencé avant la journée demandée : une seule de ses deux heures compte, et son vrai début est dit.
        Assert.InRange(found.Missing, 8 * 60 - 2, 8 * 60 + 2);
        Assert.Equal(-25, (found.Gaps[0].Since - _now).TotalHours, 1);
        Assert.Equal(1, (await GapsAsync(user, id, 1)).Count);
    }
}
