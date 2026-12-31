using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.History;
using Kiwibi.Core.Places;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

public class RoomIconTests
{
    [Theory]
    [InlineData("Cuisine", "kitchen")]
    [InlineData("Chambre d’Inès", "bedroom")]
    [InlineData("Chambre des enfants", "kids")]
    [InlineData("Salle de bain", "bathroom")]
    [InlineData("Salle à manger", "dining")]
    [InlineData("Sous-sol", "basement")]
    [InlineData("Entrée", "entrance")]
    [InlineData("Living room", "living")]
    [InlineData("Kids' bedroom", "kids")]
    [InlineData("Chambre d'enfant", "kids")]
    [InlineData("Local 3", "other")]
    public void L_icone_se_devine_d_apres_le_nom(string name, string icon)
    {
        Assert.Equal(icon, RoomIcons.For(name));
        Assert.Contains(icon, RoomIcons.All);
    }

    [Fact]
    public void L_ecran_devine_l_icone_avec_les_memes_mots()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Kiwibi.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        // Une ligne par icône, écrite pareil des deux côtés : seuls ses textes comptent.
        string[] Lines(string file) => [.. File.ReadLines(Path.Combine([root.FullName, .. file.Split('/')]))
            .Select(line => string.Join('|', Regex.Matches(line, "\"([^\"]+)\"").Select(m => m.Groups[1].Value))).Where(line => line.Contains('|'))];
        var server = Lines("src/Kiwibi.Core/Places/RoomIcons.cs");
        Assert.Equal(15, server.Length);
        Assert.Equal(server, Lines("web/src/app/pages/rooms/room-icon.ts"));
    }
}

