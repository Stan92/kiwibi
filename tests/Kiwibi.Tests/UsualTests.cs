using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Dashboard;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiwibi.Tests;

public class UsualRuleTests
{
    [Theory]
    [InlineData(25.6, 27, Comparison.Above)]
    [InlineData(25.4, 27, null)]     // une valeur dans la marge suffit
    [InlineData(15, 18.4, Comparison.Below)]
    [InlineData(15, 18.6, null)]
    [InlineData(15, 27, null)]
    public void Une_sortie_se_remarque_si_toute_l_heure_est_au_dela_de_la_marge(double lowest, double highest, Comparison? side) =>
        Assert.Equal(side, UsualValues.Leaves(lowest, highest, 20, 24, 1.5));

    [Theory]
    [InlineData(24.1, true)]
    [InlineData(24, false)]
    public void Elle_dure_jusqu_au_retour_dans_la_zone(double latest, bool stays) => Assert.Equal(stays, UsualValues.Stays(Comparison.Above, latest, 20, 24));

    [Fact]
    public void Seules_la_temperature_et_l_humidite_sont_suivies()
    {
        Assert.NotNull(UsualValues.Margin("temperature.outside"));
        Assert.NotNull(UsualValues.Margin("humidity"));
        Assert.All(["light", "noise", "battery", "temperatures"], metric => Assert.Null(UsualValues.Margin(metric)));
    }
}

