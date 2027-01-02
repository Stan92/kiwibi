using System.Buffers;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Simulator;
using MQTTnet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class AlertRuleTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static DateTimeOffset At(string local) => new(DateTime.Parse(local), Paris.GetUtcOffset(DateTime.Parse(local)));

    [Theory]
    [InlineData("2026-12-17 15:00", "22:00", "07:00", "2026-12-17 15:00")]   // en journée : tout de suite
    [InlineData("2026-12-17 23:30", "22:00", "07:00", "2026-12-18 07:00")]   // le soir : demain matin
    [InlineData("2026-12-18 03:00", "22:00", "07:00", "2026-12-18 07:00")]   // la nuit : ce matin
    [InlineData("2026-12-18 07:00", "22:00", "07:00", "2026-12-18 07:00")]   // la fin n'en fait plus partie
    [InlineData("2026-12-17 13:30", "13:00", "14:00", "2026-12-17 14:00")]   // une sieste
    [InlineData("2026-12-17 13:30", "13:00", "13:00", "2026-12-17 13:30")]   // début égal à la fin : aucune
    public void Les_heures_calmes_retardent_jusqu_a_leur_fin(string now, string from, string to, string expected) =>
        Assert.Equal(At(expected), QuietHours.NextAllowed(At(now), TimeOnly.Parse(from), TimeOnly.Parse(to), Paris));

    [Fact]
    public void Sans_heures_calmes_on_previent_tout_de_suite() =>
        Assert.Equal(At("2026-12-17 23:30"), QuietHours.NextAllowed(At("2026-12-17 23:30"), null, null, Paris));

    [Fact]
    public void Les_heures_calmes_sont_celles_de_la_personne()
    {
        // 23 h 30 à Paris, c'est 17 h 30 à New York : là-bas, ce n'est pas la nuit.
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        Assert.Equal(At("2026-12-17 23:30"), QuietHours.NextAllowed(At("2026-12-17 23:30"), new(22, 0), new(7, 0), newYork));
    }

    [Theory]
    [InlineData(Comparison.Above, 30.1, 30, true)]
    [InlineData(Comparison.Above, 30, 30, false)]
    [InlineData(Comparison.Below, 4.9, 5, true)]
    [InlineData(Comparison.Below, 5, 5, false)]
    public void Un_seuil_est_depasse_seulement_au_dela(Comparison comparison, double value, double threshold, bool passed) =>
        Assert.Equal(passed, comparison.Passed(value, threshold));
}

