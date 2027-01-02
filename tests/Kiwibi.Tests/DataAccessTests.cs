using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.DataAccess;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>L'accès en lecture : un tableur lit ses lieux et rien d'autre, tant que la clé et son auteur en ont le droit.</summary>
[Collection(nameof(CloudCollection))]
public class DataAccessTests(CloudFixture cloud)
{
    private const string Measures = "/api/data/v1/measures";
    private const string Zone = "Europe/Paris";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    /// <summary>Hier à midi, temps universel.</summary>
    private static readonly DateTimeOffset Noon = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddHours(-12), TimeSpan.Zero);

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task StatusAsync(HttpStatusCode expected, Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Un lieu et un appareil qui a mesuré la température et l'humidité hier, de midi à une heure.</summary>
    private async Task<(Guid Place, string Device)> MeasuredAsync(HttpClient user, string place, string device)
    {
        var at = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest(place, null)))).Id;
        var id = (await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(device, at, null)))).DeviceId;
        await cloud.AsAccountOfAsync(id, db =>
        {
            foreach (var metric in new[] { "temperature", "humidity" })
            {
                for (var minute = 0; minute < 60; minute += 10)
                    db.Measurements.Add(new Measurement
                    {
                        DeviceId = id, MessageId = Guid.NewGuid().ToString("N"), Metric = metric, Value = 20.5 + minute / 10, At = Noon.AddMinutes(minute), ReceivedAt = Noon,
                    });
                db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = metric, Value = 25.5, At = Noon });
            }
            return Task.CompletedTask;
        });
        return (at, id);
    }

    private static CreateDataKey Asked(Guid[]? places = null, string? lastDay = null, string? password = CloudFixture.Password) =>
        new("Excel du magasin", places, Zone, lastDay, password);

    private static Task<DataKeySecretView> CreateAsync(HttpClient user, params Guid[] places) =>
        ReadAsync<DataKeySecretView>(user.PostAsJsonAsync("/api/data-keys", Asked(places), Json));

    /// <summary>Un programme, avec cette clé.</summary>
    private HttpClient Reader(string key)
    {
        var client = cloud.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
        return client;
    }

    private static async Task<string[]> DevicesAsync(HttpClient reader) =>
        [.. (await ReadAsync<List<DeviceRow>>(reader.GetAsync("/api/data/v1/devices"))).Select(d => d.Device)];

    [Fact]
    public async Task Un_tableur_lit_les_mesures_avec_sa_cle_et_sans_elle_on_la_lui_demande()
    {
        var user = await cloud.NewUserAsync();
        var (_, id) = await MeasuredAsync(user, "Magasin", "Réserve, haute");
        var key = (await CreateAsync(user)).Key;
        Assert.StartsWith("kiwibi_", key);

        // Comme un tableur : d'abord sans rien, puis la clé à la place du mot de passe.
        var excel = cloud.CreateClient();
        var refused = await excel.GetAsync(Measures);
        Assert.Equal((HttpStatusCode.Unauthorized, "Basic"), (refused.StatusCode, refused.Headers.WwwAuthenticate.Single().Scheme));
        excel.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("kiwibi:" + key)));
        var hours = await ReadAsync<List<JsonElement>>(excel.GetAsync($"{Measures}?days=3"));
        Assert.Equal(["humidity", "temperature"], hours.Select(h => h.GetProperty("measure").GetString()).Order());
        var hour = hours.Single(h => h.GetProperty("measure").GetString() == "temperature");
        Assert.Equal(["deviceId", "device", "place", "measure", "name", "unit", "at", "average", "min", "max"], hour.EnumerateObject().Select(p => p.Name));
        Assert.Equal((id, "Réserve, haute", "Magasin", "Température", "°C", 23, 20.5, 25.5),
            (hour.GetProperty("deviceId").GetString(), hour.GetProperty("device").GetString(), hour.GetProperty("place").GetString(), hour.GetProperty("name").GetString(),
                hour.GetProperty("unit").GetString(), hour.GetProperty("average").GetDouble(), hour.GetProperty("min").GetDouble(), hour.GetProperty("max").GetDouble()));
        var paris = TimeZoneInfo.FindSystemTimeZoneById(Zone);
        Assert.Equal((Noon, paris.GetUtcOffset(Noon)), (hour.GetProperty("at").GetDateTimeOffset(), hour.GetProperty("at").GetDateTimeOffset().Offset));

        Assert.Equal(6, (await ReadAsync<List<JsonElement>>(excel.GetAsync($"{Measures}?days=3&detail=minute&measure=temperature&device={id}"))).Count);
        var day = Assert.Single(await ReadAsync<List<JsonElement>>(excel.GetAsync($"{Measures}?days=3&detail=day&measure=temperature")));
        Assert.Equal(TimeZoneInfo.ConvertTime(Noon, paris).Date, day.GetProperty("at").GetDateTimeOffset().DateTime);

        var csv = (await excel.GetStringAsync($"{Measures}?days=3&measure=temperature&format=csv")).TrimStart('\uFEFF').Split("\r\n");
        Assert.Equal("deviceId,device,place,measure,name,unit,at,average,min,max", csv[0]);
        Assert.StartsWith($"{id},\"Réserve, haute\",Magasin,temperature,Température,°C,", csv[1]);
        Assert.EndsWith(",23,20.5,25.5", csv[1]);
        // Un Excel français prend « 20.5 » pour du texte : il lui faut la virgule.
        var french = (await excel.GetStringAsync($"{Measures}?days=3&measure=temperature&format=csv&decimal=comma")).TrimStart('\uFEFF').Split("\r\n");
        Assert.Equal("deviceId;device;place;measure;name;unit;at;average;min;max", french[0]);
        Assert.StartsWith($"{id};Réserve, haute;Magasin;", french[1]);
        Assert.EndsWith(";23;20,5;25,5", french[1]);
        Assert.Equal(["Réserve, haute"], await DevicesAsync(excel));
        Assert.Empty(await ReadAsync<List<JsonElement>>(excel.GetAsync("/api/data/v1/faults")));
    }

    [Fact]
    public async Task La_cle_n_ouvre_rien_d_autre_et_ne_se_relit_pas()
    {
        var user = await cloud.NewUserAsync();
        await MeasuredAsync(user, "Magasin", "Réserve");
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/data-keys", Asked(password: "Pas-le-bon-1")));
        var created = await CreateAsync(user);
        var reader = Reader(created.Key);
        await StatusAsync(HttpStatusCode.OK, reader.GetAsync(Measures));
        foreach (var path in new[] { "/api/me", "/api/devices", "/api/data-keys", "/api/webhooks" })
            await StatusAsync(HttpStatusCode.Unauthorized, reader.GetAsync(path));
        // Et la session d'une personne n'ouvre pas ces adresses.
        await StatusAsync(HttpStatusCode.Unauthorized, user.GetAsync(Measures));
        await StatusAsync(HttpStatusCode.Unauthorized, Reader("kiwibi_inventee").GetAsync(Measures));

        var text = await user.GetStringAsync("/api/data-keys");
        Assert.DoesNotContain(created.Key, text);
        var view = Assert.Single(JsonSerializer.Deserialize<List<DataKeyView>>(text, Json)!);
        Assert.Equal(("Excel du magasin", created.Key[^4..], "Test"), (view.Name, view.Hint, view.By));
        Assert.NotNull(view.LastReadAt);
        Assert.Equal(DataKeyScope.Hash(created.Key), await cloud.QueryAsync(db => db.DataKeys.IgnoreQueryFilters().Where(k => k.Id == created.Id).Select(k => k.Hash).SingleAsync()));

        await StatusAsync(HttpStatusCode.NoContent, user.DeleteAsync($"/api/data-keys/{created.Id}"));
        await StatusAsync(HttpStatusCode.Unauthorized, reader.GetAsync(Measures));
    }

    [Fact]
    public async Task Elle_ne_montre_que_ses_lieux_et_jamais_ceux_d_un_autre_compte()
    {
        var (user, other) = (await cloud.NewUserAsync(), await cloud.NewUserAsync());
        var (shop, _) = await MeasuredAsync(user, "Magasin", "Réserve");
        var (_, house) = await MeasuredAsync(user, "Maison", "Salon");
        var (theirs, foreign) = await MeasuredAsync(other, "Ailleurs", "Cave");

        var reader = Reader((await CreateAsync(user, shop)).Key);
        Assert.Equal(["Réserve"], await DevicesAsync(reader));
        Assert.All(await ReadAsync<List<JsonElement>>(reader.GetAsync($"{Measures}?days=3")), m => Assert.Equal("Réserve", m.GetProperty("device").GetString()));
        foreach (var hidden in new[] { house, foreign }) await StatusAsync(HttpStatusCode.NotFound, reader.GetAsync($"{Measures}?device={hidden}"));
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/data-keys", Asked([theirs]), Json));
        Assert.Equal(["Réserve", "Salon"], await DevicesAsync(Reader((await CreateAsync(user)).Key)));
    }

    [Fact]
    public async Task Ce_que_son_auteur_ne_voit_plus_elle_ne_le_montre_plus()
    {
        var owner = await cloud.NewUserAsync();
        var (shop, _) = await MeasuredAsync(owner, "Magasin", "Réserve");
        var (house, _) = await MeasuredAsync(owner, "Maison", "Salon");
        var email = $"{Guid.NewGuid():N}@example.com";
        var admin = await cloud.MemberAsync(owner, email, MemberRole.Administrator, shop);
        // Tout le compte, ou un lieu qui n'est pas le sien : non.
        await StatusAsync(HttpStatusCode.BadRequest, admin.PostAsJsonAsync("/api/data-keys", Asked(), Json));
        await StatusAsync(HttpStatusCode.Forbidden, admin.PostAsJsonAsync("/api/data-keys", Asked([house]), Json));
        var whole = await CreateAsync(owner);
        var mine = await CreateAsync(admin, shop);
        Assert.Equal(mine.Id, Assert.Single(await ReadAsync<List<DataKeyView>>(admin.GetAsync("/api/data-keys"))).Id);
        await StatusAsync(HttpStatusCode.NotFound, admin.DeleteAsync($"/api/data-keys/{whole.Id}"));
        var member = await cloud.MemberAsync(owner, $"{Guid.NewGuid():N}@example.com", MemberRole.User, shop);
        await StatusAsync(HttpStatusCode.Forbidden, member.GetAsync("/api/data-keys"));
        await StatusAsync(HttpStatusCode.Forbidden, member.PostAsJsonAsync("/api/data-keys", Asked([shop]), Json));

        var reader = Reader(mine.Key);
        Assert.Equal(["Réserve"], await DevicesAsync(reader));
        // Son lieu lui est retiré : une liste vide, surtout pas tout le compte.
        var id = await cloud.QueryAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        await cloud.QueryAsync(db => db.PlaceAccess.IgnoreQueryFilters().Where(a => a.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.PlaceId, house)));
        Assert.Empty(await DevicesAsync(reader));
        Assert.Empty(await ReadAsync<List<JsonElement>>(reader.GetAsync($"{Measures}?days=3")));
        // Même si la clé n'a plus aucun lieu écrit : ceux de la personne, pas tout.
        await cloud.QueryAsync(db => db.DataKeys.IgnoreQueryFilters().Where(k => k.Id == mine.Id).ExecuteUpdateAsync(s => s.SetProperty(k => k.PlaceIds, Array.Empty<Guid>())));
        Assert.Equal(["Salon"], await DevicesAsync(reader));
        await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, MemberRole.User)));
        await StatusAsync(HttpStatusCode.Forbidden, reader.GetAsync(Measures));
    }

    [Fact]
    public async Task Rien_de_confidentiel_ne_sort()
    {
        var user = await cloud.NewUserAsync();
        var (_, id) = await MeasuredAsync(user, "Magasin", "Réserve");
        await cloud.AsAccountOfAsync(id, async db => (await db.Devices.SingleAsync(d => d.Id == id)).Closed = ["humidity"]);
        var reader = Reader((await CreateAsync(user)).Key);
        Assert.Equal("temperature", Assert.Single(await ReadAsync<List<JsonElement>>(reader.GetAsync($"{Measures}?days=3"))).GetProperty("measure").GetString());
        Assert.Empty(await ReadAsync<List<JsonElement>>(reader.GetAsync($"{Measures}?days=3&measure=humidity")));
        // Fermé à l'assistant ne veut pas dire fermé à un tableur : c'est un autre choix.
        await cloud.AsAccountOfAsync(id, async db => (await db.Devices.SingleAsync(d => d.Id == id)).ForAssistant = false);
        Assert.Single(await ReadAsync<List<JsonElement>>(reader.GetAsync($"{Measures}?days=3")));
    }

    [Fact]
    public async Task Terminee_ou_compte_suspendu_elle_est_refusee()
    {
        var user = await cloud.NewUserAsync();
        await StatusAsync(HttpStatusCode.BadRequest, user.PostAsJsonAsync("/api/data-keys", Asked(lastDay: "2026-01-01"), Json));
        var tomorrow = DateTimeOffset.UtcNow.AddDays(2).ToString("yyyy-MM-dd");
        var created = await ReadAsync<DataKeySecretView>(user.PostAsJsonAsync("/api/data-keys", Asked(lastDay: tomorrow), Json));
        var reader = Reader(created.Key);
        await StatusAsync(HttpStatusCode.OK, reader.GetAsync(Measures));
        Task<int> EndAsync(DateTimeOffset? at) => cloud.QueryAsync(db => db.DataKeys.IgnoreQueryFilters().Where(k => k.Id == created.Id).ExecuteUpdateAsync(s => s.SetProperty(k => k.EndsAt, at)));
        await EndAsync(DateTimeOffset.UtcNow.AddMinutes(-1));
        await StatusAsync(HttpStatusCode.Forbidden, reader.GetAsync(Measures));
        await EndAsync(null);
        var account = await cloud.QueryAsync(db => db.DataKeys.IgnoreQueryFilters().Where(k => k.Id == created.Id).Select(k => k.AccountId).SingleAsync());
        await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().Where(a => a.Id == account).ExecuteUpdateAsync(s => s.SetProperty(a => a.SuspendedAt, DateTimeOffset.UtcNow)));
        await StatusAsync(HttpStatusCode.Forbidden, reader.GetAsync(Measures));
    }

    [Theory]
    [InlineData("days=0")]
    [InlineData("days=367")]
    [InlineData("from=hier")]
    [InlineData("detail=second")]
    [InlineData("detail=7")]
    [InlineData("detail=minute&days=32")]
    [InlineData("zone=Mars/Olympus")]
    [InlineData("format=xml")]
    [InlineData("format=csv&decimal=dot")]
    public async Task Une_demande_impossible_est_expliquee(string query) =>
        await StatusAsync(HttpStatusCode.BadRequest, Reader((await CreateAsync(await cloud.NewUserAsync())).Key).GetAsync($"{Measures}?{query}"));

    [Fact]
    public async Task Dix_acces_au_plus_rien_pendant_une_assistance_et_tout_se_lit_dans_l_historique()
    {
        var user = await cloud.NewUserAsync();
        for (var i = 0; i < DataKey.MaxPerAccount; i++) await CreateAsync(user);
        await StatusAsync(HttpStatusCode.Conflict, user.PostAsJsonAsync("/api/data-keys", Asked(), Json));
        var history = await user.GetStringAsync("/api/history");
        Assert.Contains("dataKey", history);
        var helper = await cloud.AssistanceAsync(user);
        await StatusAsync(HttpStatusCode.Forbidden, helper.GetAsync("/api/data-keys"));
        await StatusAsync(HttpStatusCode.Forbidden, helper.PostAsJsonAsync("/api/data-keys", Asked(), Json));
    }

    [Fact]
    public async Task Trop_de_lectures_a_la_suite_attendent_une_minute()
    {
        var reader = Reader((await CreateAsync(await cloud.NewUserAsync())).Key);
        HttpResponseMessage last;
        var read = 0;
        while ((last = await reader.GetAsync("/api/data/v1/devices")).IsSuccessStatusCode && read < 100) read++;
        Assert.Equal((30, HttpStatusCode.TooManyRequests), (read, last.StatusCode));
        Assert.Equal(60, last.Headers.RetryAfter!.Delta!.Value.TotalSeconds);
    }
}