/// <summary>La zone habituelle, calculée la nuit, et ce qui en sort.</summary>
[Collection(nameof(CloudCollection))]
public class UsualTests(CloudFixture cloud)
{
    /// <summary>Le début d'une heure passée : chaque essai choisit ce qui s'y mesure ensuite.</summary>
    private static readonly DateTimeOffset Start = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-1).AddHours(12), TimeSpan.Zero);

    private async Task<(HttpClient User, string Device)> HomeAsync()
    {
        var user = await cloud.NewUserAsync();
        async Task<T> CreateAsync<T>(string url, object body) => (await (await user.PostAsJsonAsync(url, body)).Content.ReadFromJsonAsync<T>())!;
        var place = await CreateAsync<PlaceView>("/api/places", new PlaceRequest("Maison", null));
        return (user, (await CreateAsync<DeviceKeyView>("/api/devices", new DeviceRequest("Cave", place.Id, null))).DeviceId);
    }

    /// <summary>Une valeur toutes les dix minutes : 20 °C la nuit, 24 °C de midi à minuit (UTC), à un demi-degré près.</summary>
    private Task PastAsync(string device, int days, string metric = "temperature") => cloud.QueryAsync(async db =>
    {
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "Value", "ReceivedAt")
            SELECT "AccountId", "Id", md5(t::text), {metric}, t, CASE WHEN extract(hour FROM t AT TIME ZONE 'UTC') >= 12 THEN 24 ELSE 20 END + 0.5 * sin(extract(epoch FROM t)), t
            FROM "Devices", generate_series({Start.AddDays(-days)}::timestamptz, {Start.AddMinutes(-10)}::timestamptz, interval '10 minutes') t WHERE "Id" = {device}
            """);
        return await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") SELECT "AccountId", "Id", {metric}, 24, {Start} FROM "Devices" WHERE "Id" = {device}
            """);
    });

    private Task MeasureAsync(string device, double value, params int[] minutes) => cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "Value", "ReceivedAt")
        SELECT "AccountId", "Id", 'm' || n, 'temperature', {Start}::timestamptz + n * interval '1 minute', {value}, now() FROM "Devices", unnest({minutes}) n WHERE "Id" = {device}
        """));

    /// <summary>Un guetteur neuf, qui refait le calcul de la nuit.</summary>
    private async Task<UsualWatcher> NightAsync()
    {
        await cloud.QueryAsync(db => db.UsualRanges.IgnoreQueryFilters().ExecuteDeleteAsync());
        var watcher = new UsualWatcher(cloud.Services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<UsualWatcher>.Instance);
        await watcher.RunAsync(Start, CancellationToken.None);
        return watcher;
    }

    private static async Task<List<UsualRangeView>> RangesAsync(HttpClient user, string device, string metric = "temperature") =>
        (await user.GetFromJsonAsync<List<UsualRangeView>>($"/api/devices/{device}/usual?metric={metric}"))!;

    private Task<List<UnusualValue>> UnusualAsync(string device) =>
        cloud.QueryAsync(db => db.UnusualValues.IgnoreQueryFilters().AsNoTracking().Where(u => u.DeviceId == device).OrderBy(u => u.Since).ToListAsync());

    [Fact]
    public async Task La_zone_suit_l_heure_du_jour_et_demande_quatorze_jours()
    {
        var (user, device) = await HomeAsync();
        var (other, young) = await HomeAsync();
        await PastAsync(device, 20);
        await PastAsync(device, 20, "light");
        await PastAsync(young, 13);
        await NightAsync();

        var ranges = await RangesAsync(user, device);
        Assert.Equal(Enumerable.Range(0, 24), ranges.Select(r => r.Hour));
        Assert.InRange(ranges[5].Low, 19.4, 19.7);
        Assert.InRange(ranges[5].High, 20.3, 20.6);
        Assert.InRange(ranges[18].Low, 23.4, 23.7);
        // À la limite de deux moments, la zone couvre les deux : pas de marche.
        Assert.True(ranges[12] is { Low: < 21, High: > 24 });
        Assert.Empty(await RangesAsync(user, device, "light"));
        Assert.Empty(await RangesAsync(other, young));
        Assert.Empty(await RangesAsync(other, device));   // l'appareil d'un autre compte
    }

    [Fact]
    public async Task Une_sortie_se_note_apres_une_heure_une_seule_fois_puis_se_ferme()
    {
        var (_, device) = await HomeAsync();
        var (_, brief) = await HomeAsync();
        await PastAsync(device, 20);
        await PastAsync(brief, 20);
        var watcher = await NightAsync();
        Task RunAsync(int minute) => watcher.RunAsync(Start.AddMinutes(minute), CancellationToken.None);

        await MeasureAsync(device, 30, 5, 20, 35, 50, 60, 75);
        await MeasureAsync(brief, 30, 40, 50, 60);
        await MeasureAsync(brief, 24, 5, 20);
        await RunAsync(30);
        Assert.Empty(await UnusualAsync(device));   // les valeurs d'avant midi sont encore dans l'heure
        await RunAsync(62);
        await RunAsync(76);
        var one = Assert.Single(await UnusualAsync(device));
        Assert.Equal((Comparison.Above, 30, null), (one.Side, one.Value, one.EndedAt));
        Assert.Empty(await UnusualAsync(brief));

        await MeasureAsync(device, 24, 85);
        await RunAsync(86);
        Assert.NotNull(Assert.Single(await UnusualAsync(device)).EndedAt);
    }

    [Fact]
    public async Task Une_carte_qui_se_tait_ne_reste_pas_inhabituelle()
    {
        var (_, device) = await HomeAsync();
        await PastAsync(device, 20);
        var watcher = await NightAsync();
        await MeasureAsync(device, 10, 5, 20, 35, 50, 60);
        await watcher.RunAsync(Start.AddMinutes(62), CancellationToken.None);
        Assert.Equal(Comparison.Below, Assert.Single(await UnusualAsync(device)).Side);
        await watcher.RunAsync(Start.AddMinutes(90), CancellationToken.None);
        Assert.NotNull(Assert.Single(await UnusualAsync(device)).EndedAt);
    }

    private Task<Guid> NoteAsync(string device, string metric, double value, double low, double high, Comparison side = Comparison.Above) => cloud.QueryAsync(async db =>
    {
        var id = Guid.CreateVersion7();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "UnusualValues" ("Id", "AccountId", "DeviceId", "Metric", "Side", "Since", "Value", "Low", "High")
            SELECT {id}, "AccountId", "Id", {metric}, {side.ToString()}, now(), {value}, {low}, {high} FROM "Devices" WHERE "Id" = {device}
            """);
        return id;
    });

    private static async Task<List<UnusualView>> HomeOf(HttpClient user) => (await user.GetFromJsonAsync<DashboardView>("/api/dashboard", Json))!.Unusual;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    [Fact]
    public async Task L_accueil_montre_le_plus_inhabituel_d_abord_et_l_oublie_une_semaine_si_c_est_normal()
    {
        var (user, device) = await HomeAsync();
        var (other, _) = await HomeAsync();
        var warm = await NoteAsync(device, "temperature", 24.2, 17.2, 19.4);
        await NoteAsync(device, "humidity", 90, 50.6, 60, Comparison.Above);
        await NoteAsync(device, "temperature.outside", -8, 2.2, 6, Comparison.Below);

        var seen = await HomeOf(user);
        Assert.Equal(["temperature.outside", "humidity", "temperature"], seen.Select(u => u.Metric));
        Assert.Equal([0, 65, 21], seen.Select(u => u.Notice));   // au-delà de la marge, arrondi du côté qui préviendrait le moins
        Assert.Empty(await HomeOf(other));

        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await other.PostAsync($"/api/unusual/{warm}/normal", null)).StatusCode);
        (await user.PostAsync($"/api/unusual/{warm}/normal", null)).EnsureSuccessStatusCode();
        Assert.Equal(["temperature.outside", "humidity"], (await HomeOf(user)).Select(u => u.Metric));

        // Elle revient, puis ressort dans la semaine : toujours rien à en dire. Une semaine après, si.
        await cloud.QueryAsync(db => db.UnusualValues.IgnoreQueryFilters().Where(u => u.Id == warm).ExecuteUpdateAsync(s => s.SetProperty(u => u.EndedAt, DateTimeOffset.UtcNow)));
        await NoteAsync(device, "temperature", 25, 17.2, 19.4);
        Assert.Equal(2, (await HomeOf(user)).Count);
        await cloud.QueryAsync(db => db.UnusualValues.IgnoreQueryFilters().Where(u => u.Id == warm).ExecuteUpdateAsync(s => s.SetProperty(u => u.NormalUntil, DateTimeOffset.UtcNow)));
        Assert.Equal(3, (await HomeOf(user)).Count);
    }

    [Fact]
    public async Task Une_alerte_en_cours_sur_la_meme_mesure_suffit()
    {
        var (user, device) = await HomeAsync();
        await NoteAsync(device, "temperature", 24.2, 17.2, 19.4);
        await NoteAsync(device, "humidity", 90, 50, 60);
        await cloud.AsAccountOfAsync(device, db =>
        {
            var now = DateTimeOffset.UtcNow;
            var rule = new AlertRule { Name = "Trop chaud", DeviceId = device, Kind = AlertKind.Measure, Signal = "temperature", Comparison = Comparison.Above, Threshold = 21, CreatedAt = now };
            db.AlertRules.Add(rule);
            db.Alerts.Add(new Alert { RuleId = rule.Id, DeviceId = device, Since = now, OpenedAt = now, Value = 24.2, LastAt = now, Count = 1 });
            return db.SaveChangesAsync();
        });
        Assert.Equal("humidity", Assert.Single(await HomeOf(user)).Metric);
    }
}
