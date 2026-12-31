using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Kiwibi.Tests;

/// <summary>Les trois rôles, et ce que chacun voit ou modifie selon ses lieux.</summary>
[Collection(nameof(CloudCollection))]
public class RoleTests(CloudFixture cloud)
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

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode,
            $"attendu {(int)expected}, reçu {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<Guid> PlaceAsync(HttpClient boss, string name) =>
        (await ReadAsync<PlaceView>(boss.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place) =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Capteur", place, null)));

    private static Task<HttpResponseMessage> AddAsync(HttpClient by, string email, MemberRole role, params Guid[] places) =>
        by.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", email, role, places), Json);

    private static Task<HttpResponseMessage> UpdateAsync(HttpClient by, Guid id, MemberRole role, params Guid[] places) =>
        by.PutAsJsonAsync($"/api/users/{id}", new UpdateUserRequest(role, places), Json);

    private static async Task<List<UserView>> UsersAsync(HttpClient by, string query = "") =>
        (await ReadAsync<Page<UserView>>(by.GetAsync($"/api/users{query}"))).Items;

    private static Task<HttpResponseMessage> AcceptAsync(HttpClient client, string? token) =>
        client.PostAsJsonAsync("/api/auth/invitation/accept", new AcceptInvitationRequest(token, CloudFixture.Password));

    /// <summary>Un membre invité, qui a choisi son mot de passe et s'est connecté.</summary>
    private async Task<(HttpClient Client, Guid Id)> MemberAsync(HttpClient by, MemberRole role, params Guid[] places)
    {
        var invitation = await ReadAsync<InvitationView>(AddAsync(by, NewEmail(), role, places));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await AcceptAsync(client, invitation.Token));
        return (client, invitation.UserId);
    }

    [Fact]
    public async Task Un_utilisateur_consulte_ses_lieux_et_ne_modifie_rien()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var (mine, other) = ((await DeviceAsync(boss, home)).DeviceId, (await DeviceAsync(boss, office)).DeviceId);
        var (user, id) = await MemberAsync(boss, MemberRole.User, home);

        Assert.Equal(home, Assert.Single(await ReadAsync<List<PlaceView>>(user.GetAsync("/api/places"))).Id);
        Assert.Equal(mine, Assert.Single((await ReadAsync<DeviceListView>(user.GetAsync("/api/devices"))).Page.Items).Id);
        await StatusAsync(HttpStatusCode.OK, user.GetAsync($"/api/devices/{mine}"));
        await StatusAsync(HttpStatusCode.NotFound, user.GetAsync($"/api/devices/{other}"));

        foreach (var refused in new[]
                 {
                     user.PostAsJsonAsync("/api/places", new PlaceRequest("Non", null)),
                     user.PutAsJsonAsync($"/api/places/{home}", new PlaceRequest("Non", null)),
                     user.DeleteAsync($"/api/places/{home}"),
                     user.PostAsJsonAsync("/api/devices", new DeviceRequest("Non", home, null)),
                     user.PutAsJsonAsync($"/api/devices/{mine}", new DeviceRequest("Non", home, null)),
                     user.DeleteAsync($"/api/devices/{mine}"),
                     user.PostAsync($"/api/devices/{mine}/key", null),
                     user.PostAsJsonAsync($"/api/devices/{mine}/unlink", new ConfirmRequest(CloudFixture.Password)),
                     user.PostAsJsonAsync($"/api/devices/{mine}/commands", new CommandRequest("reboot", null)),
                     user.GetAsync("/api/users"),
                     AddAsync(user, NewEmail(), MemberRole.User, home),
                     UpdateAsync(user, id, MemberRole.Administrator, home),
                     user.DeleteAsync($"/api/users/{id}"),
                 })
            await StatusAsync(HttpStatusCode.Forbidden, refused);

        // Son propre profil reste à lui.
        await StatusAsync(HttpStatusCode.OK, user.PostAsync("/api/me/two-factor/prepare", null));
    }

    [Fact]
    public async Task Un_administrateur_gere_les_appareils_de_ses_lieux_seulement()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var other = (await DeviceAsync(boss, office)).DeviceId;
        var (admin, _) = await MemberAsync(boss, MemberRole.Administrator, home);

        var mine = (await DeviceAsync(admin, home)).DeviceId;
        await StatusAsync(HttpStatusCode.NoContent, admin.PutAsJsonAsync($"/api/devices/{mine}", new DeviceRequest("Salon", home, null)));
        await StatusAsync(HttpStatusCode.OK, admin.PutAsJsonAsync($"/api/places/{home}", new PlaceRequest("Chez nous", null)));

        // Ni chez les autres, ni en y déplaçant un des siens.
        await StatusAsync(HttpStatusCode.BadRequest, admin.PostAsJsonAsync("/api/devices", new DeviceRequest("Non", office, null)));
        await StatusAsync(HttpStatusCode.BadRequest, admin.PutAsJsonAsync($"/api/devices/{mine}", new DeviceRequest("Non", office, null)));
        await StatusAsync(HttpStatusCode.NotFound, admin.PutAsJsonAsync($"/api/devices/{other}", new DeviceRequest("Non", home, null)));
        await StatusAsync(HttpStatusCode.NotFound, admin.DeleteAsync($"/api/devices/{other}"));
        await StatusAsync(HttpStatusCode.NotFound, admin.PostAsync($"/api/devices/{other}/key", null));
        await StatusAsync(HttpStatusCode.NotFound, admin.PostAsJsonAsync($"/api/devices/{other}/commands", new CommandRequest("reboot", null)));
        await StatusAsync(HttpStatusCode.NotFound, admin.PutAsJsonAsync($"/api/places/{office}", new PlaceRequest("Non", null)));

        // Créer ou supprimer un lieu est réservé au super administrateur.
        await StatusAsync(HttpStatusCode.NoContent, admin.DeleteAsync($"/api/devices/{mine}"));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PostAsJsonAsync("/api/places", new PlaceRequest("Non", null)));
        await StatusAsync(HttpStatusCode.Forbidden, admin.DeleteAsync($"/api/places/{home}"));
        await StatusAsync(HttpStatusCode.NoContent, boss.DeleteAsync($"/api/places/{home}"));
        Assert.Empty(await ReadAsync<List<PlaceView>>(admin.GetAsync("/api/places")));
    }

    [Fact]
    public async Task Un_utilisateur_qui_a_aussi_d_autres_lieux_peut_etre_retire_mais_pas_supprime()
    {
        var boss = await cloud.NewUserAsync();
        Guid[] places = [await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"), await PlaceAsync(boss, "Atelier")];
        var (admin, _) = await MemberAsync(boss, MemberRole.Administrator, places[0]);
        var (user, id) = await MemberAsync(boss, MemberRole.User, places);

        // L'administrateur sait qu'il y a d'autres lieux, sans savoir lesquels.
        var seen = (await UsersAsync(admin)).Single(u => u.Id == id);
        Assert.Equal([places[0]], seen.Places);
        Assert.True(seen is { HasOtherPlaces: true, CanEdit: true, CanDelete: false });

        await StatusAsync(HttpStatusCode.Conflict, admin.DeleteAsync($"/api/users/{id}"));
        Assert.Equal(3, (await ReadAsync<List<PlaceView>>(user.GetAsync("/api/places"))).Count);

        // Il peut lui retirer le sien : les deux autres restent.
        await StatusAsync(HttpStatusCode.NoContent, UpdateAsync(admin, id, MemberRole.User));
        Assert.Equal(places[1..].Order(), (await ReadAsync<List<PlaceView>>(user.GetAsync("/api/places"))).Select(p => p.Id).Order());

        // Sans lieu en commun, il ne le voit plus et ne peut plus rien sur lui.
        Assert.DoesNotContain(await UsersAsync(admin), u => u.Id == id);
        await StatusAsync(HttpStatusCode.NotFound, admin.DeleteAsync($"/api/users/{id}"));
        await StatusAsync(HttpStatusCode.NotFound, UpdateAsync(admin, id, MemberRole.User, places[0]));

        // Le super administrateur, lui, peut.
        await StatusAsync(HttpStatusCode.NoContent, boss.DeleteAsync($"/api/users/{id}"));
        await StatusAsync(HttpStatusCode.Unauthorized, user.GetAsync("/api/me"));
    }

    [Fact]
    public async Task Un_administrateur_supprime_un_utilisateur_qui_n_a_que_ses_lieux()
    {
        var boss = await cloud.NewUserAsync();
        var (home, garden) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Jardin"));
        var (admin, _) = await MemberAsync(boss, MemberRole.Administrator, home, garden);
        var (user, id) = await MemberAsync(admin, MemberRole.User, home, garden);

        // Lui retirer tous ses lieux n'a pas de sens : il faut le supprimer.
        await StatusAsync(HttpStatusCode.BadRequest, UpdateAsync(admin, id, MemberRole.User));
        await StatusAsync(HttpStatusCode.NoContent, UpdateAsync(admin, id, MemberRole.User, home));
        Assert.Single(await ReadAsync<List<PlaceView>>(user.GetAsync("/api/places")));

        await StatusAsync(HttpStatusCode.NoContent, admin.DeleteAsync($"/api/users/{id}"));
        await StatusAsync(HttpStatusCode.Unauthorized, user.GetAsync("/api/me"));
    }

    [Fact]
    public async Task Un_administrateur_ne_touche_ni_au_super_administrateur_ni_aux_administrateurs()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var bossId = Assert.Single(await UsersAsync(boss)).Id;
        var (admin, adminId) = await MemberAsync(boss, MemberRole.Administrator, home);
        var (_, colleague) = await MemberAsync(boss, MemberRole.Administrator, home);
        var (_, user) = await MemberAsync(admin, MemberRole.User, home);

        await StatusAsync(HttpStatusCode.NotFound, admin.DeleteAsync($"/api/users/{bossId}"));
        await StatusAsync(HttpStatusCode.NotFound, UpdateAsync(admin, bossId, MemberRole.User, home));
        foreach (var id in new[] { adminId, colleague })
        {
            await StatusAsync(HttpStatusCode.Forbidden, admin.DeleteAsync($"/api/users/{id}"));
            await StatusAsync(HttpStatusCode.Forbidden, UpdateAsync(admin, id, MemberRole.User, home));
        }

        // Il ne donne pas plus de droits ou de lieux qu'il n'en a.
        await StatusAsync(HttpStatusCode.Forbidden, AddAsync(admin, NewEmail(), MemberRole.Administrator, home));
        await StatusAsync(HttpStatusCode.Forbidden, UpdateAsync(admin, user, MemberRole.Administrator, home));
        await StatusAsync(HttpStatusCode.BadRequest, AddAsync(admin, NewEmail(), MemberRole.User, home, office));
        await StatusAsync(HttpStatusCode.BadRequest, UpdateAsync(admin, user, MemberRole.User, home, office));

        // Personne ne modifie le super administrateur, pas même lui, et il n'y en a qu'un.
        await StatusAsync(HttpStatusCode.Forbidden, boss.DeleteAsync($"/api/users/{bossId}"));
        await StatusAsync(HttpStatusCode.Forbidden, UpdateAsync(boss, bossId, MemberRole.User, home));
        await StatusAsync(HttpStatusCode.Forbidden, AddAsync(boss, NewEmail(), MemberRole.SuperAdministrator, home));
        await StatusAsync(HttpStatusCode.NoContent, UpdateAsync(boss, user, MemberRole.Administrator, home, office));
    }

    [Fact]
    public async Task Ajouter_un_membre_deja_connu_lui_donne_le_lieu_en_plus()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var (admin, _) = await MemberAsync(boss, MemberRole.Administrator, home);
        var email = NewEmail();
        var first = await ReadAsync<InvitationView>(AddAsync(boss, email, MemberRole.User, office));

        var again = await ReadAsync<InvitationView>(AddAsync(admin, email, MemberRole.User, home));
        Assert.Equal((first.UserId, null), (again.UserId, again.Token));
        Assert.Equal(new[] { home, office }.Order(), (await UsersAsync(boss)).Single(u => u.Id == first.UserId).Places.Order());

        // Un utilisateur d'un autre compte n'est pas pris au passage.
        var stranger = NewEmail();
        await cloud.NewUserAsync(stranger);
        await StatusAsync(HttpStatusCode.Conflict, AddAsync(boss, stranger, MemberRole.User, home));
    }

    [Fact]
    public async Task Une_invitation_ne_sert_qu_une_fois_et_peut_etre_refaite()
    {
        var boss = await cloud.NewUserAsync();
        var home = await PlaceAsync(boss, "Maison");
        var email = NewEmail();
        var lost = await ReadAsync<InvitationView>(AddAsync(boss, email, MemberRole.User, home));
        Assert.True((await UsersAsync(boss)).Single(u => u.Id == lost.UserId).Invited);

        var client = cloud.CreateClient();
        await StatusAsync(HttpStatusCode.BadRequest, client.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, "")));

        var fresh = await ReadAsync<InvitationView>(boss.PostAsync($"/api/users/{lost.UserId}/invitation", null));
        await StatusAsync(HttpStatusCode.BadRequest, AcceptAsync(client, lost.Token));
        var invited = await ReadAsync<InvitedView>(
            client.PostAsJsonAsync("/api/auth/invitation", new InvitationRequest(fresh.Token)));
        Assert.Equal(email, invited.Email);

        await CloudFixture.UseTokenAsync(client, await AcceptAsync(client, fresh.Token));
        Assert.Equal(MemberRole.User, (await ReadAsync<ProfileView>(client.GetAsync("/api/me"))).Role);
        await StatusAsync(HttpStatusCode.BadRequest, AcceptAsync(cloud.CreateClient(), fresh.Token));
        await StatusAsync(HttpStatusCode.Conflict, boss.PostAsync($"/api/users/{lost.UserId}/invitation", null));
    }

    [Fact]
    public async Task Les_listes_se_lisent_par_pages_avec_recherche()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        Task<DeviceKeyView> NamedAsync(string name, Guid place) =>
            ReadAsync<DeviceKeyView>(boss.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));
        for (var i = 1; i <= 11; i++) await NamedAsync($"Capteur {i:00}", home);
        var hall = await NamedAsync("Entrée 100%", office);
        Task<DeviceListView> ListAsync(HttpClient by, string query) => ReadAsync<DeviceListView>(by.GetAsync($"/api/devices?{query}"));

        var first = await ListAsync(boss, "");
        Assert.Equal((10, 12, 1, 0, 12), (first.Page.Items.Count, first.Page.Total, first.Page.Number, first.Online, first.Offline));
        var second = await ListAsync(boss, "page=2");
        Assert.Equal(["Capteur 11", "Entrée 100%"], second.Page.Items.Select(d => d.Name));
        // Une page qui n'existe pas, ou plus, rend la plus proche.
        Assert.Equal(2, (await ListAsync(boss, "page=99")).Page.Number);
        Assert.Equal(1, (await ListAsync(boss, "page=-5")).Page.Number);

        foreach (var search in new[] { "ENTREE", "entrée", "0%25", hall.DeviceId[2..9].ToUpperInvariant() })
            Assert.Equal(hall.DeviceId, Assert.Single((await ListAsync(boss, $"search={search}")).Page.Items).Id);
        Assert.Empty((await ListAsync(boss, "search=_%5C_")).Page.Items);
        Assert.Equal(11, (await ListAsync(boss, $"place={home}")).Page.Total);
        // Le filtre d'état ne change pas les compteurs, qui servent à le choisir.
        var online = await ListAsync(boss, "online=true");
        Assert.Equal((0, 12), (online.Page.Total, online.Offline));

        // Un membre limité à un lieu ne trouve et ne compte rien d'ailleurs.
        var (admin, _) = await MemberAsync(boss, MemberRole.Administrator, home);
        Assert.Equal(11, (await ListAsync(admin, "")).Page.Total);
        Assert.Equal(0, (await ListAsync(admin, "search=entree")).Offline);
        Assert.Equal((11, 11), (await ReadAsync<List<PlaceSummaryView>>(admin.GetAsync("/api/places"))).Select(p => (p.Devices, p.Offline)).Single());
        var email = NewEmail();
        await ReadAsync<InvitationView>(AddAsync(boss, email, MemberRole.User, office));
        Assert.Equal(email, Assert.Single(await UsersAsync(boss, $"?search={email[..20].ToUpperInvariant()}")).Email);
        Assert.Empty(await UsersAsync(admin, $"?search={email}"));
    }

    [Fact]
    public async Task Les_comptes_restent_separes()
    {
        var (boss, other) = (await cloud.NewUserAsync(), await cloud.NewUserAsync());
        var (mine, theirs) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(other, "Ailleurs"));
        var (_, id) = await MemberAsync(other, MemberRole.User, theirs);

        Assert.DoesNotContain(await UsersAsync(boss), u => u.Id == id);
        await StatusAsync(HttpStatusCode.NotFound, boss.DeleteAsync($"/api/users/{id}"));
        await StatusAsync(HttpStatusCode.NotFound, UpdateAsync(boss, id, MemberRole.User, mine));
        await StatusAsync(HttpStatusCode.BadRequest, AddAsync(boss, NewEmail(), MemberRole.User, theirs));
    }

    [Fact]
    public async Task Les_mesures_et_les_annonces_en_direct_suivent_les_lieux()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var (mine, other) = (await DeviceAsync(boss, home), await DeviceAsync(boss, office));
        var (user, _) = await MemberAsync(boss, MemberRole.User, home);

        var (forUser, forBoss) = (new ConcurrentBag<string>(), new ConcurrentBag<string>());
        await using var userLive = await LiveAsync(user, forUser);
        await using var bossLive = await LiveAsync(boss, forBoss);
        // L'autre lieu d'abord : quand l'annonce du sien arrive, celle de l'autre serait déjà là.
        await using var far = cloud.Connectable(other);
        await far.ConnectAsync();
        await far.MeasureAsync(new() { ["temperature"] = 5 });
        await CloudFixture.UntilAsync(() => Task.FromResult(forBoss.Contains(other.DeviceId)), "l'annonce au super administrateur");
        await using var near = cloud.Connectable(mine);
        await near.ConnectAsync();
        await near.MeasureAsync(new() { ["temperature"] = 20 });
        await CloudFixture.UntilAsync(() => Task.FromResult(forUser.Contains(mine.DeviceId)), "l'annonce à l'utilisateur");
        Assert.DoesNotContain(other.DeviceId, forUser);

        Task<List<MeasurePoint>> PointsAsync(HttpClient by, string device) =>
            ReadAsync<List<MeasurePoint>>(by.GetAsync($"/api/devices/{device}/measurements?metric=temperature&hours=1"));
        await CloudFixture.UntilAsync(async () => (await PointsAsync(user, mine.DeviceId)).Count > 0, "sa mesure");
        Assert.NotEmpty(await PointsAsync(boss, other.DeviceId));
        Assert.Empty(await PointsAsync(user, other.DeviceId));

        var events = await ReadAsync<Page<EventView>>(user.GetAsync("/api/events"));
        Assert.Equal(mine.DeviceId, Assert.Single(events.Items).DeviceId);
    }

    private async Task<HubConnection> LiveAsync(HttpClient user, ConcurrentBag<string> devices)
    {
        var connection = new HubConnectionBuilder().WithUrl(new Uri(cloud.Server.BaseAddress, LiveHub.Path), options =>
        {
            options.Transports = HttpTransportType.LongPolling;   // le serveur de test n'ouvre pas de vrai WebSocket
            options.HttpMessageHandlerFactory = _ => cloud.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult(user.DefaultRequestHeaders.Authorization!.Parameter);
        }).Build();
        connection.On<string, string>("changed", (_, device) => devices.Add(device));
        await connection.StartAsync();
        return connection;
    }
}
