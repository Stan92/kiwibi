using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Moments;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>« Revoir un moment » : la journée d'un lieu en une lecture, et rien de plus que ce que chacun voit ailleurs.</summary>
[Collection(nameof(CloudCollection))]
public class MomentTests(CloudFixture cloud)
{
    private const string Entry = "0x01";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    /// <summary>Hier : un jour fini.</summary>
    private static readonly DateTimeOffset Day = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-1), TimeSpan.Zero);

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static string Url(string target, DateTimeOffset? from = null, double hours = 24) =>
        $"/api/moments?{target}&from={(from ?? Day).UtcDateTime:O}&to={(from ?? Day).AddHours(hours).UtcDateTime:O}";

    private static Task<MomentsView> DayAsync(HttpClient user, string target) => ReadAsync<MomentsView>(user.GetAsync(Url(target)));

    private static async Task RefusedAsync(HttpClient user, string url) => Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync(url)).StatusCode);

    /// <summary>Une passerelle et sa porte, qui a bougé hier à 3 h ; deux mesures, un événement avec sa photo, une commande, le mode.</summary>
    private async Task<(Guid Place, string Device)> HomeAsync(HttpClient user)
    {
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Passerelle", place, null)));
        await using (var card = cloud.Connectable(access))
        {
            card.Contract = ElementRuleTests.Doors;
            card.Elements.Add(new Element(Entry, "door", "Entrée", true, new() { ["contact"] = "closed" }));
            await card.ConnectAsync();
            await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db =>
                (await db.Devices.IgnoreQueryFilters().AsNoTracking().SingleAsync(d => d.Id == access.DeviceId)) is { Contract: not null, Elements.Count: 1 }), "la porte");
        }
        await cloud.AsAccountOfAsync(access.DeviceId, async db =>
        {
            var author = await db.Users.Where(u => db.Memberships.Any(m => m.UserId == u.Id)).Select(u => u.Id).FirstAsync();
            void Door(double hour, string value) =>
                db.ElementChanges.Add(new ElementChange { DeviceId = access.DeviceId, Element = Entry, Signal = "door.contact", Value = value, At = Day.AddHours(hour) });
            Door(-2, "closed");
            Door(3, "open");
            Door(3.5, "closed");
            foreach (var (minute, value) in new[] { (181, 18d), (184, 20d), (240, 15d) })
                db.Measurements.Add(new Measurement
                {
                    DeviceId = access.DeviceId, MessageId = Guid.NewGuid().ToString("N"), Metric = "temperature", Value = value,
                    At = Day.AddMinutes(minute), ReceivedAt = Day.AddMinutes(minute),
                });
            var seen = new DeviceEvent { DeviceId = access.DeviceId, Type = EventType.Reported, Signal = "motion", Data = [], At = Day.AddHours(3.1) };
            db.Events.Add(seen);
            db.Events.Add(new DeviceEvent { DeviceId = access.DeviceId, Type = EventType.CommandDone, Data = new() { ["command"] = "reboot" }, At = Day.AddHours(5) });
            db.Photos.Add(new Photo { EventId = seen.Id, DeviceId = access.DeviceId, At = seen.At, Signal = "motion", Content = [1] });
            db.Commands.Add(new DeviceCommand
            {
                DeviceId = access.DeviceId, Type = "reboot", Data = [], Status = CommandStatus.Done, CreatedBy = author, CreatedAt = Day.AddHours(5), ExpiresAt = Day.AddHours(6),
            });
            db.PlaceModes.Add(new PlaceMode { PlaceId = place, Enabled = true, Mode = HouseMode.Present, Since = Day.AddHours(7), SettledBy = author, SettledAt = Day });
            db.ModeChanges.Add(new ModeChange { PlaceId = place, From = HouseMode.Night, To = HouseMode.Present, Origin = ModeOrigin.Hours, At = Day.AddHours(7) });
        });
        return (place, access.DeviceId);
    }

    [Fact]
    public async Task Une_journee_dit_ce_que_faisait_la_maison_et_ce_qui_s_y_est_passe()
    {
        var user = await cloud.NewUserAsync();
        var (place, device) = await HomeAsync(user);
        var day = await DayAsync(user, $"place={place}");

        Assert.False(day.Partial);
        // De quoi nommer la porte, sans son état d'aujourd'hui.
        Assert.Null(Assert.Single(Assert.Single(day.Devices).Elements).State);
        // Moyennes de dix minutes.
        Assert.Equal([(Day.AddHours(3), 19d), (Day.AddHours(4), 15d)], Assert.Single(day.Measures).Points.Select(p => (p.At, p.Average)));
        var door = Assert.Single(day.States);
        Assert.Equal(("Entrée", "door.contact", "closed"), (door.Name, door.Signal, door.Before));
        Assert.Equal([(Day.AddHours(3), "open"), (Day.AddHours(3.5), "closed")], door.Changes.Select(c => (c.At, c.Value)));
        // La fin de la commande n'est dite qu'une fois, par la commande.
        Assert.Equal("motion", Assert.Single(day.Events).Signal);
        Assert.Equal(EventType.CommandDone, Assert.Single(day.Commands).Event.Type);
        Assert.NotNull(day.Commands[0].By);
        Assert.Equal(day.Events[0].Id, Assert.Single(day.Photos).Id);
        Assert.Equal((HouseMode.Night, HouseMode.Present), (day.Mode!.Before!.Value, Assert.Single(day.Mode.Changes).To));

        // La même, demandée par l'un de ses appareils ; le lendemain est vide, et le mode y continue.
        Assert.Equal(place, (await DayAsync(user, $"device={device}")).PlaceId);
        var next = await ReadAsync<MomentsView>(user.GetAsync(Url($"place={place}", Day.AddDays(1), 1)));
        Assert.Equal((HouseMode.Present, "closed"), (next.Mode!.Before!.Value, Assert.Single(next.States).Before));
        Assert.Empty(next.Measures);
    }

    [Fact]
    public async Task Une_piece_ne_montre_que_les_objets_qui_y_sont_ranges()
    {
        var user = await cloud.NewUserAsync();
        var (place, device) = await HomeAsync(user);
        async Task<Guid> RoomAsync(string name, string? element)
        {
            var room = (await ReadAsync<RoomView>(user.PostAsJsonAsync("/api/rooms", new RoomRequest(place, name)))).Id;
            Assert.True((await user.PutAsJsonAsync($"/api/devices/{device}/room", new InRoomRequest(room, element))).IsSuccessStatusCode);
            return room;
        }
        // La porte est dans l'entrée ; sa passerelle, dans le bureau.
        var (hall, office) = (await RoomAsync("Entrée", Entry), await RoomAsync("Bureau", null));

        var there = await DayAsync(user, $"place={place}&room={hall}");
        Assert.Equal("Entrée", Assert.Single(there.States).Name);
        Assert.Empty(there.Measures);
        Assert.Empty(there.Events);
        Assert.Empty(there.Photos);
        var here = await DayAsync(user, $"place={place}&room={office}");
        Assert.Empty(here.States);
        Assert.Single(here.Measures);
        Assert.Single(here.Photos);
    }

    [Fact]
    public async Task Chacun_n_y_voit_que_ses_lieux_et_l_assistance_ni_photo_ni_mode()
    {
        var owner = await cloud.NewUserAsync();
        var (place, device) = await HomeAsync(owner);
        var other = (await ReadAsync<PlaceView>(owner.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)))).Id;
        var guest = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, other);
        await RefusedAsync(guest, Url($"place={place}"));
        await RefusedAsync(guest, Url($"device={device}"));
        await RefusedAsync(await cloud.NewUserAsync(), Url($"place={place}"));
        // Un jour à la fois.
        await RefusedAsync(owner, Url($"place={place}", hours: 48));
        await RefusedAsync(owner, Url($"place={place}", hours: 0));

        var helper = await cloud.AssistanceAsync(owner);
        var day = await DayAsync(helper, $"place={place}");
        Assert.Null(day.Mode);
        Assert.Empty(day.Photos);
        Assert.Single(day.Measures);
    }
}
