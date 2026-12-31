using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Schedules;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

public class TimedRuleTests
{
    private static readonly Order Volume = new("volume", "Volume", 30, true,
        [new OrderParameter("value", "Volume", ParameterKind.Number, true, 0, 100, [])]);
    private static readonly Order Message = new("notify", "Message", 30, true, [new OrderParameter("text", "Texte", ParameterKind.Text, true, null, null, [])]);

    [Fact]
    public void Seul_un_reglage_dont_la_carte_dit_la_valeur_se_donne_pour_une_duree()
    {
        Assert.True(Timed.Fits(Volume));
        Assert.False(Timed.Fits(Message));
        Assert.False(Timed.Fits(new Order("reboot", "Redémarrer", 30, false, [])));
        Assert.Equal(new Dictionary<string, string> { ["value"] = "40" }, Timed.Before(Volume, new Dictionary<string, string> { ["value"] = "40" }));
        Assert.Null(Timed.Before(Volume, new Dictionary<string, string>()));
        Assert.Null(Timed.Before(Volume, new Dictionary<string, string> { ["value"] = "400" }));
        Assert.True(Timed.Same(Volume, new Dictionary<string, string> { ["value"] = "40" }, new Dictionary<string, string> { ["value"] = "40" }));
        Assert.False(Timed.Same(Volume, new Dictionary<string, string> { ["value"] = "40" }, new Dictionary<string, string> { ["value"] = "60" }));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1440, true)]
    [InlineData(1441, false)]
    public void Une_duree_va_d_une_minute_a_un_jour(int minutes, bool accepted) => Assert.Equal(accepted, Timed.Check(minutes) is null);
}

/// <summary>Les commandes à durée limitée : « allume la lampe pendant une heure ».</summary>
public partial class ScheduleTests
{
    private const string Paris = "Europe/Paris";

    private static Task<HttpResponseMessage> TimedAsync(HttpClient user, string device, string type, Dictionary<string, string> data, int? minutes) =>
        user.PostAsJsonAsync($"/api/devices/{device}/commands", new CommandRequest(type, data, minutes, Paris), Json);

    private static async Task<string?> StateAsync(HttpClient user, string device, string key) =>
        (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{device}"))).State.GetValueOrDefault(key);

    private async Task<(HttpClient User, string Device, Kiwibi.Simulator.SimulatedDevice Card)> LampAsync()
    {
        var user = await cloud.NewUserAsync();
        var (_, access) = await DeviceAsync(user);
        var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () => await StateAsync(user, access.DeviceId, "switch") == "off", "l'état de la lampe");
        return (user, access.DeviceId, card);
    }

    [Fact]
    public async Task Une_commande_pour_une_duree_remet_ensuite_la_valeur_d_avant()
    {
        var (user, device, card) = await LampAsync();
        await using var _ = card;
        var sent = await ReadAsync<DeviceCommandView>(TimedAsync(user, device, "switch", On, 30));
        Assert.Equal((30, false), (sent.Minutes, sent.Ending));
        await CloudFixture.UntilAsync(async () => await StateAsync(user, device, "switch") == "on", "la lampe allumée");

        var end = await OnlyAsync(user, device);
        Assert.Equal(("off", "on", "Test"), (end.Data["state"], end.Undoes!["state"], end.Author!.DisplayName));
        Assert.InRange(end.NextAt!.Value, sent.CreatedAt.AddMinutes(29.9), sent.CreatedAt.AddMinutes(30.1));

        // Prolongée de 15 minutes, puis une nouvelle durée : la valeur du tout début reste celle à remettre.
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync($"/api/schedules/{end.Id}/extend", new ExtendRequest(15), Json));
        Assert.Equal(end.NextAt.Value.AddMinutes(15), (await OnlyAsync(user, device)).NextAt);
        await ReadAsync<DeviceCommandView>(TimedAsync(user, device, "switch", On, 60));
        var longer = await OnlyAsync(user, device);
        Assert.Equal("off", longer.Data["state"]);
        Assert.InRange(longer.NextAt!.Value, DateTimeOffset.UtcNow.AddMinutes(59), DateTimeOffset.UtcNow.AddMinutes(61));

