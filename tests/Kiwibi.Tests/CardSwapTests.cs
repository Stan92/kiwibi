using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Remplacer une carte en panne : la maison continue, et Kiwibi dit ce que la nouvelle ne sait pas faire.</summary>
[Collection(nameof(CloudCollection))]
public class CardSwapTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static string Contract(string more = "", string events = "") => $$"""
        { "contract": 1, "model": "desk_lamp", "name": "Lampe",
          "events": [{{events}}],
          "orders": [
            { "code": "level", "name": "Luminosité", "parameters": [{ "code": "value", "name": "Niveau", "kind": "number", "minimum": 0, "maximum": 100 }] }{{more}} ] }
        """;

    private static readonly string Old = Contract(
        """, { "code": "volume", "name": "Volume", "parameters": [{ "code": "value", "name": "Niveau", "kind": "number", "minimum": 0, "maximum": 100 }] }""",
        """{ "code": "lamp_fell", "name": "Lampe tombée" }""");

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} : {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending) => Assert.Equal(expected, (await sending).StatusCode);

    private static Task<CardSwapView> SwapAsync(HttpClient user, string id) => ReadAsync<CardSwapView>(user.GetAsync($"/api/devices/{id}/replacement"));
    private static Task<DeviceView> SeeAsync(HttpClient user, string id) => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));

    private global::Kiwibi.Simulator.SimulatedDevice Card(DeviceKeyView access, string contract, params (string Code, string Value)[] settings) =>
        new(access.DeviceId, access.Key, "127.0.0.1", cloud.MqttPort, CloudFixture.Root)
        {
            Contract = contract, OnlyDescribed = true, Starting = settings.ToDictionary(s => s.Code, s => s.Value),
        };

    private static ScenarioStep Set(string device, string code, string value) => new(device, code, new() { ["value"] = value });

    [Fact]
    public async Task Une_carte_remplacee_garde_sa_maison_et_dit_ce_qui_manque()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place, null)));
        var id = access.DeviceId;
        await using var old = Card(access, Old, ("level", "35"), ("volume", "60"));
        await old.ConnectAsync();
        await CloudFixture.UntilAsync(async () => await SeeAsync(user, id) is { Online: true, ContractAt: not null }, "l'ancienne carte");

        var scene = await ReadAsync<SceneView>(user.PostAsJsonAsync("/api/scenes",
            new SceneRequest(place, "Soirée", "film", [Set(id, "level", "10"), Set(id, "volume", "20")]), Json));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync("/api/alert-rules",
            new AlertRuleRequest("Chute", null, id, AlertKind.Event, "lamp_fell", null, null, 0), Json));
        await cloud.AsAccountOfAsync(id, async db =>
        {
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "battery", Value = 4, At = DateTimeOffset.UtcNow });
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "glow", Value = 430, At = DateTimeOffset.UtcNow });
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "temperature", Value = 4, At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });

        // Avant : ce qui sera gardé, compté. Rien n'est encore remplacé.
        var before = await SwapAsync(user, id);
        Assert.Null(before.At);
        Assert.Equal((1, 1), (before.Uses[CardUseKind.Scene], before.Uses[CardUseKind.Rule]));
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsync($"/api/devices/{id}/replacement/settings", null));

        // Remplacée : l'ancienne n'est plus là, et ce qui ne parlait que d'elle non plus.
        var next = await ReadAsync<DeviceKeyView>(user.PostAsync($"/api/devices/{id}/replacement", null));
        Assert.Equal(id, next.DeviceId);
        Assert.NotEqual(access.Key, next.Key);
        var waiting = await SeeAsync(user, id);
        Assert.True(waiting is { Online: false, Replacing: true, Version: null } && !waiting.Latest.Any(l => l.Metric == "battery"));
        Assert.False((await SwapAsync(user, id)).Ready);
        // Une seconde demande, avant la venue d'une carte, ne perd pas les réglages gardés.
        next = await ReadAsync<DeviceKeyView>(user.PostAsync($"/api/devices/{id}/replacement", null));

        await using var card = Card(next, Contract(), ("level", "100"));
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await SwapAsync(user, id)).Ready, "la nouvelle carte");
        var after = await SwapAsync(user, id);
        Assert.Equal([(CardUseKind.Rule, "Chute", "Lampe tombée"), (CardUseKind.Scene, "Soirée", "Volume")],
            after.Broken.Select(b => (b.Kind, b.Name!, b.What)).Order());
        Assert.Equal(scene.Id, after.Broken.Single(b => b.Kind == CardUseKind.Scene).Id);

        // Une mesure qu'elle ne connaît pas quitte l'écran ; celle que tout le monde connaît y reste.
        Assert.Equal(["temperature"], (await SeeAsync(user, id)).Latest.Select(l => l.Metric));

        // Seul le réglage que la nouvelle connaît est proposé, et il ne part qu'à la demande.
        Assert.Equal(("level", "35"), (Assert.Single(after.Settings).Type, after.Settings[0].Data!["value"]));
        Assert.Equal("100", card.Settings["level"]);
        Assert.Null(Assert.Single(await ReadAsync<List<SceneLine>>(user.PostAsync($"/api/devices/{id}/replacement/settings", null))).Error);
        await CloudFixture.UntilAsync(async () => (await SwapAsync(user, id)).Settings.Length == 0, "le réglage remis");
        Assert.Equal("35", card.Settings["level"]);

        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/devices/{id}/replacement"));
        Assert.False((await SeeAsync(user, id)).Replacing);
        Assert.Equal(2, await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().CountAsync(e => e.DeviceId == id && e.Type == EventType.CardReplaced)));
    }

    [Fact]
    public async Task Un_simple_utilisateur_ne_remplace_rien()
    {
        var owner = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place, null)));
        var member = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place);
        await StatusAsync(HttpStatusCode.Forbidden, member.PostAsync($"/api/devices/{access.DeviceId}/replacement", null));
        await StatusAsync(HttpStatusCode.NotFound, (await cloud.NewUserAsync()).PostAsync($"/api/devices/{access.DeviceId}/replacement", null));
    }
}
