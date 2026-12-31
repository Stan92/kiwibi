using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Schedules;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Sky;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les commandes programmées au lever ou au coucher du soleil.</summary>
public partial class ScheduleTests
{
    private static readonly Position ParisSpot = new(48.8566, 2.3522), Brest = new(48.39, -4.4861);

    private static ScheduleRequest Sunset(int offset = 0) => new("switch", On, null, Everyday, null, "Europe/Paris", SunEvent.Set, offset);

    private static Task MoveAsync(HttpClient user, Guid place, Position? position) =>
        StatusAsync(HttpStatusCode.OK, user.PutAsJsonAsync($"/api/places/{place}", new PlaceRequest("Salon", position)));

    private static Task<List<SunDay>> SunAsync(HttpClient user, Guid place, int days = 2) =>
        ReadAsync<List<SunDay>>(user.GetAsync($"/api/places/{place}/sun?zone=Europe/Paris&days={days}"));

    [Fact]
    public async Task Une_commande_suit_le_coucher_du_soleil_de_son_lieu()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var (place, access) = await DeviceAsync(user);
        // Sans position, on ne peut pas savoir.
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, access.DeviceId, Sunset()));
        Assert.Empty(await SunAsync(user, place));

        await MoveAsync(user, place, ParisSpot);
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, access.DeviceId, Sunset(121)));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, access.DeviceId, Sunset(-15)));
        var planned = await OnlyAsync(user, access.DeviceId);
        Assert.Equal((SunEvent.Set, -15), (planned.Sun, planned.SunOffset));
        var sun = await SunAsync(user, place);
        var at = planned.NextAt!.Value;
        Assert.Contains(at, sun.Select(d => d.Set!.Value.AddMinutes(-15)));

        // Le calendrier montre la même heure, et cette fois-là peut être sautée.
        var calendar = await ReadAsync<ScheduleCalendar>(user.GetAsync(
            $"/api/schedules/calendar?from={Uri.EscapeDataString(at.AddHours(-1).ToString("O"))}&to={Uri.EscapeDataString(at.AddHours(1).ToString("O"))}"));
        Assert.Equal(at, Assert.Single(calendar.Times).At);
        await StatusAsync(HttpStatusCode.NoContent, user.PostAsJsonAsync($"/api/schedules/{planned.Id}/skip", new SkipRequest(at)));

        // Plus à l'ouest, le soleil se couche plus tard ; la fois à sauter reste celle du même jour.
        await MoveAsync(user, place, Brest);
        var moved = await OnlyAsync(user, access.DeviceId);
        Assert.InRange((moved.SkipAt!.Value - at).TotalMinutes, 20, 35);

        // La position retirée : suspendue, et l'auteur prévenu.
        await MoveAsync(user, place, null);
        var stopped = await OnlyAsync(user, access.DeviceId);
        Assert.Equal((false, null, ScheduleResult.Refused), (stopped.Enabled, stopped.NextAt, stopped.LastResult));
        await TellAsync(DateTimeOffset.UtcNow.AddHours(2));
        Assert.Contains("n'a pas de position", string.Join(" ", cloud.Mails.LastTo(email)!.Content.Paragraphs));
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync($"/api/schedules/{stopped.Id}/enabled", new EnableRequest(true)));

        await MoveAsync(user, place, ParisSpot);
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/schedules/{stopped.Id}/enabled", new EnableRequest(true)));
        Assert.Equal(at, (await OnlyAsync(user, access.DeviceId)).NextAt);
    }

    [Fact]
    public async Task Elle_part_au_coucher_puis_se_recalcule_pour_le_lendemain()
    {
        var user = await cloud.NewUserAsync();
        var (place, access) = await DeviceAsync(user);
        await MoveAsync(user, place, ParisSpot);
        await using var card = cloud.Connectable(access);
        await card.ConnectAsync();
        await ConnectedAsync(user, access.DeviceId);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, access.DeviceId, Sunset()));
        var at = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;

        await RunAsync(at.AddSeconds(-1));
        Assert.Empty(await CommandsAsync(access.DeviceId));
        await RunAsync(at.AddSeconds(5));
        await RunAsync(at.AddSeconds(15));
        Assert.Single(await CommandsAsync(access.DeviceId));
        var next = (await OnlyAsync(user, access.DeviceId)).NextAt!.Value;
        Assert.InRange((next - at).TotalMinutes, 24 * 60 - 5, 24 * 60 + 5);

        // Le lieu bouge juste après : elle ne repart pas le même soir.
        await MoveAsync(user, place, Brest);
        Assert.InRange(((await OnlyAsync(user, access.DeviceId)).NextAt!.Value - at).TotalHours, 24, 25);
    }

    [Fact]
    public async Task Un_appareil_qui_change_de_lieu_prend_le_soleil_du_nouveau()
    {
        var user = await cloud.NewUserAsync();
        var (place, access) = await DeviceAsync(user);
        await MoveAsync(user, place, ParisSpot);
        var other = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Brest", Brest)))).Id;
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, access.DeviceId, Sunset()));
        await StatusAsync(HttpStatusCode.NoContent, user.PutAsJsonAsync($"/api/devices/{access.DeviceId}", new DeviceRequest("Lampe", other, null)));
        Assert.Contains((await OnlyAsync(user, access.DeviceId)).NextAt!.Value, (await SunAsync(user, other)).Select(d => d.Set!.Value));

        // Le soleil d'un autre compte ne se demande pas.
        var stranger = await cloud.NewUserAsync();
        await StatusAsync(HttpStatusCode.NotFound, stranger.GetAsync($"/api/places/{other}/sun?zone=Europe/Paris"));
        await StatusAsync(HttpStatusCode.NotFound, user.GetAsync($"/api/places/{other}/sun?zone=Mars/Olympus"));
    }
}
