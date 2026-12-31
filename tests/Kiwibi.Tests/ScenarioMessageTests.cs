using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Users;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les messages qu'un scénario envoie à des personnes, et « seulement quand il fait nuit ».</summary>
public partial class ScenarioTests
{
    private static ScenarioStep Tell(string text, params Guid[] people) => new(null, null, null, new(people, text));

    /// <summary>À tous ceux qui voient le lieu.</summary>
    private static ScenarioStep Tell(string text) => new(null, null, null, new(null, text));

    private async Task<(HttpClient Client, Guid Id)> MemberAsync(HttpClient by, Guid place)
    {
        var invitation = await ReadAsync<InvitationView>(by.PostAsJsonAsync(
            "/api/users", new AddUserRequest("Camille", $"{Guid.NewGuid():N}@example.com", MemberRole.User, [place]), Json));
        var client = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        return (client, invitation.UserId);
    }

    private Task<List<Notice>> NoticesAsync(Guid user) =>
        cloud.QueryAsync(db => db.Notices.AsNoTracking().Where(n => n.UserId == user).OrderBy(n => n.Id).ToListAsync());

    /// <summary>Une position, à l'équateur, où il est midi ou minuit au soleil en ce moment.</summary>
    private static Position Where(bool night)
    {
        var longitude = ((night ? 0 : 12) - DateTimeOffset.UtcNow.TimeOfDay.TotalHours) * 15;
        return new(0, longitude < -180 ? longitude + 360 : longitude);
    }

    private static Task MoveAsync(HttpClient user, Guid place, Position? position) =>
        StatusAsync(HttpStatusCode.OK, user.PutAsJsonAsync($"/api/places/{place}", new PlaceRequest("Maison", position)));