/// <summary>Les pièces d'un lieu : elles rangent, sans rien permettre ni interdire.</summary>
[Collection(nameof(CloudCollection))]
public class RoomTests(CloudFixture cloud)
{
    private const string Lamp = "a4c138963672c25b";
    private const string Other = "a4c138000000cd12";

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task IsAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<Guid> PlaceAsync(HttpClient user, string name) =>
        (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)))).Id;

    private static Task<RoomView> RoomAsync(HttpClient user, Guid place, string name) =>
        ReadAsync<RoomView>(user.PostAsJsonAsync("/api/rooms", new RoomRequest(place, name)));

    private static async Task<Dictionary<string, int>> RoomsAsync(HttpClient user) =>
        (await ReadAsync<List<RoomView>>(user.GetAsync("/api/rooms"))).ToDictionary(r => r.Name, r => r.Things);

    /// <summary>Une passerelle et ses deux ampoules.</summary>
    private async Task<string> GatewayAsync(HttpClient user, Guid place)
    {
        var device = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Passerelle", place, null)))).DeviceId;
        await SetLampsAsync(device, Lamp, Other);
        return device;
    }

    private Task SetLampsAsync(string device, params string[] lamps) =>
        cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Elements, lamps.Select(l => new Element(l, "light", l, true, new() { ["on"] = "on" })).ToList())));

    private static Task<HttpResponseMessage> PutAsync(HttpClient user, string device, Guid? room, string? element = null) =>
        user.PutAsJsonAsync($"/api/devices/{device}/room", new InRoomRequest(room, element));

    private static async Task<(Guid? Room, Dictionary<string, Guid> Lamps)> WhereAsync(HttpClient user, string device)
    {
        var view = await ReadAsync<JsonElement>(user.GetAsync($"/api/devices/{device}"));
        return (view.GetProperty("roomId").Deserialize<Guid?>(), view.GetProperty("elementRooms").EnumerateArray()
            .ToDictionary(e => e.GetProperty("element").GetString()!, e => e.GetProperty("roomId").GetGuid()));
    }

    [Fact]
    public async Task Une_piece_se_cree_se_renomme_et_n_a_pas_de_double_dans_son_lieu()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        var office = await PlaceAsync(user, "Bureau");
        var kitchen = await RoomAsync(user, home, "  Cuisine ");
        Assert.Equal(("Cuisine", "kitchen", 0), (kitchen.Name, kitchen.Icon, kitchen.Things));

        await IsAsync(HttpStatusCode.Conflict, user.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "cuisine")));
        await IsAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/rooms", new RoomRequest(home, " ")));
        await IsAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "Salon", "fusée")));
        await IsAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/rooms", new RoomRequest(Guid.NewGuid(), "Salon")));
        await RoomAsync(user, office, "Cuisine");   // dans un autre lieu, c'est une autre pièce

        await IsAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/rooms/{kitchen.Id}", new RoomRequest(home, "Salon")));
        var renamed = (await ReadAsync<List<RoomView>>(user.GetAsync("/api/rooms"))).Single(r => r.Id == kitchen.Id);
        Assert.Equal(("Salon", "living"), (renamed.Name, renamed.Icon));

        // Celles d'un autre compte n'existent pas.
        var stranger = await cloud.NewUserAsync();
        Assert.Empty(await RoomsAsync(stranger));
        await IsAsync(HttpStatusCode.NotFound, stranger.PutAsJsonAsync($"/api/rooms/{kitchen.Id}", new RoomRequest(home, "Vol")));
        await IsAsync(HttpStatusCode.NotFound, stranger.DeleteAsync($"/api/rooms/{kitchen.Id}"));
    }

    [Fact]
    public async Task Un_lieu_a_trente_pieces_au_plus()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        for (var i = 1; i <= Room.MaxPerPlace; i++) await RoomAsync(user, home, $"Pièce {i}");
        await IsAsync(HttpStatusCode.Conflict, user.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "Une de trop")));
    }

    [Fact]
    public async Task Une_ampoule_n_a_que_sa_piece_a_elle_jamais_celle_de_sa_passerelle()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        var office = await PlaceAsync(user, "Bureau");
        var (living, bedroom, away) = (await RoomAsync(user, home, "Salon"), await RoomAsync(user, home, "Chambre"), await RoomAsync(user, office, "Accueil"));
        var device = await GatewayAsync(user, home);

        await IsAsync(HttpStatusCode.BadRequest, PutAsync(user, device, away.Id));   // une pièce d'un autre lieu
        await IsAsync(HttpStatusCode.BadRequest, PutAsync(user, device, bedroom.Id, "inconnue"));
        await IsAsync(HttpStatusCode.NotFound, PutAsync(user, "inconnu", living.Id));

        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, living.Id));
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, bedroom.Id, Lamp));
        Assert.Equal((1, 1), (await RoomsAsync(user) is var rooms ? (rooms["Salon"], rooms["Chambre"]) : default));
        var (room, lamps) = await WhereAsync(user, device);
        Assert.Equal((living.Id, bedroom.Id), (room, Assert.Single(lamps).Value));

        // Retirée de la passerelle, elle ne compte plus ; sans choix, elle n'a pas de pièce.
        await SetLampsAsync(device, Other);
        Assert.Equal(0, (await RoomsAsync(user))["Chambre"]);
        await SetLampsAsync(device, Lamp, Other);
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, null, Lamp));
        Assert.Equal((1, 0), (await RoomsAsync(user) is var after ? (after["Salon"], after["Chambre"]) : default));

        // Modifier l'appareil sans changer de lieu garde sa pièce ; changer de lieu la fait perdre, à lui et à ses ampoules.
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, bedroom.Id, Lamp));
        await IsAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/devices/{device}", new DeviceRequest("Home", home, null)));
        Assert.Equal(living.Id, (await WhereAsync(user, device)).Room);
        await IsAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/devices/{device}", new DeviceRequest("Home", office, null)));
        (room, lamps) = await WhereAsync(user, device);
        Assert.Null(room);
        Assert.Empty(lamps);
    }

    [Fact]
    public async Task La_liste_se_range_par_piece_et_un_objet_ailleurs_que_sa_carte_a_sa_ligne()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        var device = await GatewayAsync(user, home);
        async Task<string> AddAsync(string name, Guid? room = null) =>
            (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, home, null, RoomId: room)))).DeviceId;
        async Task<string[]> ListAsync(string query = "") => [.. (await ReadAsync<JsonElement>(user.GetAsync($"/api/devices{query}")))
            .GetProperty("page").GetProperty("items").EnumerateArray().Select(d => d.GetProperty("row").GetString() ?? d.GetProperty("name").GetString()!)];
        await AddAsync("Arrosage");
        Assert.Equal(["Arrosage", "Passerelle"], await ListAsync());   // sans pièce, par nom

        var (living, bedroom) = (await RoomAsync(user, home, "Salon"), await RoomAsync(user, home, "Chambre"));
        await AddAsync("Capteur", living.Id);
        await IsAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/devices", new DeviceRequest("Ailleurs", home, null, RoomId: Guid.NewGuid())));
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, living.Id));
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, bedroom.Id, Lamp));

        // Chambre, Salon, puis sans affectation : l'autre ampoule, dont la passerelle est au salon.
        Assert.Equal([Lamp, "Capteur", "Passerelle", "Arrosage", Other], await ListAsync());
        Assert.Equal([Lamp], await ListAsync($"?room={bedroom.Id}"));
        Assert.Equal(["Capteur", "Passerelle"], await ListAsync($"?room={living.Id}"));
        Assert.Equal([Lamp], await ListAsync($"?search={Lamp[..8]}"));

        // Au même endroit que sa carte, elle est sous elle : une ligne à elle seulement si la recherche ne garde pas la carte.
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, living.Id, Other));
        Assert.Equal([Lamp, "Capteur", "Passerelle", "Arrosage"], await ListAsync());
        Assert.Equal([Other], await ListAsync($"?search={Other}"));
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, null, Other));

        var things = await ReadAsync<List<ThingView>>(user.GetAsync("/api/rooms/things"));
        // Chaque carte avec ses objets ; celles à qui il manque une pièce d'abord.
        Assert.Equal(["Arrosage", "Passerelle", Lamp, Other, "Capteur"], things.Select(t => t.Name));
        Assert.Equal(("Passerelle", bedroom.Id), (things[2].Holder, things[2].RoomId));
        Assert.Null(things[3].RoomId);   // sa passerelle est au salon, pas elle
    }

    [Fact]
    public async Task Supprimer_une_piece_ne_supprime_rien_d_autre()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        var living = await RoomAsync(user, home, "Salon");
        var device = await GatewayAsync(user, home);
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, living.Id));
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, living.Id, Lamp));

        await IsAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/rooms/{living.Id}"));

        Assert.Empty(await RoomsAsync(user));
        var (room, lamps) = await WhereAsync(user, device);
        Assert.Null(room);
        Assert.Empty(lamps);
    }

    [Fact]
    public async Task Tout_le_monde_voit_les_pieces_de_ses_lieux_seul_un_administrateur_range_et_seul_le_super_administrateur_cree_des_pieces()
    {
        var boss = await cloud.NewUserAsync();
        var (home, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var (living, reception) = (await RoomAsync(boss, home, "Salon"), await RoomAsync(boss, office, "Accueil"));
        var device = await GatewayAsync(boss, home);
        var member = await cloud.MemberAsync(boss, $"{Guid.NewGuid():N}@example.com", MemberRole.User, home);
        var manager = await cloud.MemberAsync(boss, $"{Guid.NewGuid():N}@example.com", MemberRole.Administrator, home);

        Assert.Equal(["Salon"], (await RoomsAsync(member)).Keys);
        await IsAsync(HttpStatusCode.Forbidden, member.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "Cuisine")));
        await IsAsync(HttpStatusCode.Forbidden, member.DeleteAsync($"/api/rooms/{living.Id}"));
        await IsAsync(HttpStatusCode.Forbidden, PutAsync(member, device, living.Id));

        await IsAsync(HttpStatusCode.NoContent, PutAsync(manager, device, living.Id));
        await IsAsync(HttpStatusCode.BadRequest, PutAsync(manager, device, reception.Id));
        await IsAsync(HttpStatusCode.NoContent, PutAsync(manager, device, null));
        await IsAsync(HttpStatusCode.Forbidden, manager.PostAsJsonAsync("/api/rooms", new RoomRequest(home, "Cuisine")));
        await IsAsync(HttpStatusCode.Forbidden, manager.PutAsJsonAsync($"/api/rooms/{living.Id}", new RoomRequest(home, "Cuisine")));
        await IsAsync(HttpStatusCode.Forbidden, manager.DeleteAsync($"/api/rooms/{living.Id}"));
    }

    [Fact]
    public async Task Les_pieces_se_cherchent_et_leurs_changements_sont_notes()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        var room = await RoomAsync(user, home, "Véranda");
        var device = await GatewayAsync(user, home);
        await IsAsync(HttpStatusCode.NoContent, PutAsync(user, device, room.Id));

        var found = Assert.Single((await ReadAsync<List<JsonElement>>(user.GetAsync("/api/search?q=veranda"))), r => r.GetProperty("key").GetString() == $"room:{room.Id}");
        Assert.Equal(room.Id.ToString(), found.GetProperty("query").GetProperty("room").GetString());

        await IsAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/rooms/{room.Id}"));
        var lines = await cloud.QueryAsync(db => db.SettingChanges.IgnoreQueryFilters().Where(c => c.PlaceIds.Contains(home)).OrderBy(c => c.At).ThenBy(c => c.Id).ToListAsync());
        Assert.Equal([ChangeAction.Created, ChangeAction.Deleted], lines.Where(l => l.Subject == ChangeSubject.Room).Select(l => l.Action));
        Assert.Contains(lines, l => l.TargetId == device && l.Fields.Contains(new FieldChange("room", null, "Véranda")));
    }
}
