using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>« Aucun signe » : une alerte pour tout un lieu, l'accord de la personne, et ce qui se dit quand on ne sait plus rien.</summary>
[Collection(nameof(CloudCollection))]
public class SilenceTests(CloudFixture cloud)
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

    private static async Task<Guid> PlaceAsync(HttpClient user, string name = "Chez Mamie") =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private async Task<string> DetectorAsync(HttpClient user, Guid place, string name, string signal = "motion")
    {
        var id = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)))).DeviceId;
        await SignAsync(id, DateTimeOffset.UtcNow.AddDays(-30), signal);
        await OnlineAsync(id, true);
        return id;
    }

    private Task OnlineAsync(string device, bool online) => cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device)
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, online).SetProperty(d => d.LastSeenAt, DateTimeOffset.UtcNow)));

    private Task SignAsync(string device, DateTimeOffset at, string signal = "motion", bool refuted = false) => cloud.AsAccountOfAsync(device, db =>
    {
        db.Events.Add(new DeviceEvent { DeviceId = device, Type = EventType.Reported, Signal = signal, Data = refuted ? new() { ["refuted"] = "yes" } : [], At = at });
        return Task.CompletedTask;
    });

    /// <summary>Jour et nuit : l'heure de l'essai ne change rien au résultat.</summary>
    private static AlertRuleRequest Rule(Guid? place, string[] signs, string? device = null, bool consent = true, string from = "00:00", string to = "00:00", int minutes = 240) =>
        new("Mamie", place, device, AlertKind.Silence, null, null, null, minutes, Silence: new(from, to, "Europe/Paris", signs, consent));

    private static Task<HttpResponseMessage> SaveAsync(HttpClient user, AlertRuleRequest rule, Guid? id = null) =>
        id is null ? user.PostAsJsonAsync("/api/alert-rules", rule, Json) : user.PutAsJsonAsync($"/api/alert-rules/{id}", rule, Json);

    private static async Task<AlertRuleView> CreateAsync(HttpClient user, AlertRuleRequest rule)
    {
        var response = await SaveAsync(user, rule);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return Assert.Single(await RulesAsync(user));
    }

    private static Task<List<AlertRuleView>> RulesAsync(HttpClient user) => ReadAsync<List<AlertRuleView>>(user.GetAsync("/api/alert-rules"));

    private static async Task<List<AlertView>> AlertsAsync(HttpClient user, bool open = true) =>
        (await ReadAsync<Page<AlertView>>(user.GetAsync($"/api/alerts?open={open}"))).Items;

    private Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<AlertWatcher>().RunAsync(now, CancellationToken.None);

    [Fact]
    public async Task Une_seule_alerte_pour_tout_le_lieu_puis_un_signe_rassure()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var (kitchen, room) = (await DetectorAsync(user, place, "Cuisine"), await DetectorAsync(user, place, "Chambre"));
        await CreateAsync(user, Rule(place, [$"{kitchen}/motion", $"{room}/motion"]));
        var start = DateTimeOffset.UtcNow;

        // Un seul des deux bouge : cela suffit pour toute la maison.
        await SignAsync(kitchen, start.AddHours(3));
        await RunAsync(start.AddHours(5));
        Assert.Empty(await AlertsAsync(user));
        Assert.Null(cloud.Mails.LastTo(email) is { } early && early.Subject.StartsWith("Alerte") ? early : null);

        await RunAsync(start.AddHours(7.1));
        var alert = Assert.Single(await AlertsAsync(user));
        Assert.Equal((AlertKind.Silence, "Cuisine", "Chez Mamie", false, 0), (alert.Kind, alert.ElementName, alert.PlaceName, alert.Blind, alert.Count));
        Assert.Equal(start.AddHours(3), alert.Since, TimeSpan.FromSeconds(1));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Alerte : Mamie", mail.Subject);
        Assert.Equal("Chez Mamie", mail.Content.Paragraphs[0]);
        Assert.StartsWith("Aucun signe depuis le ", mail.Content.Paragraphs[1]);
        Assert.EndsWith("(Cuisine).", mail.Content.Paragraphs[1]);

        // Pas de rappel ; une photo démentie ne rassure pas ; un vrai signe, si, et cela se dit.
        await RunAsync(start.AddHours(9));
        Assert.Single(cloud.Mails.AllTo(email), m => m.Subject.StartsWith("Alerte"));
        await SignAsync(room, start.AddHours(9.5), refuted: true);
        await RunAsync(start.AddHours(9.6));
        Assert.Single(await AlertsAsync(user));
        await SignAsync(room, start.AddHours(10));
        await RunAsync(start.AddHours(10.1));
        Assert.Empty(await AlertsAsync(user));
        Assert.StartsWith("Un signe le ", cloud.Mails.LastTo(email)!.Content.Paragraphs[2]);
        Assert.Equal(2, cloud.Mails.AllTo(email).Count(m => m.Subject.StartsWith("Alerte")));
    }

    [Fact]
    public async Task Des_detecteurs_muets_ne_disent_jamais_que_rien_ne_bouge()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var (kitchen, room) = (await DetectorAsync(user, place, "Cuisine"), await DetectorAsync(user, place, "Chambre"));
        await CreateAsync(user, Rule(place, [$"{kitchen}/motion", $"{room}/motion"]));
        var start = DateTimeOffset.UtcNow;

        await OnlineAsync(kitchen, false);
        await OnlineAsync(room, false);
        await RunAsync(start.AddMinutes(10));
        await RunAsync(start.AddMinutes(30));
        Assert.Empty(await AlertsAsync(user, open: false));
        await RunAsync(start.AddMinutes(41));
        Assert.True(Assert.Single(await AlertsAsync(user)).Blind);
        Assert.Contains("Cela ne dit rien de la personne", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);
        await RunAsync(start.AddHours(6));
        Assert.True(Assert.Single(await AlertsAsync(user)).Blind);

        // Un seul revient : on surveille de nouveau, et le décompte repart de là.
        await OnlineAsync(room, true);
        await RunAsync(start.AddHours(7));
        Assert.Empty(await AlertsAsync(user));
        Assert.Contains("Kiwibi surveille", cloud.Mails.LastTo(email)!.Content.Paragraphs[2]);
        await RunAsync(start.AddHours(10.9));
        Assert.Empty(await AlertsAsync(user));
        await RunAsync(start.AddHours(11.1));
        var alert = Assert.Single(await AlertsAsync(user));
        Assert.Equal((false, 1), (alert.Blind, alert.Count));
        Assert.EndsWith("Un détecteur ne répond plus : les autres continuent.", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);
    }

    [Fact]
    public async Task Un_redemarrage_ne_remet_pas_le_decompte_a_zero()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var kitchen = await DetectorAsync(user, place, "Cuisine");
        await CreateAsync(user, Rule(place, [$"{kitchen}/motion"]));
        var start = DateTimeOffset.UtcNow;
        await OnlineAsync(kitchen, false);
        await RunAsync(start.AddHours(2));
        await OnlineAsync(kitchen, true);
        await RunAsync(start.AddHours(2.1));
        await RunAsync(start.AddHours(4.1));
        Assert.False(Assert.Single(await AlertsAsync(user, open: false)).Blind);
    }

    [Fact]
    public async Task Sans_l_accord_de_la_personne_la_regle_ne_s_enregistre_pas()
    {
        var user = await cloud.NewUserAsync();
        var (place, other) = (await PlaceAsync(user), await PlaceAsync(user, "Ailleurs"));
        var kitchen = await DetectorAsync(user, place, "Cuisine");
        var far = await DetectorAsync(user, other, "Cave");
        string[] signs = [$"{kitchen}/motion"];

        var refused = await SaveAsync(user, Rule(place, signs, consent: false));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("au courant et d'accord", await refused.Content.ReadAsStringAsync());
        // Un détecteur d'un autre lieu, une clé inventée, une durée plus longue que la journée surveillée.
        foreach (var bad in new[] { Rule(place, [$"{far}/motion"]), Rule(place, ["x/motion"]), Rule(place, []), Rule(place, signs, from: "08:00", to: "12:00"), Rule(place, signs, minutes: 30) })
            Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(user, bad)).StatusCode);

        var rule = await CreateAsync(user, Rule(place, signs));
        Assert.NotEmpty(rule.Silence!.ConsentBy);
        // L'accord vaut pour ce lieu : une nouvelle durée n'en redemande pas, un autre lieu, si.
        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(user, Rule(place, signs, consent: false, minutes: 360), rule.Id)).StatusCode);
        Assert.Equal((360, rule.Silence.ConsentAt), Assert.Single(await RulesAsync(user)) is { } saved ? (saved.Minutes, saved.Silence!.ConsentAt) : default);
        Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(user, Rule(other, [$"{far}/motion"], consent: false), rule.Id)).StatusCode);
    }

    [Fact]
    public async Task Personne_a_la_maison_arrete_la_surveillance_qui_reprend_seule()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var kitchen = await DetectorAsync(user, place, "Cuisine");
        var rule = await CreateAsync(user, Rule(place, [$"{kitchen}/motion"]));
        var start = DateTimeOffset.UtcNow;
        await RunAsync(start.AddHours(4.1));
        Assert.Single(await AlertsAsync(user));

        Task<HttpResponseMessage> AwayAsync(DateTimeOffset? until) => user.PutAsJsonAsync($"/api/alert-rules/{rule.Id}/away", new AwayRequest(until));
        Assert.Equal(HttpStatusCode.BadRequest, (await AwayAsync(start.AddHours(-1))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AwayAsync(start.AddHours(20))).StatusCode);
        Assert.NotNull(Assert.Single(await RulesAsync(user)).AwayUntil);
        await RunAsync(start.AddHours(5));
        Assert.Empty(await AlertsAsync(user));
        await RunAsync(start.AddHours(23.9));
        Assert.Empty(await AlertsAsync(user));
        await RunAsync(start.AddHours(24.1));
        Assert.Single(await AlertsAsync(user));

        // Le compte d'à côté n'y voit rien et n'y peut rien.
        var stranger = await cloud.NewUserAsync();
        Assert.Empty(await RulesAsync(stranger));
        Assert.Empty(await ReadAsync<List<SignView>>(stranger.GetAsync($"/api/alert-rules/signs?place={place}")));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync($"/api/alert-rules/{rule.Id}/away", new AwayRequest(null))).StatusCode);
    }

    [Fact]
    public async Task Une_porte_qui_s_ouvre_est_un_signe()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Portes", place, null)));
        const string entry = "24d660fffe000001";
        static Element Door(string contact) => new(entry, "door", "Entrée", true, new() { ["contact"] = contact });
        await using var card = cloud.Connectable(access);
        card.Contract = ElementRuleTests.Doors;
        card.Elements.Add(Door("closed"));
        await card.ConnectAsync();
        List<SignView> signs = [];
        await CloudFixture.UntilAsync(async () => (signs = await ReadAsync<List<SignView>>(user.GetAsync($"/api/alert-rules/signs?place={place}"))) is [{ Online: true }], "la porte");
        Assert.Equal(($"{access.DeviceId}/door.contact/{entry}", "Entrée", "Portes", true), (signs[0].Key, signs[0].Name, signs[0].Holder, signs[0].Usual));

        await CreateAsync(user, Rule(place, [signs[0].Key]));
        var start = DateTimeOffset.UtcNow;
        await RunAsync(start.AddHours(4.1));
        Assert.Null(Assert.Single(await AlertsAsync(user)).ElementName);

        lock (card.Elements) { card.Elements.Clear(); card.Elements.Add(Door("open")); }
        await card.PublishElementsAsync(CancellationToken.None);
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.ElementChanges.IgnoreQueryFilters().AnyAsync(c => c.DeviceId == access.DeviceId && c.Value == "open")), "la porte ouverte");
        await RunAsync(start.AddHours(4.2));
        Assert.Empty(await AlertsAsync(user));
    }

    [Fact]
    public async Task Le_repere_ne_dit_rien_avant_trois_jours()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var kitchen = await DetectorAsync(user, place, "Cuisine");
        var now = DateTimeOffset.UtcNow;
        async Task<PastSilencesView?> PastAsync(int minutes)
        {
            var response = await user.PostAsJsonAsync("/api/alert-rules/silences", new GetPastSilences("00:00", "00:00", "Europe/Paris", minutes, [$"{kitchen}/motion"]));
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, text);
            return text.Length == 0 ? null : JsonSerializer.Deserialize<PastSilencesView>(text, Json);
        }
        await SignAsync(kitchen, now.AddDays(-2));
        Assert.Null(await PastAsync(240));

        // Toutes les deux heures depuis treize jours, sauf un trou de dix heures.
        await cloud.AsAccountOfAsync(kitchen, db =>
        {
            for (var hours = 2; hours <= 13 * 24; hours += 2)
                if (hours is <= 100 or >= 110)
                    db.Events.Add(new DeviceEvent { DeviceId = kitchen, Type = EventType.Reported, Signal = "motion", At = now.AddHours(-hours) });
            return Task.CompletedTask;
        });
        Assert.Equal(new PastSilencesView(600, 1, 13), await PastAsync(240));
        Assert.Equal(0, (await PastAsync(660))!.Times);
    }

    [Fact]
    public async Task Une_carte_que_l_on_porte_est_proposee_eteinte()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (watch, kitchen) = (await DetectorAsync(user, place, "Montre"), await DetectorAsync(user, place, "Cuisine"));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == watch).ExecuteUpdateAsync(s => s.SetProperty(d => d.Category, "watch")));
        var signs = await ReadAsync<List<SignView>>(user.GetAsync($"/api/alert-rules/signs?place={place}"));
        Assert.Equal([("Cuisine", true), ("Montre", false)], signs.Select(s => (s.Name, s.Usual)));
        Assert.Equal(kitchen, signs[0].DeviceId);
    }
}