public class DataQueryTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Les_derniers_jours_commencent_a_minuit_et_finissent_maintenant()
    {
        var (period, error) = DataQuery.Period(2, null, null, DataDetail.Hour, Now, Paris);
        Assert.Null(error);
        Assert.Equal((new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero), Now), (period.From, period.To));
        // 30 jours, aujourd'hui compris.
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 23, 0, 0, TimeSpan.Zero), DataQuery.Period(null, null, null, DataDetail.Hour, Now, Paris).Period.From);
    }

    [Fact]
    public void Des_dates_comprennent_le_dernier_jour_et_passent_avant_les_jours()
    {
        var (period, _) = DataQuery.Period(3, "2026-12-01", "2026-12-31", DataDetail.Minute, Now, Paris);
        Assert.Equal((new DateTimeOffset(2026, 11, 30, 23, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero)), (period.From, period.To));
        Assert.Equal(Now, DataQuery.Period(null, "2026-12-20", null, DataDetail.Hour, Now, Paris).Period.To);
        Assert.NotNull(DataQuery.Period(null, null, "2026-12-20", DataDetail.Hour, Now, Paris).Error);
        // Octobre a 31 jours et une heure : il passe quand même.
        Assert.Null(DataQuery.Period(null, "2026-10-01", "2026-10-31", DataDetail.Minute, Now, Paris).Error);
    }
}