    [Fact]
    public async Task Un_message_part_a_ceux_qui_voient_le_lieu_meme_si_une_carte_est_absente()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (_, camille) = await MemberAsync(user, place);
        var (_, stranger) = await MemberAsync(user, await PlaceAsync(user, "Chalet"));
        var (sensor, lamp) = (await DeviceAsync(user, place, "Serre"), await DeviceAsync(user, place, "Ventilateur"));
        await using var thermometer = await PlugAsync(user, sensor);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, lamp.DeviceId) with
        {
            Steps = [Turn(lamp.DeviceId), Tell("{appareil} : {valeur} à {heure}")],
        }));
        var people = (await AllAsync(user)).People;
        var me = people.Single(p => p.DisplayName == "Test").Id;
        Assert.Equal([place], people.Single(p => p.Id == camille).PlaceIds);
        Assert.Equal(2, people.Single(p => p.Id == me).PlaceIds.Length);

        await thermometer.MeasureAsync(new() { ["temperature"] = 32.5 });
        await MeasuredAsync(user, sensor.DeviceId, 32.5);
        await RunAsync();

        var told = Assert.Single(await NoticesAsync(camille));
        Assert.Equal(("Trop chaud", "automations"), (told.Title, told.Page));
        Assert.Matches("^Serre : 32,5\u00a0°C à \\d\\dh\\d\\d$", Assert.Single(told.Lines));
        // L'auteur reçoit le message, et apprend que la lampe manque.
        Assert.Equal(["Trop chaud", "Scénario : Trop chaud"], (await NoticesAsync(me)).Select(n => n.Title).Order(StringComparer.Ordinal).Reverse());
        Assert.Empty(await NoticesAsync(stranger));
        var last = (await OnlyAsync(user)).Last!;
        Assert.Equal(ScenarioResult.Failed, last.Result);
        Assert.Equal((null, null), (last.Steps[1].Error, last.Steps[1].DeviceId));
        Assert.Equal(new[] { me, camille }.Order(), last.Steps[1].Told!.Order());
        Assert.Null(last.Steps[0].Told);
    }

    [Fact]
    public async Task Un_scenario_peut_ne_faire_que_prevenir_et_seulement_qui_a_encore_acces()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var (reader, camille) = await MemberAsync(user, place);
        var door = await DeviceAsync(user, place, "Porte");
        await using var detector = await PlugAsync(user, door);
        ScenarioRequest Motion(ScenarioStep step) => new("Entrée", door.DeviceId, AlertKind.Event, "motion", null, null, 0, null, [step], null, true);
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Motion(Tell("Mouvement", camille))));
        var id = (await OnlyAsync(user)).Id;

        await detector.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () => (await NoticesAsync(camille)).Count == 1, "le message", 5);
        // Aucune réponse à attendre : c'est déjà terminé.
        await CloudFixture.UntilAsync(async () => (await OnlyAsync(user)).Last is { Result: ScenarioResult.Done }, "la fin", 5);
        Assert.Equal([camille], Assert.Single((await RunsAsync(reader, id))[0].Steps).Told!);

        // Elle n'a plus accès au lieu : personne n'est prévenu, et le journal le dit.
        await cloud.QueryAsync(db => db.PlaceAccess.IgnoreQueryFilters().Where(a => a.UserId == camille).ExecuteDeleteAsync());
        await cloud.QueryAsync(db => db.Scenarios.IgnoreQueryFilters().Where(s => s.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.DepartedAt, DateTimeOffset.UtcNow.AddMinutes(-5))));
        await detector.ReportAsync("motion");
        await CloudFixture.UntilAsync(async () => (await RunsAsync(user, id)).Count == 2, "le second départ", 5);
        await CloudFixture.UntilAsync(async () => (await OnlyAsync(user)).Last!.Steps[0].Error!.StartsWith("Personne à prévenir"), "le journal", 5);
        Assert.Single(await NoticesAsync(camille));
        // Et le scénario ne peut plus être repris tel quel.
        await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, Motion(Tell("Mouvement", camille))));
    }

    [Fact]
    public async Task Un_message_impossible_est_refuse()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user);
        var sensor = await DeviceAsync(user, place, "Serre");
        var good = Heat(sensor.DeviceId, sensor.DeviceId) with { Steps = [Tell("Il fait {valeur}")] };
        foreach (var refused in new[]
                 {
                     good with { Steps = [Tell(" ")] }, good with { Steps = [Tell(new string('a', 201))] }, good with { Steps = [Tell("Oui", [])] },
                     good with { Steps = [Tell("Oui", Guid.NewGuid())] }, good with { Kind = AlertKind.Event, Signal = "motion" },
                     good with { Only = new("1234567", null, null, "Europe/Paris", Night: true) },   // le lieu n'a pas de position
                 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, refused));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, good with { After = new(25, Tell("Revenu à {valeur}")) }));
        // Un appareil hors ligne ne reçoit pas de commande, mais on peut prévenir quelqu'un.
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, good with { Kind = AlertKind.Offline, Signal = null, Minutes = 30, Steps = [Tell("Muette")] }));
    }

    [Fact]
    public async Task La_nuit_retient_un_scenario_jusqu_a_ce_que_le_soleil_soit_couche()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var sensor = await DeviceAsync(user, place, "Serre");
        await using var thermometer = await PlugAsync(user, sensor);
        await MoveAsync(user, place, Where(night: false));
        await StatusAsync(HttpStatusCode.NoContent, SaveAsync(user, Heat(sensor.DeviceId, sensor.DeviceId) with
        {
            Only = new("1234567", null, null, "UTC", Night: true), Steps = [Tell("Trop chaud")],
        }));
        Assert.True((await OnlyAsync(user)).Only!.Night);
        await thermometer.MeasureAsync(new() { ["temperature"] = 32 });
        await MeasuredAsync(user, sensor.DeviceId, 32);
        await RunAsync();
        Assert.Equal((ScenarioResult.Held, ScenarioGateKind.Night), ((await OnlyAsync(user)).Last!.Result, (await OnlyAsync(user)).Last!.Why!.Kind));

        await MoveAsync(user, place, Where(night: true));
        await RunAsync();
        Assert.Equal(ScenarioResult.Done, (await OnlyAsync(user)).Last!.Result);

        // Sans position, on ne sait plus : il s'arrête, et le dit.
        await MoveAsync(user, place, null);
        await RunAsync();
        var stopped = await OnlyAsync(user);
        Assert.False(stopped.Enabled);
        Assert.Contains("n'a pas de position", stopped.Suspended);
        await TellAsync();
        Assert.Equal("Scénario : Trop chaud", cloud.Mails.LastTo(email)!.Subject);
        await StatusAsync(HttpStatusCode.BadRequest, user.PutAsJsonAsync($"/api/scenarios/{stopped.Id}/enabled", new EnableRequest(true)));
    }
}
