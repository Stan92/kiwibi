using System.Net.Http.Json;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Welcome;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Welcome;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public class WelcomeTests(CloudFixture cloud)
{
    private const string Subject = "Besoin d'aide pour brancher votre première carte ?";

    [Theory]
    [InlineData(false, false, FirstStep.Place)]
    [InlineData(true, false, FirstStep.Device)]
    [InlineData(true, true, FirstStep.Link)]
    public void L_etape_est_la_premiere_qui_manque(bool place, bool device, FirstStep step) =>
        Assert.Equal(step, WelcomeRules.StepOf(place, device));

    [Fact]
    public void Le_delai_va_de_1_a_30_jours_et_compte_depuis_l_inscription()
    {
        Assert.True(WelcomeRules.IsValid(1) && WelcomeRules.IsValid(30));
        Assert.False(WelcomeRules.IsValid(0) || WelcomeRules.IsValid(31));
        var created = DateTimeOffset.UtcNow;
        Assert.False(WelcomeRules.IsDue(created, created.AddDays(3).AddMinutes(-1), 3));
        Assert.True(WelcomeRules.IsDue(created, created.AddDays(3), 3));
    }

    [Fact]
    public async Task L_aide_part_une_fois_apres_le_delai_et_dit_ou_en_est_le_compte()
    {
        var email = $"accueil-{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest("Lampe", place.Id, null));

        // Encore dans le délai : rien.
        await AgeAsync(email, 2.9);
        await SendAsync();
        Assert.Null(cloud.Mails.LastTo(email));

        await AgeAsync(email, 3.1);
        await SendAsync();
        var mail = cloud.Mails.LastTo(email);
        Assert.Equal(Subject, mail?.Subject);
        Assert.Contains(mail!.Content.Paragraphs, p => p.Contains("Votre appareil attend sa carte"));
        Assert.EndsWith("/dashboard", mail.Content.Button!.Url);

        // Une seule fois.
        cloud.Mails.Forget(mail);
        await SendAsync();
        Assert.Null(cloud.Mails.LastTo(email));
    }

    [Fact]
    public async Task Un_compte_dont_une_carte_a_ete_vue_ne_recoit_rien()
    {
        var email = $"accueil-{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = await CreateAsync<PlaceView>(user, "/api/places", new PlaceRequest("Maison", null));
        var access = await CreateAsync<DeviceKeyView>(user, "/api/devices", new DeviceRequest("Lampe", place.Id, null));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.FirstSeenAt, DateTimeOffset.UtcNow)));
        await AgeAsync(email, 10);
        await SendAsync();
        Assert.Null(cloud.Mails.LastTo(email));
    }

    [Fact]
    public async Task Un_compte_sans_lieu_est_invite_a_en_creer_un()
    {
        var email = $"accueil-{Guid.NewGuid():N}@example.com";
        await cloud.NewUserAsync(email);
        await AgeAsync(email, 4);
        await SendAsync();
        Assert.Contains(cloud.Mails.LastTo(email)!.Content.Paragraphs, p => p.Contains("Commencez par créer un lieu"));
    }

    private static async Task<T> CreateAsync<T>(HttpClient user, string url, object body)
    {
        var response = await user.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Le compte de cette adresse a été créé il y a <paramref name="days"/> jours.</summary>
    private Task<int> AgeAsync(string email, double days) => cloud.QueryAsync(db => db.Accounts
        .Where(a => db.Memberships.IgnoreQueryFilters().Any(m => m.AccountId == a.Id && m.User!.Email == email))
        .ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, DateTimeOffset.UtcNow.AddDays(-days))));

    private async Task SendAsync()
    {
        await using var scope = cloud.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WelcomeHelp>().SendAsync(CancellationToken.None);
    }
}
