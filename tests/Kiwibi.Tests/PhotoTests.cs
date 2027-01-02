using System.Net;
using System.Net.Http.Json;
using System.Text;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Photos;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Messages;
using Kiwibi.Simulator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kiwibi.Tests;

public class PhotoMessageTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, (byte)'\n', 1, 2, 3];
    private static Report Person(byte[] jpeg) => new("p-1", null, "person", new Dictionary<string, string> { ["score"] = "66" }) { Jpeg = jpeg };

    [Fact]
    public void Une_photo_garde_sa_description_et_son_image()
    {
        var read = DeviceMessages.ReadPhoto(DeviceMessages.WritePhoto(Person(Jpeg)));
        Assert.Equal(("p-1", "person", "66"), (read.Value!.Id, read.Value.Type, read.Value.Data["score"]));
        Assert.Equal(Jpeg, read.Value.Jpeg.ToArray());
    }

    [Fact]
    public void Ce_qui_n_est_pas_une_photo_est_refuse_avec_son_identifiant()
    {
        Assert.Equal("p-1", DeviceMessages.ReadPhoto(DeviceMessages.WritePhoto(Person("<html>"u8.ToArray()))) is { Value: null } refused ? refused.Id : null);
        Assert.Null(DeviceMessages.ReadPhoto(DeviceMessages.WritePhoto(Person([.. Jpeg, .. new byte[DeviceMessages.MaxPhotoBytes]]))).Value);
        Assert.Null(DeviceMessages.ReadPhoto(Encoding.UTF8.GetBytes("""{"id":"p-1","type":"person"}""")).Value);
        Assert.Null(DeviceMessages.ReadPhoto("illisible\n"u8.ToArray()).Value);
    }
}

[Collection(nameof(CloudCollection))]
public class PhotoTests(CloudFixture cloud)
{
    /// <summary>Plus grande que la limite des autres messages.</summary>
    internal static byte[] NewJpeg()
    {
        var jpeg = new byte[40_000];
        Random.Shared.NextBytes(jpeg);
        (jpeg[0], jpeg[1], jpeg[2]) = (0xFF, 0xD8, 0xFF);
        return jpeg;
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<Page<PhotoView>> PhotosAsync(HttpClient user, string device) =>
        ReadAsync<Page<PhotoView>>(user.GetAsync($"/api/devices/{device}/photos"));

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient user, string device, params Guid[]? ids) =>
        user.PostAsJsonAsync($"/api/devices/{device}/photos/delete", new PhotoSelection(ids));

