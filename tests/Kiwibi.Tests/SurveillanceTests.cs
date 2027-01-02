using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Cameras;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Modes;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class SurveillanceRuleTests
{
    private static readonly PauseHours Week = new("12345", new(7, 0), new(22, 0)), Weekend = new("67", new(9, 0), new(1, 0));

    private static Surveillance Rule(SurveillanceRest rest = SurveillanceRest.Hours, params HouseMode[] modes) =>
        new(modes.Length == 0 ? [HouseMode.Away, HouseMode.Vacation] : modes, rest, [Week, Weekend], 2, "Europe/Paris");

    /// <summary>« 2027-01-05 10:00 » à Paris, un mardi.</summary>
    private static DateTimeOffset Paris(string at)
    {
        var (local, zone) = (DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture), TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));
        return new(local, zone.GetUtcOffset(local));
    }

    private static (HouseMode, DateTimeOffset)? In(HouseMode mode, string since = "2027-01-01 00:00") => (mode, Paris(since));

    [Theory]
    [InlineData("2027-01-05 06:59", false, "2027-01-05 07:00")]
    [InlineData("2027-01-05 07:00", true, "2027-01-05 22:00")]
    [InlineData("2027-01-05 22:00", false, "2027-01-06 07:00")]
    [InlineData("2027-01-08 23:00", false, "2027-01-09 09:00")]   // vendredi soir : samedi, 9 h
    [InlineData("2027-01-10 00:30", true, "2027-01-10 01:00")]    // commencée samedi
    [InlineData("2027-01-11 00:30", true, "2027-01-11 01:00")]    // commencée dimanche
    public void Les_heures_et_les_jours(string at, bool paused, string next)
    {
        foreach (var mode in new[] { null, In(HouseMode.Present), In(HouseMode.Night) })
        {
            Assert.Equal(paused, Rule().IsPaused(Paris(at), mode, was: false));
            Assert.Equal(Paris(next), Rule().Next(Paris(at), mode, paused));
        }
    }

    [Fact]
    public void Le_mode_l_emporte_apres_le_temps_de_sortir()
    {
        var (rule, left) = (Rule(), In(HouseMode.Away, "2027-01-05 10:00"));
        Assert.True(rule.IsPaused(Paris("2027-01-05 10:01"), left, was: true));
        Assert.Equal(Paris("2027-01-05 10:02"), rule.Next(Paris("2027-01-05 10:01"), left, paused: true));
        Assert.False(rule.IsPaused(Paris("2027-01-05 10:02"), left, was: true));
        Assert.Null(rule.Next(Paris("2027-01-05 10:02"), left, paused: false));
        // Elle surveillait déjà : partir n'ouvre pas de pause.
        Assert.False(rule.IsPaused(Paris("2027-01-05 10:00"), left, was: false));
        // La nuit, personne ne sort : elle reprend tout de suite.
        Assert.False(Rule(SurveillanceRest.Hours, HouseMode.Night).IsPaused(Paris("2027-01-05 21:00"), In(HouseMode.Night, "2027-01-05 21:00"), was: true));
    }

    [Fact]
    public void En_pause_tant_que_quelqu_un_est_la()
    {
        var rule = Rule(SurveillanceRest.Pause);
        Assert.True(rule.IsPaused(Paris("2027-01-05 03:00"), In(HouseMode.Present), was: false));
        Assert.False(rule.IsPaused(Paris("2027-01-05 03:00"), In(HouseMode.Vacation), was: false));
        // Modes éteints : personne ne pourrait lui dire que la maison est vide.
        Assert.False(rule.IsPaused(Paris("2027-01-05 03:00"), null, was: true));
        Assert.False(Rule(SurveillanceRest.Watch).IsPaused(Paris("2027-01-05 10:00"), In(HouseMode.Present), was: true));
    }

    [Fact]
    public void Les_changements_d_heure_et_les_plages_qui_se_touchent()
    {
        var night = Rule() with { Hours = [new("7", new(2, 30), new(4, 0))] };
        // Le 28 mars, 2 h 30 n'existe pas : la pause commence à 3 h 30.
        Assert.False(night.IsPaused(Paris("2027-03-28 03:10"), null, was: false));
        Assert.True(night.IsPaused(Paris("2027-03-28 03:30"), null, was: false));
        // Deux plages bout à bout n'en font qu'une, et un jour entier se dit « de 0 h à 0 h ».
        var joined = Rule() with { Hours = [new("2", new(8, 0), new(12, 0)), new("2", new(12, 0), new(18, 0))] };
        Assert.Equal(Paris("2027-01-05 18:00"), joined.Next(Paris("2027-01-05 09:00"), null, paused: true));
        var always = Rule() with { Hours = [new("1234567", new(0, 0), new(0, 0))] };
        Assert.True(always.IsPaused(Paris("2027-01-05 00:00"), null, was: false));
        Assert.Null(always.Next(Paris("2027-01-05 09:00"), null, paused: true));
    }

    [Fact]
    public void Un_reglage_impossible_est_refuse()
    {
        static bool Ok(SurveillanceRest rest, PauseHours[] hours, int leave = 2, params HouseMode[] modes) => Surveillance.Read(modes, rest, hours, leave, "Europe/Paris").Value is not null;
        Assert.True(Ok(SurveillanceRest.Hours, [Week], 0, HouseMode.Away));
        Assert.True(Ok(SurveillanceRest.Watch, []));
        Assert.False(Ok(SurveillanceRest.Hours, []));
        Assert.False(Ok(SurveillanceRest.Hours, [Week with { Days = "" }]));
        Assert.False(Ok(SurveillanceRest.Hours, [Week with { Days = "18" }]));
        Assert.False(Ok(SurveillanceRest.Hours, [.. Enumerable.Repeat(Week, 7)]));
        Assert.False(Ok(SurveillanceRest.Watch, [], 31));
        Assert.False(Ok(SurveillanceRest.Watch, [], 2, HouseMode.Present));
        Assert.Equal(Surveillance.Read([HouseMode.Away], SurveillanceRest.Hours, [Week with { Days = "54321" }], 2, "Europe/Paris").Value, Rule(SurveillanceRest.Hours, HouseMode.Away) with { Hours = [Week] });
    }
}

