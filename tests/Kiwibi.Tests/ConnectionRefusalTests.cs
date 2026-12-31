using System.Net.Http.Json;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les connexions refusées par Mosquitto, comptées par carte : pour dire qu'une carte essaie avec une mauvaise clé.</summary>
[Collection(nameof(CloudCollection))]
public class ConnectionRefusalTests(CloudFixture cloud)
{
    [Fact]
    public async Task Une_carte_qui_essaie_une_mauvaise_cle_est_comptee_et_un_inconnu_ne_laisse_rien()
    {
        var user = await cloud.NewUserAsync();
        var place = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<PlaceView>())!;
        var access = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", place.Id, null))).Content.ReadFromJsonAsync<DeviceKeyView>())!;
        var stranger = $"x{Guid.NewGuid():N}"[..20];
        // Une nouvelle clé : la carte, restée sur l'ancienne, est refusée.
        (await user.PostAsync($"/api/devices/{access.DeviceId}/key", null)).EnsureSuccessStatusCode();

        for (var i = 0; i < 3; i++)
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(access));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(access with { DeviceId = stranger }));

        var refusals = cloud.Services.GetRequiredService<ConnectionRefusals>();
        await CloudFixture.UntilAsync(async () =>
        {
            refusals.Wake();
            await Task.Delay(200);
            return await cloud.QueryAsync(db => db.ConnectionRefusals.Where(r => r.DeviceId == access.DeviceId).SumAsync(r => r.Count)) == 3;
        }, "les trois refus comptés");
        Assert.False(await cloud.QueryAsync(db => db.ConnectionRefusals.AnyAsync(r => r.DeviceId == stranger)));
        var row = await cloud.QueryAsync(db => db.ConnectionRefusals.SingleAsync(r => r.DeviceId == access.DeviceId));
        Assert.True(row.FirstAt <= row.LastAt);
        Assert.Equal(0, row.At.Minute);
    }
}
