using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Schedules;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class ScheduleCalendarRulesTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly Dictionary<string, string> On = new() { ["state"] = "on" };
    private static readonly Dictionary<string, string> Off = new() { ["state"] = "off" };

    [Fact]
    public void Les_fois_d_une_periode_suivent_le_changement_d_heure()
    {
        // 02:30 n'existe pas le 29/03/2026 à Paris : la commande part à 03:30, une heure d'été plus tard.
        var timetable = new Timetable(null, "1234567", new TimeOnly(2, 30));
        var times = ScheduleCalendarRules.Between(timetable, Paris, DateTimeOffset.Parse("2026-03-28T00:00Z"), DateTimeOffset.Parse("2026-03-31T00:00Z")).ToList();
        Assert.Equal(["2026-03-28T01:30Z", "2026-03-29T01:30Z", "2026-03-30T00:30Z"], times.Select(t => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mmZ")));
        Assert.True(ScheduleCalendarRules.IsOneOf(timetable, Paris, times[1]));
        Assert.False(ScheduleCalendarRules.IsOneOf(timetable, Paris, times[1].AddMinutes(1)));
    }

    [Fact]
    public void Deux_commandes_contraires_a_la_meme_minute_se_signalent_l_une_l_autre()
    {
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var at = DateTimeOffset.Parse("2026-12-26T21:00:10Z");
        var found = ScheduleCalendarRules.Conflicts([
            new(a, "lampe", "switch", On, at), new(b, "lampe", "switch", Off, at.AddSeconds(30)),
            new(c, "lampe", "switch", On, at.AddMinutes(1)), new(Guid.NewGuid(), "radio", "switch", Off, at),
        ]);
        Assert.Equal(2, found.Count);
        Assert.Equal(b, found[(a, at)]);
        Assert.Equal(a, found[(b, at.AddSeconds(30))]);

        // Deux ampoules d'une même passerelle ne se contredisent pas ; la même, si.
        Dictionary<string, string> Lamp(string element, string value) => new() { ["element"] = element, ["value"] = value };
        CalendarSlot Slot(string element, string value) => new(Guid.NewGuid(), "passerelle", "light.on", Lamp(element, value), at);
        Assert.Empty(ScheduleCalendarRules.Conflicts([Slot("salon", "on"), Slot("cuisine", "off")]));
        Assert.Equal(2, ScheduleCalendarRules.Conflicts([Slot("salon", "on"), Slot("salon", "off")]).Count);
        // « Toutes les ampoules » comprend celle du salon ; la même valeur ne se contredit pas.
        Assert.Equal(2, ScheduleCalendarRules.Conflicts([Slot("*", "off"), Slot("salon", "on")]).Count);
        Assert.Empty(ScheduleCalendarRules.Conflicts([Slot("*", "off"), Slot("salon", "off")]));
    }

    [Fact]
    public void Une_periode_trop_longue_ou_a_l_envers_est_refusee()
    {
        var from = DateTimeOffset.Parse("2026-12-01T00:00Z");
        Assert.Null(ScheduleCalendarRules.Check(from, from.AddDays(42)));
        Assert.NotNull(ScheduleCalendarRules.Check(from, from.AddDays(50)));
        Assert.NotNull(ScheduleCalendarRules.Check(from, from));
    }
}

[Collection(nameof(CloudCollection))]
public class ScheduleCalendarTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<ScheduleCalendar> CalendarAsync(HttpClient user, DateTimeOffset from, DateTimeOffset to) =>
        ReadAsync<ScheduleCalendar>(user.GetAsync($"/api/schedules/calendar?from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}"));

    private Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(now, CancellationToken.None);

    [Fact]
    public async Task Le_calendrier_montre_les_fois_a_venir_une_fois_sautee_puis_ce_qu_il_en_a_ete()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place, null)));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Capabilities, new[] { "switch" })));
        foreach (var state in new[] { "on", "off" })
            (await user.PostAsJsonAsync($"/api/devices/{access.DeviceId}/schedules",
                new ScheduleRequest("switch", new() { ["state"] = state }, null, "1234567", "22:00", "Europe/Paris"), Json)).EnsureSuccessStatusCode();

        var now = DateTimeOffset.UtcNow;
        var first = await CalendarAsync(user, now, now.AddDays(3));
        Assert.Equal(2, first.Schedules.Count);
        Assert.Equal(6, first.Times.Count);
        // Allumer et éteindre à la même minute : chacune le dit de l'autre.
        Assert.All(first.Times, t => Assert.Equal((CalendarState.Coming, true), (t.State, t.ConflictWith is not null)));

        // Sauter la prochaine fois de la première ; une heure qui n'en est pas une est refusée.
        var (on, next) = (first.Times[0].ScheduleId, first.Times[0].At);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync($"/api/schedules/{on}/skip", new SkipRequest(next.AddMinutes(1)))).StatusCode);
        (await user.PostAsJsonAsync($"/api/schedules/{on}/skip", new SkipRequest(next))).EnsureSuccessStatusCode();
        var skipping = await CalendarAsync(user, now, now.AddDays(3));
        Assert.Equal(CalendarState.Skip, skipping.Times.Single(t => t.ScheduleId == on && t.At == next).State);
        Assert.Null(skipping.Times.Single(t => t.ScheduleId != on && t.At == next).ConflictWith);

        // L'heure venue : sautée pour l'une ; l'autre, hors ligne dix minutes plus tard.
        await RunAsync(next.AddSeconds(5));
        await RunAsync(next.AddMinutes(11));
        var after = await CalendarAsync(user, now, now.AddDays(3));
        Assert.Equal(CalendarState.Skipped, after.Times.Single(t => t.ScheduleId == on && t.At == next).State);
        Assert.Equal(CalendarState.Offline, after.Times.Single(t => t.ScheduleId != on && t.At == next).State);
        Assert.Null(after.Schedules.Single(s => s.Id == on).SkipAt);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.GetAsync($"/api/schedules/calendar?from={Uri.EscapeDataString(now.ToString("O"))}&to={Uri.EscapeDataString(now.AddDays(60).ToString("O"))}")).StatusCode);

        // Un autre compte n'y voit rien.
        Assert.Empty((await CalendarAsync(await cloud.NewUserAsync(), now, now.AddDays(3))).Times);
    }
}