        await RunAsync(longer.NextAt.Value.AddSeconds(5));
        var ending = Assert.Single(await CommandsAsync(device), c => c.Ending);
        Assert.Equal(("off", true), (ending.Data["state"], ending.Scheduled));
        await CloudFixture.UntilAsync(async () => await StateAsync(user, device, "switch") == "off", "la lampe éteinte");
        Assert.Empty(await ListAsync(user, device));
    }

    [Fact]
    public async Task Rien_n_est_defait_si_le_reglage_a_change_entre_temps()
    {
        var (user, device, card) = await LampAsync();
        await using var _ = card;

        // Une nouvelle commande sur le même réglage remplace la fin prévue.
        await ReadAsync<DeviceCommandView>(TimedAsync(user, device, "switch", On, 30));
        // La lampe part éteinte : sans attendre qu'elle soit allumée, « éteinte » plus bas serait vu trop tôt, et
        // l'allumage arrivé ensuite ferait refuser la commande suivante (« déjà cette valeur »).
        await CloudFixture.UntilAsync(async () => await StateAsync(user, device, "switch") == "on", "la lampe allumée");
        await ReadAsync<DeviceCommandView>(TimedAsync(user, device, "switch", new() { ["state"] = "off" }, null));
        Assert.Empty(await ListAsync(user, device));

        // Changée sur la carte elle-même : à l'heure dite, rien ne part.
        await CloudFixture.UntilAsync(async () => await StateAsync(user, device, "switch") == "off", "la lampe éteinte");
        await ReadAsync<DeviceCommandView>(TimedAsync(user, device, "switch", On, 30));
        await CloudFixture.UntilAsync(async () => await StateAsync(user, device, "switch") == "on", "la lampe allumée");
        var at = (await OnlyAsync(user, device)).NextAt!.Value;
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, new Dictionary<string, string> { ["switch"] = "off" })));
        var before = (await CommandsAsync(device)).Count;
        await RunAsync(at.AddSeconds(5));
        Assert.Equal(before, (await CommandsAsync(device)).Count);
        Assert.Empty(await ListAsync(user, device));
    }

    [Fact]
    public async Task Une_duree_impossible_est_refusee_et_la_fin_d_une_duree_ne_se_modifie_pas()
    {
        var (user, device, card) = await LampAsync();
        await using var _ = card;
        foreach (var (type, data, minutes, reason) in new (string, Dictionary<string, string>, int, string)[]
        {
            ("switch", On, 0, "une minute à 24 heures"), ("switch", On, 1441, "une minute à 24 heures"),
            ("reboot", [], 10, "pas pour une durée"), ("switch", new() { ["state"] = "off" }, 10, "déjà cette valeur"),
        })
        {
            var refused = await TimedAsync(user, device, type, data, minutes);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains(reason, await refused.Content.ReadAsStringAsync());
        }
        Assert.Empty(await ListAsync(user, device));

        await ReadAsync<DeviceCommandView>(TimedAsync(user, device, "switch", On, 30));
        var end = await OnlyAsync(user, device);
        await StatusAsync(HttpStatusCode.NotFound, user.PutAsJsonAsync($"/api/schedules/{end.Id}", Evening(), Json));
        await StatusAsync(HttpStatusCode.NotFound, user.PutAsJsonAsync($"/api/schedules/{end.Id}/enabled", new EnableRequest(false), Json));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync($"/api/schedules/{end.Id}/extend", new ExtendRequest(1440), Json));
    }

    [Fact]
    public async Task Une_ampoule_retrouve_sa_luminosite_a_la_fin_d_une_duree()
    {
        const string salon = "a4c138963672c25b";
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        async Task<string?> BrightnessAsync() =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Elements.FirstOrDefault(e => e.Id == salon)?.State?.GetValueOrDefault("brightness");
        await CloudFixture.UntilAsync(async () => await BrightnessAsync() == "80", "l'ampoule");
        // L'état des ampoules peut arriver juste avant que la passerelle soit marquée en ligne.
        await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Online, "la passerelle en ligne");

        await ReadAsync<DeviceCommandView>(TimedAsync(user, access.DeviceId, "light.brightness", new() { [Elements.DataKey] = salon, ["value"] = "20" }, 10));
        await CloudFixture.UntilAsync(async () => await BrightnessAsync() == "20", "la nouvelle luminosité");
        var end = await OnlyAsync(user, access.DeviceId);
        Assert.Equal(("80", salon, "20"), (end.Data["value"], end.Data[Elements.DataKey], end.Undoes!["value"]));

        await RunAsync(end.NextAt!.Value.AddSeconds(5));
        await CloudFixture.UntilAsync(async () => await BrightnessAsync() == "80", "la luminosité d'avant");
    }

    [Fact]
    public async Task Hors_ligne_a_la_fin_d_une_duree_Kiwibi_previent_que_la_valeur_n_a_pas_ete_remise()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var (_, access) = await DeviceAsync(user);
        var at = DateTimeOffset.UtcNow;
        await using (var card = cloud.Connectable(access))
        {
            await card.ConnectAsync();
            await CloudFixture.UntilAsync(async () => await StateAsync(user, access.DeviceId, "switch") == "off", "l'état de la lampe");
            await ReadAsync<DeviceCommandView>(TimedAsync(user, access.DeviceId, "switch", On, 5));
            await CloudFixture.UntilAsync(async () => await StateAsync(user, access.DeviceId, "switch") == "on", "la lampe allumée");
            at = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;
        }
        await ConnectedAsync(user, access.DeviceId, online: false);
        await RunAsync(at.AddSeconds(5));
        await RunAsync(at.AddMinutes(11));
        await TellAsync(at.AddMinutes(12));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Fin d'une durée : Marche ou arrêt", mail.Subject);
        Assert.Contains("la valeur d'avant n'a pas été remise", mail.Content.Paragraphs[1]);
        Assert.Empty(await ListAsync(user, access.DeviceId));
    }
}
