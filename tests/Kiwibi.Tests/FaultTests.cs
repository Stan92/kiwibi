using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Faults;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Diagnosis;
using Kiwibi.Core.Faults;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Le journal des pannes : une ligne par panne, du début à la fin, et rien pour ce que quelqu'un a voulu.</summary>
[Collection(nameof(CloudCollection))]
public class FaultTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    [Fact]
    public void Chaque_cause_de_coupure_a_son_nom_et_des_trous_qui_se_touchent_n_en_font_qu_un()
    {
        foreach (var cause in Enum.GetValues<OfflineCause>())
            if (FaultRules.Of(cause) is { } known) Assert.NotEmpty(FaultRules.Name(known).ToString());
        Assert.Null(FaultRules.Of(OfflineCause.TurnedOff));
        Assert.All(Enum.GetValues<FaultCause>(), c => Assert.NotEmpty(FaultRules.Name(c).ToString()));

        var merged = FaultRules.Merge([(_now, _now.AddHours(1)), (_now.AddHours(3), _now.AddHours(4)), (_now.AddMinutes(30), _now.AddHours(2))]);
        Assert.Equal([(_now, _now.AddHours(2)), (_now.AddHours(3), _now.AddHours(4))], merged);
    }

    private sealed record Home(HttpClient User, Guid Place, Guid Account);

    private async Task<Home> HomeAsync(string place = "Atelier")
    {
        var user = await cloud.NewUserAsync();
        var id = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest(place, null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        return new Home(user, id, await cloud.QueryAsync(db => db.Places.IgnoreQueryFilters().Where(p => p.Id == id).Select(p => p.AccountId).SingleAsync()));
    }

    /// <summary>Une carte reliée, déjà vue, en ligne ou non.</summary>
    private async Task<string> DeviceAsync(Home home, string name, bool online = true)
    {
        var id = (await (await home.User.PostAsJsonAsync("/api/devices", new DeviceRequest(name, home.Place, null))).Content.ReadFromJsonAsync<DeviceKeyView>(Json))!.DeviceId;
        await ChangeAsync(id, d => (d.Online, d.FirstSeenAt, d.LastSeenAt) = (online, _now.AddDays(-10), _now));
        return id;
    }

    private Task ChangeAsync(string id, Action<Device> change) =>
        cloud.AsAccountOfAsync(id, async db => change(await db.Devices.SingleAsync(d => d.Id == id)));

    private Task SayAsync(string id, EventType type, DateTimeOffset at, string? signal = null, params (string Key, string Value)[] data) =>
        cloud.AsAccountOfAsync(id, db =>
        {
            db.Events.Add(new DeviceEvent { DeviceId = id, Type = type, At = at, Signal = signal, Data = data.ToDictionary(d => d.Key, d => d.Value) });
            return Task.CompletedTask;
        });

    private async Task OffAsync(string id, DateTimeOffset at)
    {
        await ChangeAsync(id, d => (d.Online, d.LastSeenAt) = (false, at));
        await SayAsync(id, EventType.Offline, at);
    }

    private async Task OnAsync(string id, DateTimeOffset at, params (string, string)[] data)
    {
        await ChangeAsync(id, d => (d.Online, d.LastSeenAt) = (true, at));
        await SayAsync(id, EventType.Online, at, null, data);
    }

    /// <summary>Un passage du guetteur, pour ce compte, avec ce qui vient d'être écrit.</summary>
    private Task WatchAsync(Home home, double minutes = 1) =>
        cloud.Services.GetRequiredService<FaultWatcher>().RunAsync(DateTimeOffset.UtcNow.AddMinutes(minutes), CancellationToken.None, home.Account);

    /// <summary>Un passage rapide : le compte n'est lu que s'il vient de s'y passer quelque chose.</summary>
    private Task GlanceAsync(Home home, double minutes) =>
        cloud.Services.GetRequiredService<FaultWatcher>().RunAsync(DateTimeOffset.UtcNow.AddMinutes(minutes), CancellationToken.None, home.Account, look: false);

    private static async Task<FaultsView> ReadAsync(HttpClient user, string query = "") =>
        (await user.GetFromJsonAsync<FaultsView>($"/api/faults{query}", Json))!;

    [Fact]
    public async Task Une_coupure_est_une_seule_ligne_du_debut_a_la_fin_avec_sa_cause()
    {
        var home = await HomeAsync();
        var id = await DeviceAsync(home, "Cuve");
        await OffAsync(id, _now.AddHours(-2));
        await WatchAsync(home);
        var open = Assert.Single((await ReadAsync(home.User)).Open);
        Assert.Equal((FaultKind.Offline, null, 1, false), (open.Kind, open.EndedAt, open.Times, open.Instant));
        Assert.Equal(("Cuve", "Atelier", "Hors ligne"), (open.Devices[0].Name, open.Devices[0].PlaceName, open.Devices[0].What.ToString()));
        Assert.NotEmpty(open.Steps);
        // Un second passage n'écrit rien de plus.
        await WatchAsync(home);
        Assert.Single((await ReadAsync(home.User)).Open);

        await OnAsync(id, _now.AddHours(-1), ("last_error", "wifi_password"));
        await WatchAsync(home);
        var after = await ReadAsync(home.User);
        Assert.Empty(after.Open);
        var ended = Assert.Single(after.History.Items);
        Assert.Equal((open.Id, FaultCause.WifiPassword), (ended.Id, ended.Cause));
        Assert.Equal(60, (ended.EndedAt!.Value - ended.Since).TotalMinutes, 1);
        Assert.Empty(ended.Steps);

        // Elle recommence : « 2e fois en 7 jours ».
        await OffAsync(id, _now.AddMinutes(-20));
        await WatchAsync(home);
        Assert.Equal(2, Assert.Single((await ReadAsync(home.User)).Open).Times);

        // Une autre personne n'en voit rien.
        var stranger = await ReadAsync(await cloud.NewUserAsync(), $"?device={id}");
        Assert.Equal((0, 0), (stranger.Open.Count, stranger.History.Total));
    }

    [Fact]
    public async Task Un_retour_note_juste_avant_la_relecture_horaire_finit_la_panne_au_passage_suivant()
    {
        var home = await HomeAsync();
        var id = await DeviceAsync(home, "Cave");
        await OffAsync(id, _now.AddMinutes(-5));
        // La relecture horaire a lieu alors que le retour, trop récent, n'est pas encore lu.
        await WatchAsync(home);
        await OnAsync(id, DateTimeOffset.UtcNow);
        Assert.Single((await ReadAsync(home.User)).Open);

        await GlanceAsync(home, 2);
        var after = await ReadAsync(home.User);
        Assert.Empty(after.Open);
        Assert.Single(after.History.Items);
    }

    [Fact]
    public async Task Ce_que_quelqu_un_a_voulu_n_est_pas_une_panne()
    {
        var home = await HomeAsync();
        async Task OrderAsync(string id, string type, DateTimeOffset at) => await cloud.AsAccountOfAsync(id, db =>
        {
            db.Commands.Add(new DeviceCommand { DeviceId = id, Type = type, CreatedAt = at, ExpiresAt = at.AddMinutes(1), Status = CommandStatus.Done });
            return Task.CompletedTask;
        });
        var (restarted, slow, stopped, wanted, unlinked) = (await DeviceAsync(home, "Redémarrée"), await DeviceAsync(home, "Lente"), await DeviceAsync(home, "Éteinte"),
            await DeviceAsync(home, "Voulue"), await DeviceAsync(home, "Déliée"));
        // À une heure l'une de l'autre : elles ne forment pas une coupure du lieu.
        await OrderAsync(restarted, Order.Reboot, _now.AddHours(-1).AddSeconds(-5));
        await OffAsync(restarted, _now.AddHours(-1));
        await OnAsync(restarted, _now.AddHours(-1).AddMinutes(1));
        await OrderAsync(slow, Order.Reboot, _now.AddHours(-3).AddSeconds(-5));
        await OffAsync(slow, _now.AddHours(-3));
        await OnAsync(slow, _now.AddHours(-2));
        await OrderAsync(stopped, Order.Shutdown, _now.AddHours(-5).AddSeconds(-5));
        await OffAsync(stopped, _now.AddHours(-5));
        await OffAsync(wanted, _now.AddHours(-7));
        await ChangeAsync(wanted, d => d.OffExpected = true);
        await ChangeAsync(unlinked, d => d.ProtectedSecret = null);
        await OffAsync(unlinked, _now.AddHours(-9));
        await WatchAsync(home);
        var found = await ReadAsync(home.User);
        Assert.Equal(["Lente"], found.History.Items.SelectMany(f => f.Devices).Select(d => d.Name));
        Assert.DoesNotContain(found.Open.SelectMany(f => f.Devices), d => d.Name is "Voulue" or "Déliée" or "Éteinte");
    }

    [Fact]
    public async Task Trois_cartes_tombees_ensemble_ne_font_qu_une_ligne_qui_dit_le_courant()
    {
        var home = await HomeAsync();
        string[] ids = [await DeviceAsync(home, "Entrée"), await DeviceAsync(home, "Cuisine"), await DeviceAsync(home, "Salon")];
        foreach (var (id, i) in ids.Select((id, i) => (id, i))) await OffAsync(id, _now.AddHours(-3).AddSeconds(i * 20));
        await WatchAsync(home);
        var open = Assert.Single((await ReadAsync(home.User)).Open);
        Assert.Equal(["Entrée", "Cuisine", "Salon"], open.Devices.Select(d => d.Name));
        using var board = JsonDocument.Parse(await home.User.GetStringAsync("/api/dashboard"));
        Assert.Equal((1, 1), (board.RootElement.GetProperty("faults").GetProperty("count").GetInt32(), board.RootElement.GetProperty("problems").GetInt32()));

        foreach (var id in ids) await OnAsync(id, _now.AddMinutes(-5));
        await cloud.AsAccountOfAsync(ids[0], db =>
        {
            db.Outages.Add(new Outage { PlaceId = home.Place, Since = _now.AddHours(-3), EndedAt = _now.AddMinutes(-5), Devices = [.. ids], Total = 3, Cause = OutageCause.Power });
            return Task.CompletedTask;
        });
        await WatchAsync(home);
        var ended = Assert.Single((await ReadAsync(home.User)).History.Items);
        Assert.Equal((FaultCause.PowerCut, 3), (ended.Cause, ended.Devices.Count));
        // Regardée d'un seul appareil, elle ne montre que lui.
        Assert.Equal(["Salon"], Assert.Single((await ReadAsync(home.User, $"?device={ids[2]}")).History.Items).Devices.Select(d => d.Name));
    }

    [Fact]
    public async Task Redemarrages_et_commandes_sont_des_instants_et_les_filtres_choisissent()
    {
        var home = await HomeAsync();
        var id = await DeviceAsync(home, "Portail");
        await SayAsync(id, EventType.Reported, _now.AddHours(-30), "restarted", ("reason", "watchdog"));
        await SayAsync(id, EventType.Reported, _now.AddHours(-29), "restarted", ("reason", "power_on"));
        await SayAsync(id, EventType.CommandFailed, _now.AddHours(-2), null, ("command", "reboot"), ("error", "Occupée"));
        await SayAsync(id, EventType.CommandExpired, _now.AddHours(-1), null, ("command", "reboot"));
        await SayAsync(id, EventType.CommandExpired, _now.AddHours(-1), null, ("command", Order.Unlink));
        await WatchAsync(home);

        var all = (await ReadAsync(home.User)).History;
        Assert.Equal([(FaultKind.Command, FaultCause.NoAnswer), (FaultKind.Command, FaultCause.Refused), (FaultKind.Restart, FaultCause.Watchdog)], all.Items.Select(f => (f.Kind, f.Cause)));
        Assert.All(all.Items, f => Assert.True(f.Instant));
        Assert.Equal("Commande sans succès : Redémarrer", all.Items[0].Devices[0].What.ToString());
        Assert.Equal(1, (await ReadAsync(home.User, "?kind=restart")).History.Total);
        Assert.Equal(2, (await ReadAsync(home.User, $"?from={Uri.EscapeDataString(_now.AddHours(-10).ToString("o"))}")).History.Total);
        Assert.Equal(1, (await ReadAsync(home.User, $"?to={Uri.EscapeDataString(_now.AddHours(-10).ToString("o"))}")).History.Total);
        Assert.Equal(3, (await ReadAsync(home.User, $"?place={home.Place}")).History.Total);
        Assert.Equal(0, (await ReadAsync(home.User, $"?place={Guid.NewGuid()}")).History.Total);
        var second = (await ReadAsync(home.User, "?size=2&page=2")).History;
        Assert.Equal((3, 1, 2), (second.Total, second.Items.Count, second.Number));

        using var board = JsonDocument.Parse(await home.User.GetStringAsync("/api/dashboard"));
        Assert.Equal(2, board.RootElement.GetProperty("problems").GetInt32());

        // Le même journal, en fichier.
        var today = _now.ToString("yyyy-MM-dd");
        var file = await home.User.PostAsJsonAsync("/api/faults/export", new { kind = "command", from = _now.AddDays(-3).ToString("yyyy-MM-dd"), to = today, timeZone = "UTC", format = "csv" }, Json);
        Assert.True(file.IsSuccessStatusCode, await file.Content.ReadAsStringAsync());
        using (var zip = new ZipArchive(new MemoryStream(await file.Content.ReadAsByteArrayAsync())))
        using (var reader = new StreamReader(Assert.Single(zip.Entries).Open()))
        {
            var text = await reader.ReadToEndAsync();
            Assert.Equal(2, text.Split('\n').Count(l => l.Contains("Portail") && l.Contains("Commande sans succès")));
            Assert.Contains("Refusée par l'appareil", text);
        }
        var excel = await home.User.PostAsJsonAsync("/api/faults/export", new { timeZone = "UTC", format = "excel" }, Json);
        Assert.True(excel.IsSuccessStatusCode, await excel.Content.ReadAsStringAsync());
        Assert.NotEmpty(await excel.Content.ReadAsByteArrayAsync());
        var json = await home.User.PostAsJsonAsync("/api/faults/export", new { kind = "command", timeZone = "UTC", format = "json" }, Json);
        using (var zip = new ZipArchive(new MemoryStream(await json.Content.ReadAsByteArrayAsync())))
        {
            var faults = (await System.Text.Json.JsonDocument.ParseAsync(Assert.Single(zip.Entries).Open())).RootElement.GetProperty("faults").EnumerateArray().ToList();
            Assert.Equal(2, faults.Count(f => f.GetProperty("device").GetString() == "Portail" && f.GetProperty("kind").GetString() == "command" && !f.GetProperty("ongoing").GetBoolean()));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await home.User.PostAsJsonAsync("/api/faults/export", new { timeZone = "UTC", format = "pdf" }, Json)).StatusCode);
    }

    [Fact]
    public async Task Une_batterie_presque_vide_dure_jusqu_a_la_recharge()
    {
        var home = await HomeAsync();
        var id = await DeviceAsync(home, "Jardin");
        Task LevelAsync(double level, double sensor) => cloud.AsAccountOfAsync(id, async db =>
        {
            var device = await db.Devices.Include(d => d.Latest).SingleAsync(d => d.Id == id);
            device.Latest.RemoveAll(l => l.Metric == "battery");
            await db.SaveChangesAsync();
            device.Latest.Add(new LatestValue { DeviceId = id, Metric = "battery", Value = level, At = _now });
            device.Elements = [new Element("porte", "sensor", "Porte du garage", true, new() { ["battery"] = sensor.ToString(System.Globalization.CultureInfo.InvariantCulture) })];
        });
        await LevelAsync(4, 3);
        await WatchAsync(home);
        var open = (await ReadAsync(home.User)).Open;
        Assert.Equal(2, open.Count);
        Assert.All(open, f => Assert.Equal(FaultKind.Battery, f.Kind));
        Assert.Contains(open, f => f.Devices[0].Element is { } name && name.Contains("Porte du garage"));
        Assert.Contains(open, f => f.Devices[0].What.ToString()!.EndsWith("4\u00a0%"));

        // Autour du seuil, elle n'hésite pas ; remplacée, c'est fini.
        await LevelAsync(4, 100);
        await WatchAsync(home);
        var left = await ReadAsync(home.User);
        Assert.Null(Assert.Single(left.Open).Devices[0].Element);
        Assert.NotNull(Assert.Single(left.History.Items).EndedAt);
    }

    [Fact]
    public async Task Des_mesures_manquantes_font_une_panne_et_leur_arrivee_tardive_l_efface()
    {
        var home = await HomeAsync();
        var id = await DeviceAsync(home, "Chambre froide");
        Measurement At(double minute) => new() { DeviceId = id, MessageId = Guid.NewGuid().ToString("N"), Metric = "temperature", Value = 4, At = _now.AddMinutes(-minute), ReceivedAt = _now.AddHours(-1) };
        await cloud.AsAccountOfAsync(id, db =>
        {
            for (var minute = 30d * 60; minute >= 0; minute -= 5)
                if (minute is not (< 600 and > 480)) db.Measurements.Add(At(minute));
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "temperature", Value = 4, At = _now });
            return Task.CompletedTask;
        });
        await WatchAsync(home);
        var missing = Assert.Single((await ReadAsync(home.User)).History.Items);
        Assert.Equal((FaultKind.Missing, FaultCause.Unknown), (missing.Kind, missing.Cause));
        Assert.Equal("Mesures manquantes : Température", missing.Devices[0].What.ToString());
        Assert.Equal(120, (missing.EndedAt!.Value - missing.Since).TotalMinutes, 1);
        // Une heure plus tard, rien de plus.
        await WatchAsync(home, 62);
        Assert.Equal(missing.Id, Assert.Single((await ReadAsync(home.User, "?kind=missing")).History.Items).Id);

        await cloud.AsAccountOfAsync(id, db =>
        {
            for (var minute = 595d; minute > 480; minute -= 5) db.Measurements.Add(At(minute));
            return Task.CompletedTask;
        });
        await WatchAsync(home, 124);
        Assert.Equal(0, (await ReadAsync(home.User, $"?kind=missing&to={Uri.EscapeDataString(_now.AddHours(-7).ToString("o"))}")).History.Total);
    }
}
