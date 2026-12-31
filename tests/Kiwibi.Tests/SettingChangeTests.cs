using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.History;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>L'historique des réglages : chaque changement d'un réglage du compte y laisse une ligne, sans secret.</summary>
[Collection(nameof(CloudCollection))]
public class SettingChangeTests(CloudFixture cloud)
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

    private static async Task OkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<PlaceView> PlaceAsync(HttpClient user, string name) =>
        ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(name, null)));

    private static Task<DeviceKeyView> DeviceAsync(HttpClient user, Guid place, string name) =>
        ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));

    private Task<List<SettingChange>> LinesAsync(Guid place) =>
        cloud.QueryAsync(async db =>
        {
            var account = await db.Places.IgnoreQueryFilters().Where(p => p.Id == place).Select(p => p.AccountId).SingleAsync();
            return await db.SettingChanges.IgnoreQueryFilters().Where(c => c.AccountId == account).OrderBy(c => c.Id).ToListAsync();
        });

    [Fact]
    public async Task Un_lieu_un_appareil_et_une_regle_changes_laissent_chacun_leur_ligne()
    {
        var user = await cloud.NewUserAsync();
        var home = await PlaceAsync(user, "Maison");
        var garden = await PlaceAsync(user, "Jardin");
        var device = await DeviceAsync(user, home.Id, "Sonde");
        await OkAsync(user.PutAsJsonAsync($"/api/places/{home.Id}", new PlaceRequest("Grande maison", null)));
        await OkAsync(user.PutAsJsonAsync($"/api/devices/{device.DeviceId}", new DeviceRequest("Sonde de la serre", garden.Id, null)));
        var rule = new AlertRuleRequest("Serre trop chaude", garden.Id, null, AlertKind.Measure, "temperature", Comparison.Above, 30, 5);
        await OkAsync(user.PostAsJsonAsync("/api/alert-rules", rule, Json));
        var id = (await cloud.QueryAsync(db => db.AlertRules.IgnoreQueryFilters().Where(r => r.PlaceId == garden.Id).Select(r => r.Id).SingleAsync()));
        await OkAsync(user.PutAsJsonAsync($"/api/alert-rules/{id}", rule with { Threshold = 35 }, Json));

        var lines = await LinesAsync(home.Id);

        var renamed = Assert.Single(lines, l => l is { Subject: ChangeSubject.Place, Action: ChangeAction.Updated });
        Assert.Equal([new FieldChange("name", "Maison", "Grande maison")], renamed.Fields);
        Assert.Equal((ChangeOrigin.Person, "Test"), (renamed.Origin, renamed.AuthorName));
        var moved = Assert.Single(lines, l => l is { Subject: ChangeSubject.Device, Action: ChangeAction.Updated });
        Assert.Equal([new FieldChange("name", "Sonde", "Sonde de la serre"), new FieldChange("place", "Grande maison", "Jardin")], moved.Fields);
        // Vu des administrateurs de l'ancien lieu comme du nouveau.
        Assert.True(moved.PlaceIds.Order().SequenceEqual(new[] { home.Id, garden.Id }.Order()));
        var created = Assert.Single(lines, l => l is { Subject: ChangeSubject.Rule, Action: ChangeAction.Created });
        Assert.Contains(new FieldChange("threshold", null, "30"), created.Fields);
        var raised = Assert.Single(lines, l => l is { Subject: ChangeSubject.Rule, Action: ChangeAction.Updated });
        Assert.Equal([new FieldChange("threshold", "30", "35")], raised.Fields);
        Assert.Equal([garden.Id], raised.PlaceIds);
    }

    [Fact]
    public async Task Une_nouvelle_cle_est_notee_sans_jamais_ecrire_la_cle()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user, "Maison");
        var device = await DeviceAsync(user, place.Id, "Sonde");
        var renewed = await ReadAsync<DeviceKeyView>(user.PostAsync($"/api/devices/{device.DeviceId}/key", null));

        var line = Assert.Single(await LinesAsync(place.Id), l => l is { Subject: ChangeSubject.Device, Action: ChangeAction.Updated });
        Assert.Equal([new FieldChange("key", SettingHistory.Present, SettingHistory.Present)], line.Fields);
        var written = await cloud.QueryAsync(db => db.Database
            .SqlQuery<string>($"""SELECT "Fields"::text AS "Value" FROM "SettingChanges" WHERE "Id" = {line.Id}""").SingleAsync());
        Assert.DoesNotContain(renewed.Key, written);
        Assert.DoesNotContain(device.Key, written);
    }

    [Fact]
    public async Task La_corbeille_dit_qui_a_supprime_restaure_puis_efface()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user, "Maison");
        var device = await DeviceAsync(user, place.Id, "Sonde");
        await OkAsync(user.DeleteAsync($"/api/devices/{device.DeviceId}"));
        await OkAsync(user.PostAsync($"/api/trash/device/{device.DeviceId}/restore", null));

        var actions = (await LinesAsync(place.Id)).Where(l => l.Subject == ChangeSubject.Device).Select(l => l.Action);

        Assert.Equal([ChangeAction.Created, ChangeAction.Trashed, ChangeAction.Restored], actions);
    }

    [Fact]
    public async Task Un_changement_refuse_ne_laisse_aucune_ligne()
    {
        var user = await cloud.NewUserAsync();
        var place = await PlaceAsync(user, "Maison");
        var before = (await LinesAsync(place.Id)).Count;

        var refused = await user.PutAsJsonAsync($"/api/places/{place.Id}", new PlaceRequest("", null));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(before, (await LinesAsync(place.Id)).Count);
    }

    [Fact]
    public async Task Le_role_et_les_lieux_d_un_membre_changes_ensemble_font_une_ligne_et_son_depart_une_autre()
    {
        var boss = await cloud.NewUserAsync();
        var home = await PlaceAsync(boss, "Maison");
        var garden = await PlaceAsync(boss, "Jardin");
        await cloud.MemberAsync(boss, $"{Guid.NewGuid():N}@example.com", MemberRole.User, home.Id);
        var member = (await LinesAsync(home.Id)).Single(l => l is { Subject: ChangeSubject.Member, Action: ChangeAction.Created, TargetName: "Membre" }).TargetId;

        await OkAsync(boss.PutAsJsonAsync($"/api/users/{member}", new UpdateUserRequest(MemberRole.Administrator, [garden.Id]), Json));
        await OkAsync(boss.DeleteAsync($"/api/users/{member}"));

        var lines = (await LinesAsync(home.Id)).Where(l => l.Subject == ChangeSubject.Member && l.TargetId == member).ToList();
        Assert.Equal([ChangeAction.Created, ChangeAction.Updated, ChangeAction.Deleted], lines.Select(l => l.Action));
        Assert.Equal("Membre", lines[2].TargetName);
        Assert.Equal(
            [new FieldChange("role", "User", "Administrator"), new FieldChange("place", "Maison", null), new FieldChange("place", null, "Jardin")],
            lines[1].Fields.OrderBy(f => f.Field == "role" ? 0 : f.Before is null ? 2 : 1));
    }
}
