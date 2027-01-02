using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class PrivacyTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly ConfirmRequest Right = new(CloudFixture.Password);
    private static readonly ConfirmRequest Wrong = new("Autre-mot-de-passe-9");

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

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name) =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));

    /// <summary>Un membre invité, qui a choisi son mot de passe et s'est connecté.</summary>
    private async Task<(HttpClient Client, string Email)> MemberAsync(HttpClient by, MemberRole role, params Guid[] places)
    {
        var email = NewEmail();
        var invitation = await ReadAsync<InvitationView>(by.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", email, role, places), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return (client, email);
    }

    /// <summary>Les fichiers de l'archive, par leur nom.</summary>
    private static async Task<Dictionary<string, byte[]>> ExportAsync(HttpClient user)
    {
        var response = await user.PostAsJsonAsync("/api/me/export", Right);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var content = new MemoryStream();
            using (var stream = e.Open()) stream.CopyTo(content);
            return content.ToArray();
        });
    }

    private static string Text(Dictionary<string, byte[]> files, string name) => Encoding.UTF8.GetString(files[name]);

    /// <summary>Tout ce qui se lit dans l'archive, images à part.</summary>
    private static string AllText(Dictionary<string, byte[]> files) =>
        string.Concat(files.Where(f => !f.Key.EndsWith(".jpg")).Select(f => f.Key + Encoding.UTF8.GetString(f.Value)));

    private static byte[] NewJpeg()
    {
        var jpeg = new byte[20_000];
        Random.Shared.NextBytes(jpeg);
        (jpeg[0], jpeg[1], jpeg[2]) = (0xFF, 0xD8, 0xFF);
        return jpeg;
    }

    [Fact]
    public async Task L_export_contient_ce_que_la_personne_voit_et_rien_de_plus()
    {
        var bossEmail = NewEmail();
        var boss = await cloud.NewUserAsync(bossEmail);
        var (house, office) = (await PlaceAsync(boss, "Maison"), await PlaceAsync(boss, "Bureau"));
        var camera = await DeviceAsync(boss, house, "Entrée");
        var sensor = await DeviceAsync(boss, office, "Capteur du bureau");
        var (member, memberEmail) = await MemberAsync(boss, MemberRole.User, office);

        var jpeg = NewJpeg();
        await using (var device = cloud.Connectable(camera))
        {
            await device.ConnectAsync();
            await device.MeasureAsync(new() { ["temperature"] = 21.5 });
            await device.PhotoAsync("person", new() { ["score"] = "66" }, jpeg, "photo-1");
            await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db =>
                await db.Photos.IgnoreQueryFilters().AnyAsync(p => p.DeviceId == camera.DeviceId)
                && await db.Measurements.IgnoreQueryFilters().AnyAsync(m => m.DeviceId == camera.DeviceId)), "la mesure et la photo");
        }
        await using (var device = cloud.Connectable(sensor))
        {
            await device.ConnectAsync();
            await CloudFixture.UntilAsync(async () =>
                (await ReadAsync<DeviceView>(boss.GetAsync($"/api/devices/{sensor.DeviceId}"))).Online, "le passage en ligne");
            await StatusAsync(HttpStatusCode.OK, boss.PostAsJsonAsync($"/api/devices/{sensor.DeviceId}/commands", new CommandRequest("reboot", null)));
        }

        // Sans le bon mot de passe, rien ne sort.
        await StatusAsync(HttpStatusCode.BadRequest, boss.PostAsJsonAsync("/api/me/export", Wrong));
        await StatusAsync(HttpStatusCode.Unauthorized, cloud.CreateClient().PostAsJsonAsync("/api/me/export", Right));

        var all = await ExportAsync(boss);
        Assert.Contains("Compte de test", Text(all, "lisez-moi.txt"));
        Assert.Contains(bossEmail, Text(all, "profil.json"));
        Assert.Contains("superAdministrator", Text(all, "profil.json"));
        Assert.Contains(memberEmail, Text(all, "utilisateurs.json"));
        Assert.Contains("Maison", Text(all, "lieux.json"));
        Assert.Contains("Bureau", Text(all, "lieux.json"));
        Assert.Contains("Entrée", Text(all, "appareils.json"));   // les accents restent lisibles
        Assert.Contains($"{camera.DeviceId};temperature;", Text(all, "mesures.csv"));
        Assert.EndsWith(";21.5;21.5;21.5", Text(all, "mesures.csv").TrimEnd());
        Assert.Contains("\"person\"", Text(all, "evenements.json"));
        Assert.Contains("\"reboot\"", Text(all, "commandes.json"));
        Assert.Contains("\"sentBy\": \"Test\"", Text(all, "commandes.json"));
        Assert.Contains("\"targetName\": \"Bureau\"", Text(all, "historique-des-reglages.json"));
        Assert.Equal(jpeg, Assert.Single(all, f => f.Key.StartsWith($"photos/{camera.DeviceId}/")).Value);
        // Le nom d'une photo finit par l'identifiant de son événement : on retrouve ainsi ce qui en a été dit.
        var photoName = Path.GetFileNameWithoutExtension(all.Keys.Single(name => name.StartsWith("photos/")));
        Assert.Contains(Guid.ParseExact(photoName[(photoName.LastIndexOf('-') + 1)..], "N").ToString(), Text(all, "evenements.json"));
        // Ni clé d'appareil, ni mot de passe.
        Assert.DoesNotContain(camera.Key, AllText(all));
        Assert.DoesNotContain(CloudFixture.Password, AllText(all));
        Assert.DoesNotContain("hash", AllText(all), StringComparison.OrdinalIgnoreCase);

        // Un utilisateur n'emporte que son lieu, et pas la liste des autres personnes.
        var mine = await ExportAsync(member);
        Assert.Contains(memberEmail, Text(mine, "profil.json"));
        Assert.DoesNotContain("utilisateurs.json", mine.Keys);
        Assert.DoesNotContain("historique-des-reglages.json", mine.Keys);   // un simple utilisateur ne règle rien
        Assert.DoesNotContain(mine.Keys, name => name.StartsWith("photos/"));
        Assert.Contains("Bureau", Text(mine, "lieux.json"));
        Assert.Contains(sensor.DeviceId, Text(mine, "appareils.json"));
        Assert.Contains("\"reboot\"", Text(mine, "commandes.json"));
        Assert.DoesNotContain("Maison", AllText(mine));
        Assert.DoesNotContain(camera.DeviceId, AllText(mine));
        Assert.DoesNotContain(bossEmail, AllText(mine));

        // Un autre compte n'en voit rien.
        var other = await ExportAsync(await cloud.NewUserAsync());
        Assert.DoesNotContain(camera.DeviceId, AllText(other));
        Assert.DoesNotContain(sensor.DeviceId, AllText(other));
        Assert.DoesNotContain(other.Keys, name => name.StartsWith("photos/"));
    }

    [Fact]
    public async Task Le_super_administrateur_emporte_tout_le_compte()
    {
        var (bossEmail, otherEmail) = (NewEmail(), NewEmail());
        var boss = await cloud.NewUserAsync(bossEmail);
        var place = await PlaceAsync(boss, "Maison");
        var access = await DeviceAsync(boss, place, "Entrée");
        var (member, memberEmail) = await MemberAsync(boss, MemberRole.Administrator, place);
        await StatusAsync(HttpStatusCode.NoContent, boss.PostAsJsonAsync("/api/alert-rules",
            new AlertRuleRequest("Muette", place, null, Kiwibi.Core.Alerts.AlertKind.Offline, null, null, null, 5), Json));
        var other = await cloud.NewUserAsync(otherEmail);
        var kept = await DeviceAsync(other, await PlaceAsync(other, "Ailleurs"), "Voisin");

        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 19 });
        await device.PhotoAsync("person", new() { ["score"] = "66" }, NewJpeg(), "photo-1");
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db =>
            await db.Photos.IgnoreQueryFilters().AnyAsync(p => p.DeviceId == access.DeviceId)
            && await db.Measurements.IgnoreQueryFilters().AnyAsync(m => m.DeviceId == access.DeviceId)), "la mesure et la photo");

        // Le mot de passe est redemandé : un navigateur resté ouvert ne suffit pas.
        await StatusAsync(HttpStatusCode.BadRequest, boss.PostAsJsonAsync("/api/me/delete", Wrong));
        await StatusAsync(HttpStatusCode.OK, boss.GetAsync("/api/me"));

        await StatusAsync(HttpStatusCode.NoContent, boss.PostAsJsonAsync("/api/me/delete", Right));

        // Plus personne n'entre, ni avec sa session ni avec son mot de passe.
        await StatusAsync(HttpStatusCode.Unauthorized, boss.GetAsync("/api/me"));
        await StatusAsync(HttpStatusCode.Unauthorized, member.GetAsync("/api/me"));
        foreach (var email in new[] { bossEmail, memberEmail })
            Assert.False((await cloud.CreateClient().PostAsJsonAsync("/api/auth/login", new LogInRequest(email, CloudFixture.Password))).IsSuccessStatusCode);

        // Rien ne reste dans la base.
        var left = await cloud.QueryAsync(async db => new[]
        {
            await db.Users.CountAsync(u => u.Email == bossEmail || u.Email == memberEmail),
            await db.Places.IgnoreQueryFilters().CountAsync(p => p.Id == place),
            await db.Devices.IgnoreQueryFilters().CountAsync(d => d.Id == access.DeviceId),
            await db.Measurements.IgnoreQueryFilters().CountAsync(m => m.DeviceId == access.DeviceId),
            await db.Events.IgnoreQueryFilters().CountAsync(e => e.DeviceId == access.DeviceId),
            await db.Photos.IgnoreQueryFilters().CountAsync(p => p.DeviceId == access.DeviceId),
            await db.AlertRules.IgnoreQueryFilters().CountAsync(r => r.PlaceId == place),
            await db.Accounts.CountAsync(a => a.Name == "Compte de test" && !db.Memberships.Any(m => m.AccountId == a.Id)),
        });
        Assert.Equal(new int[8], left);

        // La carte est coupée et ne peut plus revenir.
        await Assert.ThrowsAnyAsync<Exception>(() => cloud.Connectable(access).ConnectAsync());

        // Le propriétaire de l'adresse l'apprend ; le compte voisin n'a rien perdu.
        Assert.Equal("Votre compte Kiwibi est supprimé", cloud.Mails.LastTo(bossEmail)?.Subject);
        await StatusAsync(HttpStatusCode.OK, other.GetAsync($"/api/devices/{kept.DeviceId}"));
        await using var neighbour = cloud.Connectable(kept);
        await neighbour.ConnectAsync();
    }

    [Fact]
    public async Task Un_membre_ne_retire_que_lui_meme()
    {
        var boss = await cloud.NewUserAsync();
        var place = await PlaceAsync(boss, "Maison");
        var access = await DeviceAsync(boss, place, "Entrée");
        var (member, email) = await MemberAsync(boss, MemberRole.Administrator, place);

        await StatusAsync(HttpStatusCode.BadRequest, member.PostAsJsonAsync("/api/me/delete", Wrong));
        await StatusAsync(HttpStatusCode.NoContent, member.PostAsJsonAsync("/api/me/delete", Right));

        await StatusAsync(HttpStatusCode.Unauthorized, member.GetAsync("/api/me"));
        Assert.Equal(0, await cloud.QueryAsync(db => db.Users.CountAsync(u => u.Email == email)));
        Assert.Contains("plus accès", cloud.Mails.LastTo(email)!.Content.Paragraphs[1]);

        // Le compte, ses appareils et les autres personnes restent.
        await StatusAsync(HttpStatusCode.OK, boss.GetAsync($"/api/devices/{access.DeviceId}"));
        Assert.Equal(1, (await ReadAsync<Page<UserView>>(boss.GetAsync("/api/users"))).Total);
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
    }
}