    private async Task<(HttpClient User, DeviceKeyView Access, SimulatedDevice Device)> NewCameraAsync()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Entrée", place.Id, null)));
        var device = cloud.Connectable(access);
        await device.ConnectAsync();
        return (user, access, device);
    }

    [Fact]
    public async Task Une_photo_arrive_une_seule_fois_et_peut_etre_effacee()
    {
        var (user, access, device) = await NewCameraAsync();
        await using var _ = device;
        var jpeg = NewJpeg();
        await device.PhotoAsync("person", new() { ["score"] = "66" }, jpeg, "photo-1");
        await device.PhotoAsync("person", new() { ["score"] = "66" }, jpeg, "photo-1");   // l'accusé s'était perdu
        await device.PhotoAsync("motion", new() { ["score"] = "12" }, NewJpeg(), "photo-2");
        await CloudFixture.UntilAsync(async () => (await PhotosAsync(user, access.DeviceId)).Items.Any(p => p.Signal == "motion"), "les photos");

        var photos = await PhotosAsync(user, access.DeviceId);
        Assert.Equal(2, photos.Total);
        var person = photos.Items.Single(p => p.Signal == "person");
        Assert.Equal("66", person.Data["score"]);

        var image = await user.GetAsync($"/api/photos/{person.Id}");
        Assert.Equal(("image/jpeg", "no-store"), (image.Content.Headers.ContentType!.MediaType, image.Headers.CacheControl!.ToString()));
        Assert.Equal(jpeg, await image.Content.ReadAsByteArrayAsync());

        // Dans la base, elle est chiffrée.
        var content = await cloud.QueryAsync(db => db.Photos.IgnoreQueryFilters().Where(p => p.EventId == person.Id).Select(p => p.Content).SingleAsync());
        Assert.Equal(-1, content.AsSpan().IndexOf(jpeg.AsSpan(1000, 32)));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(user, access.DeviceId, person.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"/api/photos/{person.Id}")).StatusCode);
        Assert.Equal(1, (await PhotosAsync(user, access.DeviceId)).Total);

        // L'appareil mis à la corbeille cache ses photos ; effacé pour de bon, il les efface.
        (await user.DeleteAsync($"/api/devices/{access.DeviceId}")).EnsureSuccessStatusCode();
        Assert.Equal(0, await cloud.QueryAsync(db => db.Photos.IgnoreQueryFilters()
            .CountAsync(p => p.DeviceId == access.DeviceId && db.Devices.IgnoreQueryFilters().Any(d => d.Id == p.DeviceId && d.DeletedAt == null))));
        (await user.PostAsJsonAsync($"/api/trash/device/{access.DeviceId}/erase", new Kiwibi.Cloud.Api.ConfirmRequest(CloudFixture.Password))).EnsureSuccessStatusCode();
        Assert.Equal(0, await cloud.QueryAsync(db => db.Photos.IgnoreQueryFilters().CountAsync(p => p.DeviceId == access.DeviceId)));
    }

    [Fact]
    public async Task On_peut_dire_qu_il_n_y_a_personne_sur_une_photo_et_revenir_dessus()
    {
        var (user, access, device) = await NewCameraAsync();
        await using var _ = device;
        await device.PhotoAsync("person", new() { ["score"] = "66" }, NewJpeg());
        await device.PhotoAsync("motion", [], NewJpeg());
        await CloudFixture.UntilAsync(async () => (await PhotosAsync(user, access.DeviceId)).Total == 2, "les photos");
        var photos = (await PhotosAsync(user, access.DeviceId)).Items;
        var (person, motion) = (photos.Single(p => p.Signal == "person").Id, photos.Single(p => p.Signal == "motion").Id);
        Task<HttpResponseMessage> SayAsync(HttpClient who, Guid id, bool refuted) =>
            who.PutAsJsonAsync($"/api/photos/{id}/opinion", new PhotoOpinion(refuted));
        async Task<Dictionary<string, string>> DataAsync() =>
            (await PhotosAsync(user, access.DeviceId)).Items.Single(p => p.Id == person).Data;

        Assert.Equal(HttpStatusCode.NoContent, (await SayAsync(user, person, true)).StatusCode);
        Assert.Equal(("66", true), ((await DataAsync())["score"], (await DataAsync()).ContainsKey(PhotoReview.Refuted)));   // le score reste
        Assert.Equal(HttpStatusCode.NoContent, (await SayAsync(user, person, false)).StatusCode);
        Assert.False((await DataAsync()).ContainsKey(PhotoReview.Refuted));

        // Seule une détection de personne se dément, et seulement dans son propre compte.
        Assert.Equal(HttpStatusCode.NotFound, (await SayAsync(user, motion, true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SayAsync(await cloud.NewUserAsync(), person, true)).StatusCode);
        Assert.False((await DataAsync()).ContainsKey(PhotoReview.Refuted));
    }

    [Fact]
    public async Task Le_serveur_dement_une_personne_qu_il_ne_voit_pas()
    {
        var (user, access, device) = await NewCameraAsync();
        await using var _ = device;
        var (empty, someone, unseen) = (NewJpeg(), NewJpeg(), NewJpeg());
        cloud.Vision.Sees(empty, 8);
        cloud.Vision.Sees(someone, 71);
        await device.PhotoAsync("person", new() { ["score"] = "50" }, empty, "vide");
        await device.PhotoAsync("person", new() { ["score"] = "60" }, someone, "quelqu-un");
        await device.PhotoAsync("person", new() { ["score"] = "40" }, unseen, "sans-avis");   // modèle pas prêt, photo illisible
        await device.PhotoAsync("motion", [], empty, "mouvement");                            // rien à démentir
        await CloudFixture.UntilAsync(async () => (await PhotosAsync(user, access.DeviceId)).Total == 4, "les photos");

        var events = await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().Where(e => e.DeviceId == access.DeviceId && e.MessageId != null)
            .ToDictionaryAsync(e => e.MessageId!, e => (e.Signal, Score: e.Data.GetValueOrDefault("score"), Server: e.Data.GetValueOrDefault("server_score"))));
        Assert.Equal(("motion", "50", "8"), events["vide"]);           // devenu un mouvement, les deux scores gardés
        Assert.Equal(("person", "60", "71"), events["quelqu-un"]);
        Assert.Equal(("person", "40", null), events["sans-avis"]);
        Assert.Equal(("motion", null, null), events["mouvement"]);
    }

    [Fact]
    public async Task On_efface_une_selection_ou_tout_et_jamais_un_autre_appareil()
    {
        var (user, access, device) = await NewCameraAsync();
        await using var _ = device;
        var other = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices",
            new DeviceRequest("Garage", (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Garage", null)))).Id, null)));
        await using var garage = cloud.Connectable(other);
        await garage.ConnectAsync();
        for (var i = 0; i < 4; i++) await device.PhotoAsync("person", [], NewJpeg());
        await garage.PhotoAsync("person", [], NewJpeg());
        await CloudFixture.UntilAsync(async () =>
            (await PhotosAsync(user, access.DeviceId)).Total == 4 && (await PhotosAsync(user, other.DeviceId)).Total == 1, "les photos");
        var ids = (await PhotosAsync(user, access.DeviceId)).Items.Select(p => p.Id).ToArray();
        var elsewhere = (await PhotosAsync(user, other.DeviceId)).Items[0].Id;

        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(user, access.DeviceId, null)).StatusCode);   // rien de choisi
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(user, access.DeviceId, ids[0], ids[2], elsewhere)).StatusCode);
        Assert.Equal([ids[1], ids[3]], (await PhotosAsync(user, access.DeviceId)).Items.Select(p => p.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync($"/api/devices/{access.DeviceId}/photos")).StatusCode);
        Assert.Equal(0, (await PhotosAsync(user, access.DeviceId)).Total);
        Assert.Equal(1, (await PhotosAsync(user, other.DeviceId)).Total);
    }

    [Fact]
    public async Task Un_autre_compte_ne_voit_ni_n_efface_rien()
    {
        var (user, access, device) = await NewCameraAsync();
        await using var _ = device;
        await device.PhotoAsync("person", [], NewJpeg());
        await CloudFixture.UntilAsync(async () => (await PhotosAsync(user, access.DeviceId)).Total == 1, "la photo");
        var id = (await PhotosAsync(user, access.DeviceId)).Items[0].Id;

        var stranger = await cloud.NewUserAsync();
        Assert.Equal(0, (await PhotosAsync(stranger, access.DeviceId)).Total);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/photos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(stranger, access.DeviceId, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync($"/api/devices/{access.DeviceId}/photos")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync($"/api/photos/{id}")).StatusCode);
        Assert.Equal(1, (await PhotosAsync(user, access.DeviceId)).Total);
    }

    [Fact]
    public async Task Une_photo_trop_ancienne_est_effacee()
    {
        var (user, access, device) = await NewCameraAsync();
        await using var _ = device;
        await device.PhotoAsync("person", [], NewJpeg(), "ancienne");
        await device.PhotoAsync("person", [], NewJpeg(), "recente");
        await CloudFixture.UntilAsync(async () => (await PhotosAsync(user, access.DeviceId)).Total == 2, "les photos");
        var id = (await PhotosAsync(user, access.DeviceId)).Items[1].Id;
        await cloud.QueryAsync(db => db.Photos.IgnoreQueryFilters().Where(p => p.EventId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.At, DateTimeOffset.UtcNow.AddDays(-31))));

        await cloud.Services.GetServices<IHostedService>().OfType<Cleaner>().Single().CleanAsync(default);
        var left = await PhotosAsync(user, access.DeviceId);
        Assert.Equal(1, left.Total);
        Assert.NotEqual(id, left.Items[0].Id);
    }
}
