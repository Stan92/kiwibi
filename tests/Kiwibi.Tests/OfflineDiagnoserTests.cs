using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>L'encadré « Pourquoi hors ligne ? » de la fiche d'un appareil, et la cause dans la liste.</summary>
[Collection(nameof(CloudCollection))]
public class OfflineDiagnoserTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record Seen(string Cause, string Name, string[] Steps, int Refused);
    private sealed record ListSeen(Dictionary<string, string> Causes);

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    [Fact]
    public async Task Une_carte_jamais_vue_puis_refusee_change_de_cause_et_un_simple_utilisateur_n_a_pas_les_conseils_de_cle()
    {
        var boss = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(boss.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", place.Id, null)));

        var never = await ReadAsync<Seen>(boss.GetAsync($"/api/devices/{access.DeviceId}/offline"));
        Assert.Equal(("neverConnected", "Jamais connectée"), (never.Cause, never.Name));
        Assert.Equal("Jamais connectée", (await ReadAsync<ListSeen>(boss.GetAsync("/api/devices"))).Causes[access.DeviceId]);

        // Une nouvelle clé, et la carte qui réessaie avec l'ancienne.
        (await boss.PostAsync($"/api/devices/{access.DeviceId}/key", null)).EnsureSuccessStatusCode();
        for (var i = 0; i < 2; i++)
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(access));
        var refusals = cloud.Services.GetRequiredService<ConnectionRefusals>();
        Seen? refused = null;
        // Au moins les deux refus : sur une machine chargée, la carte peut réessayer une fois de plus, et le journal de
        // Mosquitto arriver tard. En cas d'échec, l'essai dit ce qu'il a vu.
        try
        {
            await CloudFixture.UntilAsync(async () =>
            {
                refusals.Wake();
                await Task.Delay(200);
                refused = await ReadAsync<Seen>(boss.GetAsync($"/api/devices/{access.DeviceId}/offline"));
                return refused.Cause == "keyRefused" && refused.Refused >= 2;
            }, "les deux refus de la clé", 30);
        }
        catch (Exception e)
        {
            throw new Xunit.Sdk.XunitException($"{e.Message} (vu : {refused?.Cause}, {refused?.Refused} refus)");
        }
        Assert.True(refused!.Refused >= 2);
        Assert.Contains(refused.Steps, s => s.Contains("Changer la clé"));

        var member = await cloud.MemberAsync(boss, $"{Guid.NewGuid():N}@example.com", MemberRole.User, place.Id);
        var seenByMember = await ReadAsync<Seen>(member.GetAsync($"/api/devices/{access.DeviceId}/offline"));
        Assert.Equal("keyRefused", seenByMember.Cause);
        Assert.DoesNotContain(seenByMember.Steps, s => s.Contains("Changer la clé"));
    }

    [Fact]
    public async Task Une_carte_en_ligne_n_a_pas_de_diagnostic()
    {
        var boss = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(boss.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", place.Id, null)));
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<DeviceView>(boss.GetAsync($"/api/devices/{access.DeviceId}"))).Online, "l'appareil en ligne");

        Assert.Equal(HttpStatusCode.NoContent, (await boss.GetAsync($"/api/devices/{access.DeviceId}/offline")).StatusCode);
        Assert.DoesNotContain(access.DeviceId, (await ReadAsync<ListSeen>(boss.GetAsync("/api/devices"))).Causes.Keys);
    }

    [Fact]
    public async Task L_erreur_annoncee_par_la_carte_en_revenant_va_au_journal_puis_dans_l_encadre()
    {
        var boss = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(boss.PostAsJsonAsync("/api/devices", new DeviceRequest("Sonde", place.Id, null)));
        await using var card = cloud.Connectable(access);
        var at = DateTimeOffset.UtcNow.AddMinutes(-20);
        card.Health = new Kiwibi.Core.Messages.DeviceHealth(null, 30, null, new Kiwibi.Core.Messages.CardError("wifi_password", 37, at));
        await card.ConnectAsync();

        DeviceEvent? back = null;
        await CloudFixture.UntilAsync(async () =>
        {
            back = await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.DeviceId == access.DeviceId && e.Type == EventType.Online));
            return back is not null;
        }, "le retour en ligne");
        Assert.Equal(("wifi_password", "37"), (back!.Data["last_error"], back.Data["count"]));

        // Elle repart : Kiwibi se souvient de ce qu'elle avait vu.
        await card.DisconnectAsync();
        Seen? seen = null;
        await CloudFixture.UntilAsync(async () =>
        {
            var answer = await boss.GetAsync($"/api/devices/{access.DeviceId}/offline");
            if (answer.StatusCode != HttpStatusCode.OK) return false;
            seen = (await answer.Content.ReadFromJsonAsync<Seen>(Json))!;
            return true;
        }, "le diagnostic");
        Assert.Equal(("wifiPassword", "Mot de passe Wi-Fi refusé"), (seen!.Cause, seen.Name));
        var facts = await boss.GetFromJsonAsync<JsonElement>($"/api/devices/{access.DeviceId}/offline");
        Assert.Equal(37, facts.GetProperty("cardErrorCount").GetInt32());
    }
}
