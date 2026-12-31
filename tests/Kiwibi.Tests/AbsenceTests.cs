using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Dashboard;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>« Pendant votre absence » : quand la carte paraît, ce qu'elle dit, et à qui.</summary>
[Collection(nameof(CloudCollection))]
public class AbsenceTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private static async Task<T> CreateAsync<T>(HttpClient user, string url, object body)
    {
        var response = await user.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<(Guid Place, string Device)> HomeAsync(HttpClient user, string place = "Maison", string device = "Porte")
    {
        var home = (await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest(place, null))).Id;
        return (home, (await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest(device, home, null))).DeviceId);
    }

    private static async Task VisitAsync(HttpClient user) =>
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync("/api/me/visits", null)).StatusCode);

    private static async Task<AbsenceView?> ReadAsync(HttpClient user)
    {
        var response = await user.GetAsync("/api/me/absence");
        return response.StatusCode == HttpStatusCode.NoContent ? null : (await response.Content.ReadFromJsonAsync<AbsenceView>(Json))!;
    }

    /// <summary>Comme si la personne était partie il y a ce nombre d'heures, puis revenait maintenant.</summary>
    private async Task ReturnAsync(HttpClient user, string email, double hours)
    {
        await VisitAsync(user);
        var left = DateTimeOffset.UtcNow.AddHours(-hours);
        Assert.Equal(1, await cloud.QueryAsync(db => db.Visits.Where(v => db.Users.Any(u => u.Id == v.UserId && u.Email == email))
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.SeenAt, left))));
        await VisitAsync(user);
    }

    private Task ReportAsync(string device, string signal, double hoursAgo, Dictionary<string, string>? data = null) =>
        cloud.AsAccountOfAsync(device, db =>
        {
            db.Events.Add(new DeviceEvent { DeviceId = device, Type = EventType.Reported, Signal = signal, Data = data ?? [], At = DateTimeOffset.UtcNow.AddHours(-hoursAgo) });
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(7, false)]
    [InlineData(9, true)]
    public async Task La_carte_parait_apres_huit_heures_et_disparait_une_fois_vue(double hours, bool shown)
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var (_, device) = await HomeAsync(user);
        await ReportAsync(device, "gas_alarm", 5);
        Assert.Null(await ReadAsync(user));   // aucune visite encore

        await ReturnAsync(user, email, hours);
        Assert.Equal(shown, await ReadAsync(user) is not null);
        // Un geste de plus ne fait pas oublier l'absence ; « Vu », si.
        await VisitAsync(user);
        Assert.Equal(shown, await ReadAsync(user) is not null);
        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync("/api/me/absence")).StatusCode);
        Assert.Null(await ReadAsync(user));
    }

    [Fact]
    public async Task Une_absence_sans_rien_ne_montre_rien_et_s_efface_le_lendemain()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var (_, device) = await HomeAsync(user);
        await ReportAsync(device, "motion", 5);        // un simple mouvement ne compte pas
        await ReportAsync(device, "gas_alarm", 30);    // avant le départ
        await ReturnAsync(user, email, 10);
        Assert.Null(await ReadAsync(user));

        await ReportAsync(device, "gas_alarm", 5);
        Assert.NotNull(await ReadAsync(user));
        await cloud.QueryAsync(db => db.Visits.Where(v => db.Users.Any(u => u.Id == v.UserId && u.Email == email))
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.BackAt, DateTimeOffset.UtcNow.AddHours(-25))));
        Assert.Null(await ReadAsync(user));
    }

    [Fact]
    public async Task Elle_dit_ce_qui_est_fini_jamais_ce_qui_dure_et_compte_le_reste()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var (place, door) = await HomeAsync(user);
        var lamp = (await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest("Lampe", place, null))).DeviceId;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == door).ExecuteUpdateAsync(s => s.SetProperty(d => d.Category, "contact")));
        var now = DateTimeOffset.UtcNow;
        await cloud.AsAccountOfAsync(door, db =>
        {
            Alert Past(AlertRule rule, double from, double? to, Guid? outage = null) => new()
            {
                RuleId = rule.Id, DeviceId = lamp, Since = now.AddHours(-from), OpenedAt = now.AddHours(-from), LastAt = now, Count = 1,
                ClosedAt = to is { } end ? now.AddHours(-end) : null, OutageId = outage,
            };
            AlertRule Rule(string name, AlertKind kind) => new() { Name = name, PlaceId = place, Kind = kind, Minutes = 5, CreatedAt = now };
            var cut = new Outage { PlaceId = place, Since = now.AddHours(-6), EndedAt = now.AddHours(-5), Devices = [door, lamp], Total = 3, Cause = OutageCause.Network };
            var (twice, lasting, together, back) = (Rule("Deux fois", AlertKind.Offline), Rule("Dure", AlertKind.Offline), Rule("Coupure", AlertKind.Offline), Rule("Revient", AlertKind.Online));
            db.Outages.AddRange(cut, new Outage { PlaceId = place, Since = now.AddHours(-2), Devices = [door, lamp], Total = 2 });
            db.AlertRules.AddRange(twice, lasting, together, back);
            db.Alerts.AddRange(Past(twice, 8, 7), Past(twice, 4, 3), Past(lasting, 9, 8), Past(lasting, 2, null), Past(together, 6, 5, cut.Id), Past(back, 5, 4));

            var scenario = new Scenario
            {
                Name = "Accueil du soir", DeviceId = door, Kind = AlertKind.Event, Signal = "motion", Steps = [new ScenarioStep(lamp, "switch", new() { ["state"] = "on" })],
                CreatedAt = now, RestartedAt = now,
            };
            var schedule = new Schedule { DeviceId = lamp, Type = "switch", Data = new() { ["state"] = "off" }, Days = "67", Time = new(22, 0), TimeZone = "Europe/Paris", CreatedAt = now };
            db.Scenarios.Add(scenario);
            db.Schedules.Add(schedule);
            db.ScenarioRuns.AddRange(
                new ScenarioRun { ScenarioId = scenario.Id, At = now.AddHours(-4), Result = ScenarioResult.Failed, Steps = [new(lamp, "switch", null, "L'appareil est hors ligne.")] },
                new ScenarioRun { ScenarioId = scenario.Id, At = now.AddHours(-3), Result = ScenarioResult.Done, Steps = [new(lamp, "switch", null, null)] });
            db.ScheduleRuns.AddRange(
                new ScheduleRun { ScheduleId = schedule.Id, At = now.AddHours(-5), Result = ScheduleResult.Offline },
                new ScheduleRun { ScheduleId = schedule.Id, At = now.AddHours(-1), Result = ScheduleResult.Held });
            return Task.CompletedTask;
        });
        foreach (var hours in new[] { 3.0, 2, 1 }) await ReportAsync(door, "motion", hours);
        await ReportAsync(lamp, "person", 2, new() { ["refuted"] = "yes" });
        await ReportAsync(lamp, "person", 1);
        await ReturnAsync(user, email, 10);

        var away = (await ReadAsync(user))!;
        var outage = Assert.Single(away.Outages);
        Assert.Equal(("Maison", OutageCause.Network, 2), (outage.PlaceName, outage.Outage.Cause, outage.Outage.Devices.Count));
        var alert = Assert.Single(away.Alerts);
        Assert.Equal(("Deux fois", 2), (alert.Alert.RuleName, alert.Times));
        Assert.Equal(new[] { ("Accueil du soir", "Lampe", 1), (null, "Lampe", 1) }, away.Failures.Select(f => (f.Scenario, f.Target, f.Times))!);
        // Cinq lignes : il reste une place. La porte, trois fois, et la seule personne pas démentie sont à égalité.
        Assert.Single(away.Events);
        Assert.Equal(1, away.Others);
        await cloud.QueryAsync(db => db.ScheduleRuns.IgnoreQueryFilters().Where(r => db.Schedules.IgnoreQueryFilters().Any(s => s.Id == r.ScheduleId && s.DeviceId == lamp)).ExecuteDeleteAsync());
        Assert.Equal([("person", 1), ("motion", 3)], (await ReadAsync(user))!.Events.OrderBy(e => e.Times).Select(e => (e.Signal, e.Times)));
    }

    [Fact]
    public async Task Chacun_a_la_sienne_avec_ses_seuls_lieux()
    {
        var boss = await cloud.NewUserAsync();
        var (home, _) = await HomeAsync(boss);
        var (_, hidden) = await HomeAsync(boss, "Bureau", "Coffre");
        await ReportAsync(hidden, "gas_alarm", 5);
        var email = NewEmail();
        var member = await cloud.MemberAsync(boss, email, MemberRole.User, home);
        await ReturnAsync(member, email, 10);
        Assert.Null(await ReadAsync(member));   // rien dans ses lieux
        Assert.Null(await ReadAsync(boss));     // elle n'est pas partie
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/me/absence")).StatusCode);
    }
}
