using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Notifications;
using Kiwibi.Application.Push;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Notifications;
using Kiwibi.Core.Push;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class PushRuleTests
{
    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://db5p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]         // pas chiffré
    [InlineData("https://fcm.googleapis.com.intrus.example/abc", false)]
    [InlineData("https://intrusfcm.googleapis.com/abc", false)]
    [InlineData("https://fcm.googleapis.com:8443/abc", false)]
    [InlineData("https://fcm.googleapis.com@127.0.0.1/abc", false)]
    [InlineData("https://127.0.0.1/abc", false)]                           // le serveur n'écrit pas chez lui
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Seuls_les_services_de_notification_connus_sont_acceptes(string? endpoint, bool allowed) =>
        Assert.Equal(allowed, PushEndpoints.IsAllowed(endpoint));
}

/// <summary>Les notifications sur téléphone : s'abonner, recevoir une alerte, être oublié après un désabonnement.</summary>
[Collection(nameof(CloudCollection))]
public class PushTests(CloudFixture cloud)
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

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending) =>
        Assert.Equal(expected, (await sending).StatusCode);

    /// <summary>Ce qu'un navigateur envoie en s'abonnant : une adresse, sa clé publique et un secret.</summary>
    private static PushRequest Browser(string name)
    {
        using var pair = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = pair.ExportParameters(false).Q;
        return new PushRequest(
            $"https://fcm.googleapis.com/fcm/send/{name}-{Guid.NewGuid():N}",
            WebEncoders.Base64UrlEncode([4, .. point.X!, .. point.Y!]), WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16)));
    }

    [Fact]
    public async Task Un_navigateur_s_abonne_recoit_un_essai_puis_est_oublie_quand_il_se_desabonne()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        await StatusAsync(HttpStatusCode.Unauthorized, cloud.CreateClient().GetAsync("/api/me/push"));
        // La clé du serveur : toujours la même, 65 octets.
        var key = (await ReadAsync<PushKeyView>(user.GetAsync("/api/me/push"))).PublicKey;
        Assert.Equal(65, WebEncoders.Base64UrlDecode(key).Length);
        Assert.Equal(key, (await ReadAsync<PushKeyView>(user.GetAsync("/api/me/push"))).PublicKey);

        // Sans appareil abonné, l'essai le dit. Une adresse qui n'est pas celle d'un service connu est refusée.
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsync("/api/me/push/test", null));
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync("/api/me/push", Browser("x") with { Endpoint = "https://127.0.0.1/x" }));

        var (phone, gone) = (Browser("telephone"), Browser("parti"));
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/push", phone));
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/push", phone));   // redemandé : rien ne change
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/push", gone));
        // Le même abonnement annoncé plusieurs fois au même instant : tous réussissent, une seule ligne.
        var twin = Browser("jumeau");
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => user.PutAsJsonAsync("/api/me/push", twin)));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.StatusCode));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync("/api/me/push/forget", new PushRequest(twin.Endpoint)));

        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync("/api/me/push/test", null));
        var received = Assert.Single(cloud.Pushes.To(phone.Endpoint!));
        // Chiffré pour ce navigateur, et signé par le serveur : le service qui le porte ne peut ni le lire ni en inventer.
        Assert.Equal(("aes128gcm", true), (received.Encoding, received.Length > 100));
        Assert.Contains(received.Identity, new[] { "vapid", "WebPush" });
        Assert.Single(cloud.Pushes.To(gone.Endpoint!));

        // Celui qui a répondu « parti » n'est plus appelé ; l'autre se désabonne à son tour.
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync("/api/me/push/test", null));
        Assert.Single(cloud.Pushes.To(gone.Endpoint!));
        Assert.Equal(2, cloud.Pushes.To(phone.Endpoint!).Count);
        // Un autre navigateur de la même personne, déconnecté : il ne reçoit plus rien.
        var tablet = Browser("tablette");
        var second = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(second, await second.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, CloudFixture.Password)));
        await StatusAsync(HttpStatusCode.NoContent, second.PutAsJsonAsync("/api/me/push", tablet));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync("/api/me/push/test", null));
        Assert.Single(cloud.Pushes.To(tablet.Endpoint!));
        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync("/api/me/sessions"));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync("/api/me/push/test", null));
        Assert.Single(cloud.Pushes.To(tablet.Endpoint!));
        Assert.Equal(4, cloud.Pushes.To(phone.Endpoint!).Count);

        // Personne d'autre ne peut le désabonner.
        var other = await cloud.NewUserAsync($"{Guid.NewGuid():N}@example.com");
        await StatusAsync(HttpStatusCode.NoContent, other.PostAsJsonAsync("/api/me/push/forget", new PushRequest(phone.Endpoint)));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsync("/api/me/push/test", null));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync("/api/me/push/forget", new PushRequest(phone.Endpoint)));
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsync("/api/me/push/test", null));
    }

    [Fact]
    public async Task Chacun_choisit_ses_categories_et_la_corbeille_ne_part_jamais_sur_un_appareil()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var fresh = await ReadAsync<NotificationChoicesView>(user.GetAsync("/api/me/notifications"));
        Assert.Equal(["alerts", "automations", "trash", "integrations"], fresh.Topics.Select(t => t.Topic));
        Assert.All(fresh.Topics, t => Assert.True(t.Email));
        Assert.Equal(new NotificationChoiceView("trash", true, false, false), fresh.Topics.Single(t => t.Topic == "trash"));
        Assert.Equal(0, fresh.Devices);

        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/push", Browser("choix")));
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/notifications/automations", new NotificationChoiceRequest(false, true)));
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/notifications/trash", new NotificationChoiceRequest(true, true)));
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync("/api/me/notifications/bulletin", new NotificationChoiceRequest(false, false)));

        var chosen = await ReadAsync<NotificationChoicesView>(user.GetAsync("/api/me/notifications"));
        Assert.Equal(new NotificationChoiceView("automations", false, true, true), chosen.Topics.Single(t => t.Topic == "automations"));
        Assert.False(chosen.Topics.Single(t => t.Topic == "trash").Push);
        Assert.Equal(1, chosen.Devices);
        // La corbeille, revenue à son défaut (e-mail seulement), ne garde rien en base : seule la ligne des automatismes reste.
        Assert.Equal(["automations"], await cloud.QueryAsync(db => db.NotificationChoices
            .Where(c => db.Users.Any(u => u.Id == c.UserId && u.Email == email)).Select(c => Topics.Code(c.Topic)).ToListAsync()));
    }

    [Fact]
    public async Task Une_alerte_arrive_sur_l_appareil_abonne_meme_sans_e_mail_et_une_seule_fois()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var phone = Browser("alerte");
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/push", phone));
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync("/api/me/notifications/alerts", new NotificationChoiceRequest(false, true)));

        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Cave", place, null)));
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync(
            "/api/alert-rules", new AlertRuleRequest("Chaud", null, access.DeviceId, AlertKind.Measure, "temperature", Comparison.Above, 30, 0), Json));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        await device.MeasureAsync(new() { ["temperature"] = 35 });
        var watcher = cloud.Services.GetRequiredService<AlertWatcher>();
        await CloudFixture.UntilAsync(async () =>
        {
            await watcher.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            return cloud.Pushes.To(phone.Endpoint!).Count > 0;
        }, "la notification de l'alerte");

        await watcher.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Single(cloud.Pushes.To(phone.Endpoint!));
        Assert.Null(cloud.Mails.LastTo(email));   // pas d'e-mail : il n'en voulait pas
    }
}
