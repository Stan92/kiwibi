using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Le journal de ce qui arrive aux appareils.</summary>
[Collection(nameof(CloudCollection))]
public class EventTests(CloudFixture cloud)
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

    private static async Task<DeviceKeyView> NewDeviceAsync(HttpClient user, string name)
    {
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        return await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place.Id, null)));
    }

    private static Task<Page<EventView>> EventsAsync(HttpClient user, string query = "") =>
        ReadAsync<Page<EventView>>(user.GetAsync($"/api/events?{query}"));

    private static async Task<List<EventType>> TypesAsync(HttpClient user, string device) =>
        [.. (await EventsAsync(user, $"device={device}")).Items.Select(e => e.Type)];

    private static Task OrderAsync(HttpClient user, string device, string type, string state = "on") =>
        ReadAsync<DeviceCommandView>(user.PostAsJsonAsync(
            $"/api/devices/{device}/commands", new CommandRequest(type, new() { ["state"] = state })));

    [Fact]
    public async Task Les_connexions_et_les_ordres_sont_notes_une_seule_fois()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user, "Salon");
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => await TypesAsync(user, access.DeviceId) is [EventType.Online], "le passage en ligne");

        // La lampe fait répéter à la carte qu'elle est en ligne : ce n'est pas un nouvel événement.
        await OrderAsync(user, access.DeviceId, "switch");
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).State.GetValueOrDefault("switch") == "on", "la lampe");
        await device.DisconnectAsync();
        await CloudFixture.UntilAsync(async () =>
            await TypesAsync(user, access.DeviceId) is [EventType.Offline, EventType.CommandDone, EventType.Online], "les trois événements");

        var events = await EventsAsync(user, "size=2");
        Assert.Equal((2, 3, 2), (events.Items.Count, events.Total, events.Size));
        Assert.All(events.Items, e => Assert.Equal("Salon", e.DeviceName));
        Assert.Equal(("switch", "on"), (events.Items[1].Data["command"], events.Items[1].Data["state"]));
        Assert.Equal(1, (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{access.DeviceId}/commands"))).Total);

        // Supprimer l'appareil efface aussi son passé.
        (await user.DeleteAsync($"/api/devices/{access.DeviceId}")).EnsureSuccessStatusCode();
        Assert.Equal(0, (await EventsAsync(user)).Total);
    }

    [Fact]
    public async Task Un_ordre_sans_reponse_laisse_une_trace()
    {
        var user = await cloud.NewUserAsync();
        var access = await NewDeviceAsync(user, "Salon");
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => await TypesAsync(user, access.DeviceId) is [EventType.Online], "le passage en ligne");
        await device.DisconnectAsync();
        await CloudFixture.UntilAsync(async () => (await TypesAsync(user, access.DeviceId)).Count == 2, "le départ");

        // La carte vient de disparaître et Kiwibi ne le sait pas encore : l'ordre part, personne ne répond.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, true)));
        await OrderAsync(user, access.DeviceId, "switch");
        await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => c.DeviceId == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow)));
        await CloudFixture.UntilAsync(async () =>
            (await TypesAsync(user, access.DeviceId)).Contains(EventType.CommandExpired), "l'expiration", 15);
        Assert.Equal(3, (await EventsAsync(user)).Total);
    }

    [Fact]
    public async Task Les_evenements_des_autres_restent_invisibles()
    {
        var (user, stranger) = (await cloud.NewUserAsync(), await cloud.NewUserAsync());
        var access = await NewDeviceAsync(user, "Salon");
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await EventsAsync(user)).Total == 1, "le passage en ligne");
        Assert.Equal(0, (await EventsAsync(stranger)).Total);
        Assert.Equal(0, (await EventsAsync(stranger, $"device={access.DeviceId}")).Total);
    }
}