/// <summary>Les règles, les alertes qu'elles ouvrent et ferment, et les e-mails.</summary>
[Collection(nameof(CloudCollection))]
public partial class AlertTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending) =>
        Assert.Equal(expected, (await sending).StatusCode);

    private static async Task<Guid> PlaceAsync(HttpClient user, string name = "Maison") =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name = "Cave") =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));

    private static Task<HttpResponseMessage> SaveAsync(HttpClient user, AlertRuleRequest rule) =>
        user.PostAsJsonAsync("/api/alert-rules", rule, Json);

    private static async Task RuleAsync(HttpClient user, AlertRuleRequest rule) =>
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, rule));

    private static async Task<List<AlertView>> AlertsAsync(HttpClient user, bool open = false) =>
        (await ReadAsync<Page<AlertView>>(user.GetAsync($"/api/alerts?open={open}"))).Items;

    private static Task<int> OpenAsync(HttpClient user) => ReadAsync<int>(user.GetAsync("/api/alerts/open"));

    /// <summary>Le dernier e-mail d'alerte reçu : une invitation n'en est pas un.</summary>
    private Written? AlertTo(string email) => cloud.Mails.LastTo(email) is { } mail && mail.Subject.StartsWith("Alerte") ? mail : null;

    private static (string?, string?, string, bool) Hours(AlertPreferenceView view) => (view.QuietFrom, view.QuietTo, view.TimeZone, view.UrgentAnytime);

    private Task RunAsync(DateTimeOffset now) =>
        cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(now, CancellationToken.None);

    private static Task<bool> OnlineAsync(HttpClient user, string device) => Task.Run(async () =>
        (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{device}"))).Online);

    [Fact]
    public async Task Un_appareil_hors_ligne_assez_longtemps_ouvre_une_alerte_puis_la_ferme_a_son_retour()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place);
        await RuleAsync(user, new("Cave muette", place, null, AlertKind.Offline, null, null, null, 5));

        // Jamais vu : pas encore installé, ce n'est pas une panne.
        await RunAsync(DateTimeOffset.UtcNow.AddHours(1));
        Assert.Empty(await AlertsAsync(user));

        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le passage en ligne");
        await device.DisconnectAsync();
        await CloudFixture.UntilAsync(async () => !await OnlineAsync(user, access.DeviceId), "le passage hors ligne");

        // Une coupure courte ne prévient personne.
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(2));
        Assert.Empty(await AlertsAsync(user));
        Assert.Equal(0, await OpenAsync(user));
        Assert.Null(AlertTo(email));

        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(6));
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal(("Cave muette", AlertKind.Offline, access.DeviceId, "Cave", "Maison"),
            (alert.RuleName, alert.Kind, alert.DeviceId, alert.DeviceName, alert.PlaceName));
        Assert.Equal(1, await OpenAsync(user));

        var mail = AlertTo(email)!;
        Assert.Equal("Alerte : Cave muette", mail.Subject);
        Assert.Equal("Cave, Maison", mail.Content.Paragraphs[0]);
        Assert.Contains("ne donne plus de nouvelles", mail.Content.Paragraphs[1]);
        Assert.EndsWith("/alerts", mail.Content.Button!.Url);

        // Tant que le problème dure, on ne prévient qu'une fois.
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(30));
        Assert.Single(await AlertsAsync(user));
        Assert.Equal(1, await cloud.QueryAsync(db => db.Alerts.IgnoreQueryFilters().CountAsync(a => a.DeviceId == access.DeviceId)));

        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le retour en ligne");
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(31));
        Assert.NotNull(Assert.Single(await AlertsAsync(user)).ClosedAt);
        Assert.Equal(0, await OpenAsync(user));
    }

    private async Task<(HttpClient User, string Email, SimulatedDevice Card, string Id)> MeasuringAsync(int minutes)
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var access = await DeviceAsync(user, await PlaceAsync(user), "Chambre froide");
        await RuleAsync(user, new("Trop chaud", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 8, minutes));
        // La règle existait avant la coupure.
        await cloud.QueryAsync(db => db.AlertRules.IgnoreQueryFilters().Where(r => r.DeviceId == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedAt, DateTimeOffset.UtcNow.AddDays(-1))));
        var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le passage en ligne");
        return (user, email, card, access.DeviceId);
    }

    private Task StoredAsync(string device, int count) => CloudFixture.UntilAsync(
        async () => await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters().CountAsync(m => m.DeviceId == device)) >= count, "les mesures rangées");

    [Fact]
    public async Task Une_pointe_revenue_a_la_normale_entre_deux_passages_previent_une_fois()
    {
        var (user, email, card, id) = await MeasuringAsync(0);
        await using var _ = card;
        var now = DateTimeOffset.UtcNow;
        await card.MeasureAsync(new() { ["temperature"] = 9.2 }, at: now.AddSeconds(-20));
        await card.MeasureAsync(new() { ["temperature"] = 4.1 }, at: now.AddSeconds(-10));
        await StoredAsync(id, 2);
        await RunAsync(now.AddSeconds(5));
        var alert = Assert.Single(await AlertsAsync(user));
        Assert.Equal((9.2, alert.OpenedAt), (alert.Value, alert.ClosedAt));
        var mail = AlertTo(email)!;
        Assert.Contains("montée un instant à 9,2", mail.Content.Paragraphs[1]);
        Assert.Equal(2, mail.Content.Paragraphs.Length);

        // La même, revue au passage suivant, ou une autre juste après : rien de plus.
        await card.MeasureAsync(new() { ["temperature"] = 9.6 }, at: now);
        await card.MeasureAsync(new() { ["temperature"] = 4 }, at: now.AddSeconds(1));
        await StoredAsync(id, 4);
        await RunAsync(now.AddSeconds(15));
        await RunAsync(now.AddSeconds(25));
        Assert.Equal(9.6, Assert.Single(await AlertsAsync(user)).Value);
    }

    [Fact]
    public async Task Une_pointe_ne_previent_pas_une_regle_qui_attend_que_ca_dure()
    {
        var (user, _, card, id) = await MeasuringAsync(10);
        await using var _ = card;
        await card.MeasureAsync(new() { ["temperature"] = 9.2 }, at: DateTimeOffset.UtcNow.AddSeconds(-20));
        await card.MeasureAsync(new() { ["temperature"] = 4.1 });
        await StoredAsync(id, 2);
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await AlertsAsync(user));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public async Task Apres_une_coupure_un_seul_message_dit_ce_qui_s_est_passe(int minutes)
    {
        var (user, email, card, id) = await MeasuringAsync(minutes);
        await using var _ = card;
        var start = DateTimeOffset.UtcNow.AddHours(-6);
        double[] night = [4, 9, 11.3, 9, 5, 4, 4, 4, 4, 4, 4, 9, 9, 9, 4, 4];
        for (var i = 0; i < night.Length; i++) await card.MeasureAsync(new() { ["temperature"] = night[i] }, at: start.AddMinutes(5 * i));
        await StoredAsync(id, night.Length);

        // D'autres peuvent encore arriver : rien n'est conclu.
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await AlertsAsync(user));

        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(2));
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(3));
        var alerts = await AlertsAsync(user);
        Assert.Equal(2, alerts.Count);
        var longest = alerts.Single(a => a.Value == 11.3);
        Assert.Equal((start.AddMinutes(5), start.AddMinutes(20)), (longest.Since, longest.ClosedAt!.Value), new Near());
        Assert.Equal(0, await OpenAsync(user));
        Assert.Single(cloud.Mails.AllTo(email), m => m.Subject.StartsWith("Alerte"));
        Assert.Contains("jusqu'à 11,3", AlertTo(email)!.Content.Paragraphs[1]);
        Assert.Contains("C'est arrivé 2 fois", AlertTo(email)!.Content.Paragraphs[1]);
        Assert.False(await cloud.QueryAsync(db => db.LateReadings.IgnoreQueryFilters().AnyAsync(l => l.DeviceId == id)));
        await CloudFixture.UntilAsync(async () => await cloud.QueryAsync(db => db.ReadingHours.IgnoreQueryFilters().Where(h => h.DeviceId == id).SumAsync(h => h.Late)) == night.Length, "le compte des mesures en retard");
    }

    [Fact]
    public async Task Apres_une_coupure_ce_qui_dure_encore_s_ouvre_avec_son_vrai_debut()
    {
        var (user, _, card, id) = await MeasuringAsync(30);
        await using var _ = card;
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        for (var i = 0; i < 13; i++) await card.MeasureAsync(new() { ["temperature"] = i < 2 ? 4 : 9 }, at: start.AddMinutes(5 * i));
        await StoredAsync(id, 13);
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(2));
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal((start.AddMinutes(10), start.AddMinutes(10)), (alert.Since, alert.Since), new Near());
    }

    private sealed class Near : IEqualityComparer<(DateTimeOffset, DateTimeOffset)>
    {
        public bool Equals((DateTimeOffset, DateTimeOffset) a, (DateTimeOffset, DateTimeOffset) b) =>
            (a.Item1 - b.Item1).Duration() < TimeSpan.FromMilliseconds(5) && (a.Item2 - b.Item2).Duration() < TimeSpan.FromMilliseconds(5);
        public int GetHashCode((DateTimeOffset, DateTimeOffset) x) => 0;
    }

    [Fact]
    public async Task Un_appareil_qui_arrive_en_ligne_previent_puis_l_alerte_se_ferme_seule()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place);
        await RuleAsync(user, new("Cave de retour", place, null, AlertKind.Online, null, null, null, 0));
        // Une durée d'absence hors limites est refusée.
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, new("Trop", place, null, AlertKind.Online, null, null, null, 2000)));

        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await AlertsAsync(user));

        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le passage en ligne");
        await RunAsync(DateTimeOffset.UtcNow);
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal(("Cave de retour", AlertKind.Online, access.DeviceId), (alert.RuleName, alert.Kind, alert.DeviceId));
        var mail = AlertTo(email)!;
        Assert.Equal("Alerte : Cave de retour", mail.Subject);
        Assert.Contains("est en ligne depuis", mail.Content.Paragraphs[1]);

        // Sans nouveau retour, l'alerte se ferme d'elle-même.
        await RunAsync(DateTimeOffset.UtcNow + AlertWatcher.EventHold + TimeSpan.FromMinutes(1));
        Assert.NotNull(Assert.Single(await AlertsAsync(user)).ClosedAt);
        Assert.Equal(0, await OpenAsync(user));
    }

    [Fact]
    public async Task Redemarrer_Kiwibi_n_annonce_pas_le_retour_des_cartes_restees_reliees()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le passage en ligne");
        await RuleAsync(user, new("De retour", place, null, AlertKind.Online, null, null, null, 0));

        // L'état que Mosquitto garde, et qu'il redonne à Kiwibi quand celui-ci redémarre.
        var (settings, topics) = (cloud.Services.GetRequiredService<MqttSettings>(), cloud.Services.GetRequiredService<Topics>());
        var address = topics.Status(access.DeviceId);
        var kept = new TaskCompletionSource<byte[]>();
        using var reader = new MqttClientFactory().CreateMqttClient();
        reader.ApplicationMessageReceivedAsync += args => { kept.TrySetResult(args.ApplicationMessage.Payload.ToArray()); return Task.CompletedTask; };
        await reader.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer(settings.Host, settings.Port).WithCredentials(settings.Username, settings.Password).Build());
        await reader.SubscribeAsync(address);
        var payload = await kept.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Comme au démarrage : tout le monde est tenu pour hors ligne, puis chacun redit son état.
        async Task<int> RestartAsync(bool retained, TimeSpan silent)
        {
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, false).SetProperty(d => d.LastSeenAt, DateTimeOffset.UtcNow - silent)));
            await cloud.Services.GetRequiredService<MessageStore>().StoreAsync(
                [new Incoming(topics.Parse(address)!, address, payload, retained, DateTimeOffset.UtcNow)], (_, _, _) => Task.FromResult(true), CancellationToken.None);
            Assert.True(await OnlineAsync(user, access.DeviceId));
            await RunAsync(DateTimeOffset.UtcNow);
            return (await AlertsAsync(user)).Count;
        }

        Assert.Equal(0, await RestartAsync(retained: true, TimeSpan.FromHours(1)));
        // Mosquitto a redémarré aussi : la carte se relie de nouveau.
        Assert.Equal(0, await RestartAsync(retained: false, TimeSpan.FromMinutes(1)));
        // Muette depuis longtemps : elle était vraiment partie.
        Assert.Equal(1, await RestartAsync(retained: false, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task Un_retour_en_ligne_peut_ne_prevenir_qu_apres_une_longue_absence()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le passage en ligne");
        // Créée après la première connexion : celle-ci ne compte pas.
        await RuleAsync(user, new("Longue absence", place, null, AlertKind.Online, null, null, null, 60));

        async Task ComeBackAsync(TimeSpan away)
        {
            await device.DisconnectAsync();
            await CloudFixture.UntilAsync(async () => !await OnlineAsync(user, access.DeviceId), "le passage hors ligne");
            // Comme si la carte était partie depuis ce temps-là.
            await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters()
                .Where(e => e.DeviceId == access.DeviceId && e.Type == EventType.Offline)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.At, DateTimeOffset.UtcNow - away)));
            await device.ConnectAsync();
            await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le retour en ligne");
            await RunAsync(DateTimeOffset.UtcNow);
        }

        await ComeBackAsync(TimeSpan.FromMinutes(5));
        Assert.Empty(await AlertsAsync(user));

        await ComeBackAsync(TimeSpan.FromHours(2));
        Assert.Equal(AlertKind.Online, Assert.Single(await AlertsAsync(user, open: true)).Kind);
    }

    [Fact]
    public async Task Un_compte_en_panne_n_empeche_pas_de_surveiller_les_autres()
    {
        // Plusieurs comptes sains de part et d'autre du compte abîmé : l'ordre du passage ne change rien.
        var healthy = new List<(HttpClient User, string Device)>();
        async Task<string> WatchedAsync(HttpClient user)
        {
            var access = await DeviceAsync(user, await PlaceAsync(user));
            await RuleAsync(user, new("Muette", null, access.DeviceId, AlertKind.Offline, null, null, null, 5));
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastSeenAt, DateTimeOffset.UtcNow.AddHours(-1))));
            return access.DeviceId;
        }
        async Task AddHealthyAsync() { var user = await cloud.NewUserAsync(); healthy.Add((user, await WatchedAsync(user))); }

        await AddHealthyAsync();
        var broken = await WatchedAsync(await cloud.NewUserAsync());
        await AddHealthyAsync();
        // Une sorte de règle que ce programme ne connaît pas : la lire lève une erreur.
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"UPDATE \"AlertRules\" SET \"Kind\" = 'Unknown' WHERE \"DeviceId\" = {broken}"));
        try
        {
            await RunAsync(DateTimeOffset.UtcNow);
            foreach (var (user, device) in healthy) Assert.Equal(device, Assert.Single(await AlertsAsync(user, open: true)).DeviceId);
        }
        finally
        {
            // La base est commune aux autres essais.
            await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"DELETE FROM \"AlertRules\" WHERE \"DeviceId\" = {broken}"));
        }
    }

    [Fact]
    public async Task Une_mesure_au_dela_du_seuil_ouvre_une_alerte_tant_qu_elle_y_reste()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place);
        await RuleAsync(user, new("Gel", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Below, 5, 10));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();

        // Un second capteur de la même carte, « temperature.outside », est surveillé lui aussi.
        await device.MeasureAsync(new() { ["temperature"] = 18, ["temperature.outside"] = 2.5 });
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Latest.Count() == 2, "les mesures");

        var start = DateTimeOffset.UtcNow;
        await RunAsync(start);
        Assert.Empty(await AlertsAsync(user));   // il faut que cela dure dix minutes

        await RunAsync(start.AddMinutes(11));
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal((AlertKind.Measure, "temperature", Comparison.Below, 5d, 2.5), (alert.Kind, alert.Signal, alert.Comparison, alert.Threshold, alert.Value));

        await device.MeasureAsync(new() { ["temperature"] = 18, ["temperature.outside"] = 6 });
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync(start.AddMinutes(12));
            return await OpenAsync(user) == 0;
        }, "la fin de l'alerte");
        Assert.NotNull(Assert.Single(await AlertsAsync(user)).ClosedAt);
    }

    [Fact]
    public async Task Un_evenement_ouvre_une_alerte_et_les_suivants_s_y_ajoutent()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Entrée");
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();

        // Arrivé avant la règle : il ne prévient pas.
        await device.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () =>
            await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().AnyAsync(e => e.DeviceId == access.DeviceId && e.Signal == "motion")), "l'événement");
        await RuleAsync(user, new("Mouvement", place, null, AlertKind.Event, "motion", null, null, 0));
        var start = DateTimeOffset.UtcNow;
        await RunAsync(start);
        Assert.Empty(await AlertsAsync(user));

        await device.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync(start.AddMinutes(1));
            return await OpenAsync(user) == 1;
        }, "l'alerte");

        await device.ReportAsync("motion");
        await device.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync(start.AddMinutes(2));
            return Assert.Single(await AlertsAsync(user)).Count == 3;
        }, "les deux mouvements suivants, dans la même alerte");

        // Un quart d'heure sans mouvement : elle se ferme.
        await RunAsync(start.AddMinutes(10));
        Assert.Equal(1, await OpenAsync(user));
        await RunAsync(start.AddMinutes(40));
        Assert.Equal(0, await OpenAsync(user));
    }

    [Fact]
    public async Task Chacun_choisit_ses_e_mails_et_ses_heures_calmes()
    {
        var (bossEmail, quietEmail, mutedEmail, elsewhereEmail) = (NewEmail(), NewEmail(), NewEmail(), NewEmail());
        var boss = await cloud.NewUserAsync(bossEmail);
        var (home, office) = (await PlaceAsync(boss), await PlaceAsync(boss, "Bureau"));
        var quiet = await MemberAsync(boss, quietEmail, MemberRole.User, home);
        var muted = await MemberAsync(boss, mutedEmail, MemberRole.Administrator, home);
        await MemberAsync(boss, elsewhereEmail, MemberRole.User, office);

        var now = DateTimeOffset.UtcNow;
        string Hour(int offset) => now.AddHours(offset).ToString("HH:00");
        await StatusAsync(HttpStatusCode.NoContent, quiet.PutAsJsonAsync("/api/me/alerts", new SetAlertPreference(Hour(-1), Hour(3), "UTC")));
        await StatusAsync(HttpStatusCode.NoContent, muted.PutAsJsonAsync("/api/me/notifications/alerts", new NotificationChoiceRequest(false, true)));
        Assert.Equal((Hour(-1), Hour(3), "UTC", true), Hours(await ReadAsync<AlertPreferenceView>(quiet.GetAsync("/api/me/alerts"))));
        Assert.Equal((null, null, "Europe/Paris", true), Hours(await ReadAsync<AlertPreferenceView>(boss.GetAsync("/api/me/alerts"))));

        var access = await DeviceAsync(boss, home);
        await RuleAsync(muted, new("Chaud", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 30, 0));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 35 });
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync(DateTimeOffset.UtcNow);
            return AlertTo(bossEmail) is not null;
        }, "l'e-mail du super administrateur");

        Assert.Contains("35\u00a0°C, au-dessus du seuil de 30\u00a0°C", AlertTo(bossEmail)!.Content.Paragraphs[1]);
        Assert.Null(AlertTo(quietEmail));       // heures calmes
        Assert.Null(AlertTo(mutedEmail));       // n'en veut pas
        Assert.Null(AlertTo(elsewhereEmail));   // n'a pas accès à ce lieu
        // Tous ceux du lieu la voient dans Kiwibi, e-mail ou non.
        Assert.Equal(1, await OpenAsync(quiet));
        Assert.Equal(1, await OpenAsync(muted));

        await RunAsync(now.AddHours(5));
        Assert.Equal("Alerte : Chaud", AlertTo(quietEmail)!.Subject);
        Assert.Null(AlertTo(mutedEmail));

        foreach (var refused in new[]
                 {
                     new SetAlertPreference("22:00", null, "UTC"),
                     new SetAlertPreference("25:00", "07:00", "UTC"),
                     new SetAlertPreference(null, null, "Lune/Mer-de-la-Tranquillite"),
                 })
            await StatusAsync(HttpStatusCode.BadRequest, boss.PutAsJsonAsync("/api/me/alerts", refused));
    }

    [Fact]
    public async Task Ce_qui_est_retenu_pendant_les_heures_calmes_part_en_un_seul_resume()
    {
        var (bossEmail, englishEmail) = (NewEmail(), NewEmail());
        var boss = await cloud.NewUserAsync(bossEmail);
        var (home, office) = (await PlaceAsync(boss), await PlaceAsync(boss, "Bureau"));
        var english = await MemberAsync(boss, englishEmail, MemberRole.User, home);
        await StatusAsync(HttpStatusCode.NoContent, english.PutAsJsonAsync("/api/me/language", new { language = "en" }));

        var now = DateTimeOffset.UtcNow;
        string Hour(int offset) => now.AddHours(offset).ToString("HH:00");
        var quiet = new SetAlertPreference(Hour(-1), Hour(3), "UTC");
        foreach (var person in new[] { boss, english })
            await StatusAsync(HttpStatusCode.NoContent, person.PutAsJsonAsync("/api/me/alerts", quiet));

        var access = await DeviceAsync(boss, home);
        await RuleAsync(boss, new("Chaud", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 30, 0));
        await RuleAsync(boss, new("Tiède", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 20, 0));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 35 });
        await CloudFixture.UntilAsync(async () => { await RunAsync(DateTimeOffset.UtcNow); return await OpenAsync(boss) == 2; }, "les deux alertes");
        // Puis « Chaud » se termine pendant la nuit, « Tiède » dure encore.
        await device.MeasureAsync(new() { ["temperature"] = 25 });
        await CloudFixture.UntilAsync(async () => { await RunAsync(DateTimeOffset.UtcNow); return await OpenAsync(boss) == 1; }, "la fin de « Chaud »");
        // Un message de Kiwibi retenu aussi (scénario, programmation).
        var bossId = await cloud.QueryAsync(db => db.Users.Where(u => u.Email == bossEmail).Select(u => u.Id).SingleAsync());
        await cloud.QueryAsync(async db =>
        {
            db.Notices.Add(new Notice { UserId = bossId, Title = "Scénario « Nuit »", Lines = ["Lampe éteinte."], Page = "automations", DueAt = now.AddHours(3), Held = true });
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.Null(AlertTo(bossEmail));   // retenues : une seule alerte retenue partirait seule (Chacun_choisit_ses_e_mails…)

        var morning = now.AddHours(5);
        await cloud.Services.GetRequiredService<Kiwibi.Application.Notices.NoticeSender>().RunAsync(morning, CancellationToken.None);
        Assert.DoesNotContain(cloud.Mails.AllTo(bossEmail), m => m.Subject.StartsWith("Scénario"));   // il attend le résumé
        await RunAsync(morning);

        var mails = cloud.Mails.AllTo(bossEmail).Where(m => !m.Subject.StartsWith("Invitation") && !m.Subject.StartsWith("Bienvenue")).ToList();
        var digest = Assert.Single(mails);
        Assert.Equal("Pendant vos heures calmes : 2 alertes, 1 message", digest.Subject);
        var lines = digest.Content.Paragraphs;
        Assert.Equal("Toujours en cours :", lines[0]);
        Assert.StartsWith("Tiède — Cave, Maison — ", lines[1]);
        Assert.Equal("Terminé pendant vos heures calmes :", lines[2]);
        Assert.StartsWith("Chaud — Cave, Maison — ", lines[3]);
        Assert.Contains("Le problème a pris fin le ", lines[3]);
        Assert.Equal(["Messages de Kiwibi :", "Scénario « Nuit » — Lampe éteinte."], lines[4..]);
        Assert.EndsWith("/alerts", digest.Content.Button!.Url);
        Assert.Equal(0, await cloud.QueryAsync(db => db.AlertDeliveries.IgnoreQueryFilters().CountAsync(d => d.UserId == bossId)));
        Assert.Equal(0, await cloud.QueryAsync(db => db.Notices.CountAsync(n => n.UserId == bossId)));

        var theirs = Assert.Single(cloud.Mails.AllTo(englishEmail), m => m.Subject.StartsWith("During"));
        Assert.Equal("During your quiet hours: 2 alerts", theirs.Subject);
        Assert.Equal("Still going on:", theirs.Content.Paragraphs[0]);
        // Rien ne repart au passage suivant.
        await RunAsync(morning.AddMinutes(1));
        Assert.Single(cloud.Mails.AllTo(bossEmail), m => m.Subject.StartsWith("Pendant"));
    }

    [Fact]
    public async Task Les_regles_suivent_les_roles_et_les_lieux()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss), await PlaceAsync(boss, "Bureau"));
        var elsewhere = await DeviceAsync(boss, office);
        var admin = await MemberAsync(boss, NewEmail(), MemberRole.Administrator, home);
        var reader = await MemberAsync(boss, NewEmail(), MemberRole.User, home);
        var stranger = await cloud.NewUserAsync();

        AlertRuleRequest Offline(Guid? place, string? device = null) => new("Panne", place, device, AlertKind.Offline, null, null, null, 10);
        await RuleAsync(admin, Offline(home));
        await RuleAsync(boss, Offline(office));

        // Un administrateur n'agit que sur ses lieux ; un utilisateur consulte.
        await StatusAsync(HttpStatusCode.NotFound, SaveAsync(admin, Offline(office)));
        await StatusAsync(HttpStatusCode.NotFound, SaveAsync(admin, Offline(null, elsewhere.DeviceId)));
        await StatusAsync(HttpStatusCode.Forbidden, SaveAsync(reader, Offline(home)));
        await StatusAsync(HttpStatusCode.NotFound, SaveAsync(stranger, Offline(home)));

        var mine = Assert.Single(await ReadAsync<List<AlertRuleView>>(reader.GetAsync("/api/alert-rules")));
        Assert.Equal(("Panne", "Maison", home), (mine.Name, mine.Target, mine.PlaceId));
        Assert.Equal(2, (await ReadAsync<List<AlertRuleView>>(boss.GetAsync("/api/alert-rules"))).Count);
        Assert.Empty(await ReadAsync<List<AlertRuleView>>(stranger.GetAsync("/api/alert-rules")));

        var other = (await ReadAsync<List<AlertRuleView>>(boss.GetAsync("/api/alert-rules"))).Single(r => r.PlaceId == office);
        await StatusAsync(HttpStatusCode.NotFound, admin.DeleteAsync($"/api/alert-rules/{other.Id}"));
        await StatusAsync(HttpStatusCode.Forbidden, reader.DeleteAsync($"/api/alert-rules/{mine.Id}"));
        await StatusAsync(HttpStatusCode.NoContent, admin.PutAsJsonAsync($"/api/alert-rules/{mine.Id}", Offline(home) with { Name = "Coupure", Enabled = false }, Json));
        Assert.Equal(("Coupure", false), await ReadAsync<List<AlertRuleView>>(admin.GetAsync("/api/alert-rules")) is [var saved] ? (saved.Name, saved.Enabled) : default);
        await StatusAsync(HttpStatusCode.NoContent, admin.DeleteAsync($"/api/alert-rules/{mine.Id}"));

        foreach (var refused in new AlertRuleRequest[]
                 {
                     new("", home, null, AlertKind.Offline, null, null, null, 10),
                     new("Sans cible", null, null, AlertKind.Offline, null, null, null, 10),
                     new("Deux cibles", home, elsewhere.DeviceId, AlertKind.Offline, null, null, null, 10),
                     new("Trop court", home, null, AlertKind.Offline, null, null, null, 0),
                     new("Inconnue", home, null, AlertKind.Measure, "licornes", Comparison.Above, 1, 0),
                     new("Sans seuil", home, null, AlertKind.Measure, "temperature", Comparison.Above, null, 0),
                     new("Pas un événement", home, null, AlertKind.Event, "temperature", null, null, 0),
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(boss, refused));
    }

    [Fact]
    public async Task Une_regle_suspendue_ferme_ses_alertes()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place);
        var rule = new AlertRuleRequest("Chaud", place, null, AlertKind.Measure, "temperature", Comparison.Above, 30, 0);
        await RuleAsync(user, rule);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 40 });
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync(DateTimeOffset.UtcNow);
            return await OpenAsync(user) == 1;
        }, "l'alerte");

        var id = Assert.Single(await ReadAsync<List<AlertRuleView>>(user.GetAsync("/api/alert-rules"))).Id;
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/alert-rules/{id}", rule with { Enabled = false }, Json));
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(0, await OpenAsync(user));
        Assert.NotNull(Assert.Single(await AlertsAsync(user)).ClosedAt);
    }

    [Fact]
    public async Task Un_appareil_montre_ses_regles_et_celles_de_son_lieu()
    {
        var user = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(user), await PlaceAsync(user, "Bureau"));
        var (cellar, attic) = (await DeviceAsync(user, home), await DeviceAsync(user, home, "Grenier"));
        await RuleAsync(user, new("Du lieu", home, null, AlertKind.Offline, null, null, null, 10));
        await RuleAsync(user, new("De la cave", null, cellar.DeviceId, AlertKind.Offline, null, null, null, 10));
        await RuleAsync(user, new("Du grenier", null, attic.DeviceId, AlertKind.Offline, null, null, null, 10));
        await RuleAsync(user, new("Du bureau", office, null, AlertKind.Offline, null, null, null, 10));

        var rules = await ReadAsync<List<AlertRuleView>>(user.GetAsync($"/api/alert-rules?device={cellar.DeviceId}"));
        Assert.Equal(["De la cave", "Du lieu"], rules.Select(r => r.Name));
        Assert.Empty(await ReadAsync<List<AlertRuleView>>((await cloud.NewUserAsync()).GetAsync($"/api/alert-rules?device={cellar.DeviceId}")));
    }

    [Fact]
    public async Task L_historique_se_filtre_par_sorte_et_par_dates()
    {
        var user = await cloud.NewUserAsync();
        var access = await DeviceAsync(user, await PlaceAsync(user));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le passage en ligne");
        await device.ReportAsync("motion");
        await device.ReportAsync("window_open");
        // Seuls les événements que cet appareil a annoncés sont proposés pour filtrer, et à lui seul.
        var signals = $"/api/devices/{access.DeviceId}/event-signals";
        await CloudFixture.UntilAsync(async () => (await ReadAsync<List<string>>(user.GetAsync(signals))).Count == 2, "les deux événements");
        Assert.Equal(["motion", "window_open"], await ReadAsync<List<string>>(user.GetAsync(signals)));
        Assert.Empty(await ReadAsync<List<string>>((await cloud.NewUserAsync()).GetAsync(signals)));

        foreach (var order in new[] { new CommandRequest("switch", new() { ["state"] = "on" }), new CommandRequest("reboot", null) })
            await StatusAsync(HttpStatusCode.OK, user.PostAsJsonAsync($"/api/devices/{access.DeviceId}/commands", order));

        async Task<List<EventView>> Events(string query) =>
            (await ReadAsync<Page<EventView>>(user.GetAsync($"/api/events?device={access.DeviceId}&size=50{query}"))).Items;
        await CloudFixture.UntilAsync(async () =>
            (await Events("&kind=motion")).Count == 1 && (await Events("&kind=commands")).Count == 2, "les événements");

        Assert.All(await Events("&kind=connection"), e => Assert.Contains(e.Type, new[] { EventType.Online, EventType.Offline }));
        Assert.NotEmpty(await Events("&kind=connection"));
        Assert.All(await Events("&kind=commands"), e => Assert.Contains(e.Type, new[] { EventType.CommandDone, EventType.CommandFailed, EventType.CommandExpired }));
        Assert.Equal("motion", Assert.Single(await Events("&kind=motion")).Signal);
        Assert.Empty(await Events("&kind=licornes"));

        // « from » compris, « to » exclu.
        string Day(int offset) => Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(offset).ToString("O"));
        // La carte redémarre encore : un événement peut s'ajouter entre les deux lectures, aucun ne doit manquer.
        var all = (await Events("")).Select(e => e.Id).ToHashSet();
        Assert.Superset(all, (await Events($"&from={Day(-1)}&to={Day(1)}")).Select(e => e.Id).ToHashSet());
        Assert.Empty(await Events($"&to={Day(-1)}"));
        Assert.Empty(await Events($"&from={Day(1)}"));
        Assert.Single(await Events($"&kind=motion&from={Day(-1)}"));

        async Task<List<DeviceCommandView>> Commands(string query) =>
            (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{access.DeviceId}/commands?{query}"))).Items;
        Assert.Equal(2, (await Commands("")).Count);
        Assert.Equal("reboot", Assert.Single(await Commands("type=reboot")).Type);
        Assert.Equal("switch", Assert.Single(await Commands($"type=switch&from={Day(-1)}&to={Day(1)}")).Type);
        Assert.Empty(await Commands($"to={Day(-1)}"));
        Assert.Empty(await Commands($"type=reboot&from={Day(1)}"));
    }

    /// <summary>Un membre invité, qui a choisi son mot de passe et s'est connecté.</summary>
    private async Task<HttpClient> MemberAsync(HttpClient by, string email, MemberRole role, params Guid[] places)
    {
        var invitation = await ReadAsync<InvitationView>(by.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", email, role, places), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return client;
    }

    private static Element Door(string id, string name, string? contact, bool? reachable = true) =>
        new(id, "door", name, reachable, contact is null ? [] : new() { ["contact"] = contact });

    private const string Entry = "24d660fffe000001", Cellar = "24d660fffe000002";

    /// <summary>Une carte qui porte des portes, en ligne, et ce que Kiwibi en a retenu.</summary>
    private async Task<(SimulatedDevice Card, Func<Element[], Task> Say)> DoorsAsync(HttpClient user, DeviceKeyView access, params Element[] doors)
    {
        var card = cloud.Connectable(access);
        card.Contract = ElementRuleTests.Doors;
        card.Elements.AddRange(doors);
        async Task SeenAsync(Element[] wanted) => await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))) is { Online: true } seen && Elements.Same(seen.Elements, wanted), "les portes");
        await card.ConnectAsync();
        await SeenAsync(doors);
        return (card, async next =>
        {
            lock (card.Elements) { card.Elements.Clear(); card.Elements.AddRange(next); }
            await card.PublishElementsAsync(CancellationToken.None);
            await SeenAsync(next);
        });
    }

    [Fact]
    public async Task Une_porte_restee_ouverte_previent_une_fois_et_chaque_porte_a_son_decompte()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Portes");
        var (card, say) = await DoorsAsync(user, access, Door(Entry, "Entrée", "open"), Door(Cellar, "Cave", "closed"));
        await using var _ = card;
        await RuleAsync(user, new("Porte oubliée", place, null, AlertKind.State, "door.contact", null, null, 10, State: "open"));

        var start = DateTimeOffset.UtcNow;
        await RunAsync(start);
        await RunAsync(start.AddMinutes(9));
        Assert.Empty(await AlertsAsync(user));

        // La cave s'ouvre plus tard : son décompte est à elle.
        await say([Door(Entry, "Entrée", "open"), Door(Cellar, "Cave", "open")]);
        await RunAsync(start.AddMinutes(9.5));
        await RunAsync(start.AddMinutes(11));
        await RunAsync(start.AddMinutes(12));
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal((AlertKind.State, "door.contact", "open", "Entrée", "Portes"), (alert.Kind, alert.Signal, alert.State, alert.ElementName, alert.DeviceName));
        Assert.Equal("Alerte : Porte oubliée", AlertTo(email)!.Subject);
        Assert.StartsWith("Entrée : Ouverte depuis le", AlertTo(email)!.Content.Paragraphs[1]);

        await RunAsync(start.AddMinutes(20));
        Assert.Equal(["Cave", "Entrée"], (await AlertsAsync(user, open: true)).Select(a => a.ElementName).Order());

        // Refermée, son alerte se ferme ; l'autre reste. Retirée de la carte, la dernière aussi.
        await say([Door(Entry, "Entrée", "closed"), Door(Cellar, "Cave", "open")]);
        await RunAsync(start.AddMinutes(21));
        Assert.Equal("Cave", Assert.Single(await AlertsAsync(user, open: true)).ElementName);
        await say([Door(Entry, "Entrée", "closed")]);
        await RunAsync(start.AddMinutes(22));
        Assert.Equal(0, await OpenAsync(user));
    }

    [Fact]
    public async Task Le_decompte_survit_a_un_redemarrage_et_rien_ne_part_sans_nouvelle_de_la_carte()
    {
        var user = await cloud.NewUserAsync(NewEmail());
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Portes");
        var (card, say) = await DoorsAsync(user, access, Door(Entry, "Entrée", "open"));
        await using var _ = card;
        await RuleAsync(user, new("Porte oubliée", null, access.DeviceId, AlertKind.State, "door.contact", null, null, 10, State: "open", Element: Entry));
        Assert.Equal("Entrée", Assert.Single(await ReadAsync<List<AlertRuleView>>(user.GetAsync("/api/alert-rules"))).ElementName);

        var start = DateTimeOffset.UtcNow;
        await RunAsync(start);
        // La carte vient de redémarrer : elle ne connaît pas encore l'état de sa porte, ou elle ne la joint plus.
        await say([Door(Entry, "Entrée", null)]);
        await RunAsync(start.AddMinutes(11));
        await say([Door(Entry, "Entrée", "open", reachable: false)]);
        await RunAsync(start.AddMinutes(12));
        Assert.Empty(await AlertsAsync(user));

        // Hors ligne non plus : la porte a pu se refermer.
        await say([Door(Entry, "Entrée", "open")]);
        await card.DisconnectAsync();
        await CloudFixture.UntilAsync(async () => !await OnlineAsync(user, access.DeviceId), "le passage hors ligne");
        await RunAsync(start.AddMinutes(13));
        Assert.Empty(await AlertsAsync(user));
        Task<bool> UnsureAsync() => cloud.QueryAsync(db => db.Alerts.IgnoreQueryFilters().Where(a => a.DeviceId == access.DeviceId).Select(a => a.Unsure).SingleAsync());
        Assert.True(await UnsureAsync());

        // De retour, toujours ouverte : un instant pour qu'elle le redise, puis l'alerte, comptée depuis l'ouverture.
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "le retour en ligne");
        await RunAsync(start.AddMinutes(14));
        Assert.Empty(await AlertsAsync(user));
        await RunAsync(start.AddMinutes(15));
        Assert.Equal(start, Assert.Single(await AlertsAsync(user, open: true)).Since, TimeSpan.FromSeconds(1));

        // Refermée puis rouverte : tout repart de zéro.
        await say([Door(Entry, "Entrée", "closed")]);
        await RunAsync(start.AddMinutes(16));
        await say([Door(Entry, "Entrée", "open")]);
        await RunAsync(start.AddMinutes(17));
        await RunAsync(start.AddMinutes(26));
        Assert.Equal(0, await OpenAsync(user));
    }

    [Fact]
    public async Task Une_regle_d_etat_ne_vaut_que_pour_ce_que_la_carte_decrit()
    {
        var user = await cloud.NewUserAsync(NewEmail());
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Portes");
        var plain = await DeviceAsync(user, place, "Cave");
        var (card, _) = await DoorsAsync(user, access, Door(Entry, "Entrée", "closed"));
        await using var __ = card;
        var good = new AlertRuleRequest("Porte", null, access.DeviceId, AlertKind.State, "door.contact", null, null, 10, State: "open");
        foreach (var bad in new[]
                 {
                     good with { Signal = "door.nope" }, good with { Signal = "contact" }, good with { Signal = null },
                     good with { Signal = "door.battery", State = "85" },   // un nombre ne se surveille pas ainsi
                     good with { State = "ajar" }, good with { State = null }, good with { Minutes = 2000 },
                     good with { Element = Cellar }, good with { DeviceId = plain.DeviceId },
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, bad));
        await RuleAsync(user, good);
        await RuleAsync(user, good with { Signal = "door.battery_low", State = "on", Element = Entry });
    }
}