/// <summary>Une caméra en pause : rien n'est gardé, et rien ne s'en inquiète.</summary>
[Collection(nameof(CloudCollection))]
public class SurveillanceTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    private static readonly SurveillanceRequest Resting = new([HouseMode.Away, HouseMode.Vacation], SurveillanceRest.Hours, [new("1234567", "00:00", "00:00")], 2, "Europe/Paris");

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<(Guid Place, DeviceKeyView Key)> CameraAsync(HttpClient user, string? category = "camera")
    {
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        return (place, await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Entrée", place, null, category))));
    }

    private static async Task SetAsync(HttpClient user, string device, SurveillanceRequest asked, HttpStatusCode expected = HttpStatusCode.NoContent)
    {
        var response = await user.PutAsJsonAsync($"/api/devices/{device}/surveillance", asked, Json);
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<SurveillanceView> SeeAsync(HttpClient user, string device) => ReadAsync<SurveillanceView>(user.GetAsync($"/api/devices/{device}/surveillance"));

    private Task TickAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<SurveillanceClock>().RunAsync(now, CancellationToken.None);

    private Task<List<(EventType Type, string? Signal)>> JournalAsync(string device) => cloud.QueryAsync(async db =>
        (await db.Events.IgnoreQueryFilters().Where(e => e.DeviceId == device && e.Type != EventType.Online && e.Type != EventType.Offline).OrderBy(e => e.Id)
            .Select(e => new { e.Type, e.Signal }).ToListAsync()).Select(e => (e.Type, e.Signal)).ToList());

    [Fact]
    public async Task En_pause_ni_mouvement_ni_personne_ne_sont_gardes_sauf_la_photo_demandee()
    {
        var user = await cloud.NewUserAsync();
        var (_, key) = await CameraAsync(user);
        Assert.Equal((SurveillanceRest.Watch, null, null), (await SeeAsync(user, key.DeviceId)) is var usual ? (usual.Rest, usual.PausedSince, usual.Change) : default);
        await SetAsync(user, key.DeviceId, Resting);
        Assert.NotNull((await SeeAsync(user, key.DeviceId)).PausedSince);

        await using var camera = cloud.Connectable(key);
        await camera.ConnectAsync();
        await camera.ReportAsync("motion", messageId: "m1");
        await camera.PhotoAsync("person", new() { ["score"] = "80" }, PhotoTests.NewJpeg(), "p1");
        await camera.PhotoAsync("snapshot", [], PhotoTests.NewJpeg(), "s1");
        await CloudFixture.UntilAsync(async () => (await JournalAsync(key.DeviceId)).Contains((EventType.Reported, "snapshot")), "la photo demandée");
        Assert.Equal([(EventType.WatchPaused, null), (EventType.Reported, "snapshot")], await JournalAsync(key.DeviceId));
        Assert.Equal(1, await cloud.QueryAsync(db => db.Photos.IgnoreQueryFilters().CountAsync(p => p.DeviceId == key.DeviceId)));

        await SetAsync(user, key.DeviceId, Resting with { Rest = SurveillanceRest.Watch });
        await camera.ReportAsync("motion", messageId: "m2");
        await CloudFixture.UntilAsync(async () => (await JournalAsync(key.DeviceId)).Contains((EventType.Reported, "motion")), "le mouvement");
        Assert.Equal([(EventType.WatchPaused, null), (EventType.Reported, "snapshot"), (EventType.WatchResumed, null), (EventType.Reported, "motion")], await JournalAsync(key.DeviceId));
        var notes = await cloud.QueryAsync(db => db.SettingChanges.IgnoreQueryFilters().Where(c => c.TargetId == key.DeviceId).ToListAsync());
        Assert.Equal(2, notes.Count(n => n.Fields.Any(f => f.Field == "surveillance")));
    }

    [Fact]
    public async Task Partir_la_fait_reprendre_apres_deux_minutes_et_rentrer_la_remet_en_pause()
    {
        var user = await cloud.NewUserAsync();
        var (place, key) = await CameraAsync(user);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PutAsJsonAsync($"/api/modes/{place}/settings", new ModeSettings(true, null, null, "Europe/Paris", null, false), Json)).StatusCode);
        await SetAsync(user, key.DeviceId, Resting with { Rest = SurveillanceRest.Pause, Hours = [] });
        Assert.True(await SeeAsync(user, key.DeviceId) is { PausedSince: not null, Change: null, Mode: HouseMode.Present });

        await ReadAsync<JsonElement>(user.PostAsJsonAsync($"/api/modes/{place}", new ModeRequest(HouseMode.Away, null), Json));
        var left = await cloud.QueryAsync(db => db.PlaceModes.IgnoreQueryFilters().Where(m => m.PlaceId == place).Select(m => m.Since).SingleAsync());
        await TickAsync(left.AddSeconds(60));
        Assert.True(await SeeAsync(user, key.DeviceId) is { PausedSince: not null } view && view.Change == left.AddMinutes(2));
        await TickAsync(left.AddSeconds(121));
        Assert.Equal([(EventType.WatchPaused, null), (EventType.WatchResumed, null)], await JournalAsync(key.DeviceId));

        // Un événement gardé par la caméra pendant une coupure : c'est son heure qui compte.
        async Task<bool> AtAsync(DateTimeOffset at) => await cloud.QueryAsync(async db =>
            await CameraPauses.IsPausedAsync(db, await db.Devices.IgnoreQueryFilters().SingleAsync(d => d.Id == key.DeviceId), at, CancellationToken.None));
        Assert.False(await AtAsync(left.AddDays(-1)));       // pas encore réglée
    }

    [Fact]
    public async Task Aucun_signe_n_accuse_pas_une_camera_en_pause()
    {
        var user = await cloud.NewUserAsync();
        var (place, key) = await CameraAsync(user);
        var start = DateTimeOffset.UtcNow;
        await cloud.AsAccountOfAsync(key.DeviceId, async db =>
        {
            db.Events.Add(new DeviceEvent { DeviceId = key.DeviceId, Type = EventType.Reported, Signal = "motion", At = start.AddMinutes(-5) });
            (await db.Devices.SingleAsync(d => d.Id == key.DeviceId)).Online = true;
        });
        var rule = new AlertRuleRequest("Mamie", place, null, AlertKind.Silence, null, null, null, 240,
            Silence: new("00:00", "00:00", "Europe/Paris", [$"{key.DeviceId}/motion"], true));
        Assert.True((await user.PostAsJsonAsync("/api/alert-rules", rule, Json)).IsSuccessStatusCode);
        async Task<int> OpenAsync(DateTimeOffset now)
        {
            await cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(now, CancellationToken.None);
            return (await ReadAsync<Page<AlertView>>(user.GetAsync("/api/alerts?open=true"))).Total;
        }
        await SetAsync(user, key.DeviceId, Resting);
        Assert.Equal(0, await OpenAsync(start.AddHours(6)));

        // À la reprise, quatre heures pleines avant de s'inquiéter.
        await cloud.AsAccountOfAsync(key.DeviceId, async db => (await db.Devices.SingleAsync(d => d.Id == key.DeviceId)).Surveillance = null);
        await TickAsync(start.AddHours(8));
        Assert.Equal(0, await OpenAsync(start.AddHours(11)));
        Assert.Equal(1, await OpenAsync(start.AddHours(12.1)));
    }

    [Fact]
    public async Task Seuls_les_administrateurs_la_reglent_et_seulement_pour_une_camera()
    {
        var user = await cloud.NewUserAsync();
        var (place, key) = await CameraAsync(user);
        var guest = await cloud.MemberAsync(user, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        Assert.Equal(SurveillanceRest.Watch, (await SeeAsync(guest, key.DeviceId)).Rest);
        await SetAsync(guest, key.DeviceId, Resting, HttpStatusCode.Forbidden);
        await SetAsync(await cloud.NewUserAsync(), key.DeviceId, Resting, HttpStatusCode.NotFound);
        await SetAsync(user, key.DeviceId, Resting with { Hours = [new("1", "25:00", "08:00")] }, HttpStatusCode.BadRequest);
        await SetAsync(user, key.DeviceId, Resting with { Hours = [] }, HttpStatusCode.BadRequest);
        var (_, lamp) = await CameraAsync(user, "light");
        Assert.Equal(HttpStatusCode.NoContent, (await user.GetAsync($"/api/devices/{lamp.DeviceId}/surveillance")).StatusCode);
        await SetAsync(user, lamp.DeviceId, Resting, HttpStatusCode.NotFound);
    }
}
