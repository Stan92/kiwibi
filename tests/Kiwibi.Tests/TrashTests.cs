using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Trash;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>La corbeille : ce qui est supprimé revient tel quel pendant 30 jours, puis est effacé pour de bon.</summary>
[Collection(nameof(CloudCollection))]
public class TrashTests(CloudFixture cloud)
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

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<PlaceView> PlaceAsync(HttpClient user, string name) =>
        ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)));

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name = "Salon") =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));

    private static Task<Page<TrashItemView>> TrashAsync(HttpClient user) => ReadAsync<Page<TrashItemView>>(user.GetAsync("/api/trash"));

    private Task<int> EventsAsync(string device) =>
        cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().CountAsync(e => e.DeviceId == device));

    [Fact]
    public async Task Un_appareil_mis_a_la_corbeille_revient_avec_son_historique_et_sans_nouvelle_cle()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user, "Maison");
        var access = await DeviceAsync(user, place.Id);
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await CloudFixture.UntilAsync(async () =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Online, "l'appareil en ligne");

        (await user.DeleteAsync($"/api/devices/{access.DeviceId}")).EnsureSuccessStatusCode();
        // Coupée, et absente de partout ; son passé est gardé.
        await CloudFixture.UntilAsync(() => Task.FromResult(!card.IsConnected), "la coupure de la carte");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(access));
        await StatusAsync(HttpStatusCode.NotFound, user.GetAsync($"/api/devices/{access.DeviceId}"));
        Assert.Equal(0, (await ReadAsync<Page<EventView>>(user.GetAsync("/api/events"))).Total);
        Assert.True(await EventsAsync(access.DeviceId) > 0);

        var trash = await TrashAsync(user);
        var item = Assert.Single(trash.Items);
        Assert.Equal((TrashKind.Device, access.DeviceId, "Salon", "Maison"), (item.Kind, item.Id, item.Name, item.Place));
        Assert.False(string.IsNullOrEmpty(item.DeletedBy));
        Assert.Equal(TimeSpan.FromDays(30), item.ErasedAt - item.DeletedAt);
        Assert.Equal(1, await ReadAsync<int>(user.GetAsync("/api/trash/count")));

        (await user.PostAsync($"/api/trash/device/{access.DeviceId}/restore", null)).EnsureSuccessStatusCode();
        var back = await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"));
        Assert.True(back.Linked);
        Assert.NotEqual(0, (await ReadAsync<Page<EventView>>(user.GetAsync("/api/events"))).Total);
        Assert.Empty((await TrashAsync(user)).Items);
        // La même clé qu'avant ouvre de nouveau la porte.
        using var client = await cloud.RawAsync(access);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task Ce_qui_depend_d_un_element_a_la_corbeille_attend_qu_il_revienne()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user, "Garage");
        var access = await DeviceAsync(user, place.Id, "Porte");
        var rule = new AlertRuleRequest("Absente", null, access.DeviceId, AlertKind.Offline, null, null, null, 5);
        (await user.PostAsJsonAsync("/api/alert-rules", rule, Json)).EnsureSuccessStatusCode();
        var id = (await ReadAsync<List<AlertRuleView>>(user.GetAsync("/api/alert-rules"))).Single().Id;

        // Un lieu qui a encore un appareil ne part pas ; vidé, il part.
        await StatusAsync(HttpStatusCode.Conflict, user.DeleteAsync($"/api/places/{place.Id}"));
        (await user.DeleteAsync($"/api/alert-rules/{id}")).EnsureSuccessStatusCode();
        (await user.DeleteAsync($"/api/devices/{access.DeviceId}")).EnsureSuccessStatusCode();
        (await user.DeleteAsync($"/api/places/{place.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(
            [TrashKind.Device, TrashKind.Place, TrashKind.AlertRule],
            (await TrashAsync(user)).Items.Select(i => i.Kind).Order());
        Assert.Empty(await ReadAsync<List<PlaceSummaryView>>(user.GetAsync("/api/places")));

        // La règle attend son appareil ; l'appareil ramène son lieu.
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsync($"/api/trash/alertRule/{id}/restore", null));
        (await user.PostAsync($"/api/trash/device/{access.DeviceId}/restore", null)).EnsureSuccessStatusCode();
        Assert.Single(await ReadAsync<List<PlaceSummaryView>>(user.GetAsync("/api/places")));
        (await user.PostAsync($"/api/trash/alertRule/{id}/restore", null)).EnsureSuccessStatusCode();
        Assert.Single(await ReadAsync<List<AlertRuleView>>(user.GetAsync("/api/alert-rules")));
        Assert.Empty((await TrashAsync(user)).Items);
    }

    [Fact]
    public async Task Un_administrateur_ne_voit_et_n_efface_que_ses_lieux_avec_son_mot_de_passe()
    {
        var boss = await cloud.NewUserAsync();
        var mine = await PlaceAsync(boss, "Atelier");
        var other = await PlaceAsync(boss, "Bureau");
        var near = await DeviceAsync(boss, mine.Id, "Perceuse");
        var far = await DeviceAsync(boss, other.Id, "Imprimante");
        var admin = await cloud.MemberAsync(boss, $"admin-{Guid.NewGuid():N}@example.com", MemberRole.Administrator, mine.Id);
        (await boss.DeleteAsync($"/api/devices/{near.DeviceId}")).EnsureSuccessStatusCode();
        (await boss.DeleteAsync($"/api/devices/{far.DeviceId}")).EnsureSuccessStatusCode();
        (await boss.DeleteAsync($"/api/places/{other.Id}")).EnsureSuccessStatusCode();

        Assert.Equal(near.DeviceId, Assert.Single((await TrashAsync(admin)).Items).Id);
        // Un utilisateur n'a pas de corbeille, même pour ses lieux.
        var user = await cloud.MemberAsync(boss, $"user-{Guid.NewGuid():N}@example.com", MemberRole.User, mine.Id);
        await StatusAsync(HttpStatusCode.Forbidden, user.GetAsync("/api/trash"));
        await StatusAsync(HttpStatusCode.Forbidden, user.GetAsync("/api/trash/count"));
        await StatusAsync(HttpStatusCode.NotFound, admin.PostAsync($"/api/trash/device/{far.DeviceId}/restore", null));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PostAsync($"/api/trash/place/{other.Id}/restore", null));

        await StatusAsync(HttpStatusCode.BadRequest,
            admin.PostAsJsonAsync($"/api/trash/device/{near.DeviceId}/erase", new ConfirmRequest("Autre-mot-de-passe-9")));
        (await admin.PostAsJsonAsync($"/api/trash/empty", new ConfirmRequest(CloudFixture.Password))).EnsureSuccessStatusCode();
        Assert.False(await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().AnyAsync(d => d.Id == near.DeviceId)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cloud.RawAsync(near));
        // Ce qui n'est pas dans ses lieux reste.
        Assert.Equal(2, (await TrashAsync(boss)).Items.Count);

        (await boss.PostAsJsonAsync($"/api/trash/place/{other.Id}/erase", new ConfirmRequest(CloudFixture.Password))).EnsureSuccessStatusCode();
        Assert.Empty((await TrashAsync(boss)).Items);
        Assert.False(await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().AnyAsync(d => d.Id == far.DeviceId)));
    }

    [Fact]
    public async Task La_corbeille_s_efface_seule_apres_trente_jours()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user, "Cave");
        var old = await DeviceAsync(user, place.Id, "Vieille");
        var recent = await DeviceAsync(user, place.Id, "Récente");
        (await user.DeleteAsync($"/api/devices/{old.DeviceId}")).EnsureSuccessStatusCode();
        (await user.DeleteAsync($"/api/devices/{recent.DeviceId}")).EnsureSuccessStatusCode();
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == old.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.DeletedAt, DateTimeOffset.UtcNow.AddDays(-31))));

        await using (var scope = cloud.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TrashBin>().EraseExpiredAsync(CancellationToken.None);

        Assert.Equal(recent.DeviceId, Assert.Single((await TrashAsync(user)).Items).Id);
        Assert.False(await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().AnyAsync(d => d.Id == old.DeviceId)));
        Assert.Equal(0, await EventsAsync(old.DeviceId));
    }

    [Fact]
    public async Task Le_super_administrateur_est_prevenu_trois_jours_avant_un_seul_e_mail_par_jour()
    {
        var email = $"corbeille-{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user, "Grenier");
        var first = await DeviceAsync(user, place.Id, "Ventilateur");
        var second = await DeviceAsync(user, place.Id, "Radiateur");
        var later = await DeviceAsync(user, place.Id, "Lampe");
        foreach (var device in new[] { first, second, later })
            (await user.DeleteAsync($"/api/devices/{device.DeviceId}")).EnsureSuccessStatusCode();
        // Effacés dans 2 jours et demi et 3 jours et demi : le second part dans le même e-mail ; le troisième, dans 10 jours, pas encore.
        await AgeAsync(first, 27.5);
        await AgeAsync(second, 26.5);

        await WarnAsync();
        var mail = cloud.Mails.LastTo(email);
        Assert.Equal("Des appareils vont quitter la corbeille", mail?.Subject);
        Assert.Contains("ces 2 appareils", mail!.Content.Paragraphs[1]);
        Assert.Contains("Ventilateur, Radiateur", mail.Content.Paragraphs[1]);
        Assert.EndsWith("/trash", mail.Content.Button!.Url);

        // Rien de plus tant qu'aucun autre n'approche ; un appareil restauré puis remis repart de zéro.
        cloud.Mails.Forget(mail);
        await WarnAsync();
        Assert.Null(cloud.Mails.LastTo(email));
        (await user.PostAsync($"/api/trash/device/{first.DeviceId}/restore", null)).EnsureSuccessStatusCode();
        Assert.Null(await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters()
            .Where(d => d.Id == first.DeviceId).Select(d => d.TrashWarnedAt).SingleAsync()));
    }

    [Fact]
    public async Task Sans_e_mail_pour_la_corbeille_le_super_administrateur_n_est_pas_prevenu()
    {
        var email = $"corbeille-{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        await cloud.ChooseAsync(email, Topic.Trash, mail: false, push: false);
        var device = await DeviceAsync(user, (await PlaceAsync(user, "Cave")).Id, "Pompe");
        (await user.DeleteAsync($"/api/devices/{device.DeviceId}")).EnsureSuccessStatusCode();
        await AgeAsync(device, 27.5);

        await WarnAsync();
        Assert.Null(cloud.Mails.LastTo(email));
        // Rien de retenu pour plus tard : l'avertissement est compté comme fait.
        Assert.NotNull(await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters()
            .Where(d => d.Id == device.DeviceId).Select(d => d.TrashWarnedAt).SingleAsync()));
    }

    private Task<int> AgeAsync(DeviceKeyView device, double days) =>
        cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.DeletedAt, DateTimeOffset.UtcNow.AddDays(-days))));

    private async Task WarnAsync()
    {
        await using var scope = cloud.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TrashBin>().WarnAsync(CancellationToken.None);
    }
}
