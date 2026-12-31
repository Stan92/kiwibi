using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application.Auth;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class AvatarTests(CloudFixture cloud)
{
    private static Task<HttpResponseMessage> SendAsync(HttpClient user, byte[] image) =>
        user.PutAsync("/api/me/avatar", new ByteArrayContent(image) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } });

    private static Task<JsonElement> MeAsync(HttpClient user) => user.GetFromJsonAsync<JsonElement>("/api/me");

    private static async Task<bool> HasOneAsync(HttpClient user) =>
        (await MeAsync(user)).GetProperty("avatarAt").ValueKind != JsonValueKind.Null;

    [Fact]
    public async Task On_choisit_remplace_et_supprime_sa_photo_et_un_autre_compte_ne_la_recoit_pas()
    {
        byte[] first = [0xFF, 0xD8, 0xFF, .. new byte[500]], second = [0xFF, 0xD8, 0xFF, .. Enumerable.Repeat((byte)7, 900)];
        var user = await cloud.NewUserAsync();
        var other = await cloud.NewUserAsync();
        var address = $"/api/users/{(await MeAsync(user)).GetProperty("id").GetString()}/avatar";
        Assert.False(await HasOneAsync(user));
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync(address)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(user, first)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(user, second)).StatusCode);
        Assert.True(await HasOneAsync(user));
        Assert.Equal(second, await user.GetByteArrayAsync(address));
        // Chiffrée dans la base.
        var contents = await cloud.QueryAsync(db => db.Avatars.Select(a => a.Content).ToListAsync());
        Assert.DoesNotContain(contents, c => c.AsSpan().IndexOf(second.AsSpan(3, 32)) >= 0);

        // La liste des utilisateurs dit aussi qu'il y en a une.
        var listed = (await user.GetFromJsonAsync<JsonElement>("/api/users")).GetProperty("items")[0];
        Assert.Equal((await MeAsync(user)).GetProperty("avatarAt").GetString(), listed.GetProperty("avatarAt").GetString());

        // Un autre compte.
        Assert.False(await HasOneAsync(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(address)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync(address)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync("/api/me/avatar")).StatusCode);
        Assert.False(await HasOneAsync(user));
    }

    [Fact]
    public async Task Ce_qui_n_est_pas_une_petite_image_JPEG_est_refuse()
    {
        var user = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(user, "<svg onload=alert(1)>"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(user, [])).StatusCode);
        Assert.False((await SendAsync(user, [0xFF, 0xD8, 0xFF, .. new byte[SetAvatar.MaxBytes]])).IsSuccessStatusCode);
        Assert.False(await HasOneAsync(user));
    }
}
