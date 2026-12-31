using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Fleet;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class FleetTests(CloudFixture cloud)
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

    private async Task<(HttpClient User, PlaceView Place, DeviceKeyView Access)> CardAsync(string name = "Lampe")
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null)));
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place.Id, null)));
        return (user, place, access);
    }

    /// <summary>Des passages hors ligne puis en ligne, écrits directement au journal, il y a quelques heures.</summary>
    private Task CutsAsync(string device, int count) => cloud.QueryAsync(async db =>
    {
        var account = await db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).Select(d => d.AccountId).SingleAsync();
        var start = DateTimeOffset.UtcNow.AddHours(-6);
        for (var i = 0; i < count; i++)
        {
            var off = start.AddMinutes(i * 10);
            var on = off.AddMinutes(1);
            await db.Database.ExecuteSqlAsync($$"""
                INSERT INTO "Events" ("Id", "AccountId", "DeviceId", "Type", "Data", "At")
                VALUES ({{Guid.CreateVersion7()}}, {{account}}, {{device}}, 'Offline', '{}'::jsonb, {{off}}),
                       ({{Guid.CreateVersion7()}}, {{account}}, {{device}}, 'Online', '{}'::jsonb, {{on}})
                """);
        }
        return 0;
    });

    private Task SetAsync(string device, string? version, string? model, string? sdk = FleetHealth.LatestSdk) => cloud.QueryAsync(db =>
        db.Database.ExecuteSqlAsync($"""
            UPDATE "Devices" SET "Version" = {version}, "Sdk" = {sdk},
                "Contract" = CASE WHEN {model}::text IS NULL THEN NULL ELSE jsonb_build_object('model', {model}::text, 'name', 'Essai') END
            WHERE "Id" = {device}
            """));

    [Fact]
    public async Task Les_coupures_la_batterie_et_l_absence_se_voient_et_une_carte_jamais_vue_ne_compte_pas()
    {
        var (user, place, access) = await CardAsync();
        var never = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Jamais branchée", place.Id, null)));
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await ReadAsync<FleetView>(user.GetAsync("/api/fleet"))).Devices.Length == 1, "la carte en ligne");
        await SetAsync(access.DeviceId, "1.0.0", null);

        var good = Assert.Single((await ReadAsync<FleetView>(user.GetAsync("/api/fleet"))).Devices);
        Assert.Equal((access.DeviceId, FleetState.Good, 0), (good.Id, good.State, good.CutsWeek));
        Assert.DoesNotContain(never.DeviceId, (await ReadAsync<FleetView>(user.GetAsync("/api/fleet"))).Devices.Select(d => d.Id));

        // Vue depuis trois jours : la part en ligne se calcule.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.FirstSeenAt, DateTimeOffset.UtcNow.AddDays(-3))));
        await CutsAsync(access.DeviceId, 5);
        var cut = Assert.Single((await ReadAsync<FleetView>(user.GetAsync("/api/fleet"))).Devices);
        Assert.Equal((FleetState.Watch, 5, 5), (cut.State, cut.CutsDay, cut.CutsWeek));
        Assert.Contains(FleetReason.Cuts, cut.Reasons);
        Assert.True(cut.OnlineShare is > 0.9 and < 1, $"{cut.OnlineShare}");

        await card.MeasureAsync(new() { ["battery"] = 12 });
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<FleetView>(user.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices.Single().Battery == 12, "la batterie");
        var low = Assert.Single((await ReadAsync<FleetView>(user.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices);
        Assert.Equal(FleetState.Problem, low.State);
        Assert.Equal([FleetReason.Cuts, FleetReason.LowBattery], low.Reasons);

        // Partie depuis deux jours : absente.
        await card.DisconnectAsync();
        // Le serveur note lui-même la déconnexion (heure comprise) : l'attendre avant de la vieillir.
        await CloudFixture.UntilAsync(async () =>
            !(await ReadAsync<FleetView>(user.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices.Single().Online, "la déconnexion");
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, false).SetProperty(d => d.LastSeenAt, DateTimeOffset.UtcNow.AddDays(-2))));
        Assert.Contains(FleetReason.Absent, (await ReadAsync<FleetView>(user.GetAsync("/api/fleet"))).Devices.Single().Reasons);
    }

    [Fact]
    public async Task Les_plantages_et_le_signal_Wi_Fi_annonces_par_la_carte_se_voient()
    {
        var (boss, _, access) = await CardAsync();
        await using var card = cloud.Connectable(access);
        card.Health = new DeviceHealth(-82, 600, 40000);
        await card.ConnectAsync();
        await card.ReportAsync(Restarts.Event, new() { [Restarts.Reason] = "power_on" });
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<FleetView>(boss.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices.SingleOrDefault()?.LastRestart == "power_on",
            "le démarrage");
        var weak = (await ReadAsync<FleetView>(boss.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices.Single();
        Assert.Equal((-82, FleetState.Watch, 0), (weak.Wifi, weak.State, weak.Crashes));
        Assert.Equal([FleetReason.WeakWifi], weak.Reasons);
        Assert.True(weak.StartedAt is { } started && (DateTimeOffset.UtcNow.AddMinutes(-10) - started).Duration() < TimeSpan.FromMinutes(1));

        // Trois plantages, puis un meilleur signal.
        foreach (var reason in new[] { "crash", "watchdog", "brownout" })
            await card.ReportAsync(Restarts.Event, new() { [Restarts.Reason] = reason });
        card.Health = new DeviceHealth(-60, 5, 40000);
        await card.RepeatStatusAsync();
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<FleetView>(boss.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices.SingleOrDefault() is { Crashes: 3, Wifi: -60 },
            "les plantages");
        var crashing = (await ReadAsync<FleetView>(boss.GetAsync($"/api/fleet?device={access.DeviceId}"))).Devices.Single();
        Assert.Equal([FleetReason.Crashes], crashing.Reasons);
        Assert.Equal("brownout", crashing.LastRestart);
    }

    [Fact]
    public async Task La_version_la_plus_recente_d_un_modele_vient_de_tous_les_comptes()
    {
        var model = $"essai-{Guid.NewGuid():N}"[..20];
        var (mine, _, old) = await CardAsync();
        var (theirs, _, recent) = await CardAsync();
        await using var first = cloud.Connectable(old);
        await using var second = cloud.Connectable(recent);
        await first.ConnectAsync();
        await second.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await ReadAsync<FleetView>(theirs.GetAsync("/api/fleet"))).Devices.Length == 1, "la seconde carte");
        await SetAsync(old.DeviceId, "1.2.0", model, "0.7.0");
        await SetAsync(recent.DeviceId, "1.10.0", model);

        var card = Assert.Single((await ReadAsync<FleetView>(mine.GetAsync("/api/fleet"))).Devices);
        Assert.Equal(("1.2.0", "1.10.0", "0.7.0"), (card.Version, card.NewestVersion, card.Sdk));
        Assert.Equal([FleetReason.OldProgram, FleetReason.OldSdk], card.Reasons);
        // L'autre compte ne voit que sa carte, à jour.
        var other = Assert.Single((await ReadAsync<FleetView>(theirs.GetAsync("/api/fleet"))).Devices);
        Assert.Equal((recent.DeviceId, FleetState.Good), (other.Id, other.State));
    }

    [Fact]
    public async Task Un_utilisateur_ne_voit_que_ses_lieux_et_les_seuils_changent_sur_signal()
    {
        var (boss, place, access) = await CardAsync();
        var elsewhere = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Garage", null)));
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await ReadAsync<FleetView>(boss.GetAsync("/api/fleet"))).Devices.Length == 1, "la carte");
        var user = await cloud.MemberAsync(boss, $"{Guid.NewGuid():N}@example.com", MemberRole.User, elsewhere.Id);
        Assert.Empty((await ReadAsync<FleetView>(user.GetAsync("/api/fleet"))).Devices);

        await CutsAsync(access.DeviceId, 2);
        var before = (await ReadAsync<FleetView>(boss.GetAsync("/api/fleet"))).Devices.Single();
        Assert.True(before.State == FleetState.Good, string.Join(",", before.Reasons));
        try
        {
            await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
                UPDATE "FleetLimits" SET "CutsPerDay" = 2;
                SELECT pg_notify('kiwibi_fleet', '');
                """));
            await CloudFixture.UntilAsync(async () =>
                (await ReadAsync<FleetView>(boss.GetAsync("/api/fleet"))).Thresholds.CutsPerDay == 2, "les nouveaux seuils");
            Assert.Equal(FleetState.Watch, (await ReadAsync<FleetView>(boss.GetAsync("/api/fleet"))).Devices.Single().State);
        }
        finally
        {
            await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
                UPDATE "FleetLimits" SET "CutsPerDay" = {FleetThresholds.Default.CutsPerDay};
                SELECT pg_notify('kiwibi_fleet', '');
                """));
        }
    }
}
