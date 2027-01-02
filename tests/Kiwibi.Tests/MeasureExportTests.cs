using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClosedXML.Excel;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Application.Readings;
using Kiwibi.Cloud.Api;
using NSubstitute;

namespace Kiwibi.Tests;

/// <summary>Un fichier de mesures : tout ce qui est gardé, ce qui manque, et rien de ce que la personne ne voit pas.</summary>
[Collection(nameof(CloudCollection))]
public class MeasureExportTests(CloudFixture cloud)
{
    private const string Zone = "Europe/Paris";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
    /// <summary>Avant-hier à midi, temps universel.</summary>
    private static readonly DateTimeOffset Noon = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-2).AddHours(12), TimeSpan.Zero);
    private static string Day(int offset) => Noon.AddDays(offset).ToString("yyyy-MM-dd");

    /// <summary>Une mesure toutes les cinq minutes de midi à 18 h, sauf de 14 h à 16 h ; la première a eu un pic dans sa minute.</summary>
    private async Task<(HttpClient User, string Id)> MeasuredAsync(string name)
    {
        var user = await cloud.NewUserAsync();
        var place = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Magasin", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        var id = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null))).Content.ReadFromJsonAsync<DeviceKeyView>(Json))!.DeviceId;
        await cloud.AsAccountOfAsync(id, async db =>
        {
            for (var minute = 0; minute <= 360; minute += 5)
                if (minute is <= 120 or >= 240)
                    db.Measurements.Add(new Measurement
                    {
                        DeviceId = id, MessageId = Guid.NewGuid().ToString("N"), Metric = "temperature", Value = 4.25, High = minute == 0 ? 9.5 : null,
                        At = Noon.AddMinutes(minute), ReceivedAt = Noon,
                    });
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "temperature", Value = 4.25, At = Noon });
            await db.SaveChangesAsync();
        });
        return (user, id);
    }

    private static ExportMeasures Asked(string id, ExportDetail detail = ExportDetail.All, ExportFormat format = ExportFormat.Excel) =>
        new([new ExportedDevice(id)], Day(0), Day(0), Zone, detail, format);

    private static async Task<(byte[] Content, string Name)> ReadAsync(HttpClient user, ExportMeasures asked)
    {
        var response = await user.PostAsJsonAsync("/api/measurements/export", asked, Json);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadAsByteArrayAsync(), response.Content.Headers.ContentDisposition!.FileNameStar!);
    }

    [Fact]
    public async Task Le_classeur_a_les_mesures_et_ce_qui_manque()
    {
        // Un nom qui commence par « = » ne doit pas devenir une formule.
        var (user, id) = await MeasuredAsync("=Réserve & \"froid\"");
        var (content, name) = await ReadAsync(user, Asked(id));
        Assert.Equal($"Kiwibi - =Réserve & froid - {Day(0)} - {Day(0)}.xlsx", name);

        using var book = new XLWorkbook(new MemoryStream(content));
        Assert.Equal(["Mesures", "Ce qui manque"], book.Worksheets.Select(s => s.Name));
        var sheet = book.Worksheet(1);
        Assert.Equal(Zone, sheet.Cell(3, 2).GetString());
        Assert.Equal(["Appareil", "Lieu", "Mesure", "Unité", "Date et heure", "Temps universel (UTC)", "Valeur", "Plus basse", "Plus haute"],
            Enumerable.Range(1, 9).Select(c => sheet.Cell(7, c).GetString()));
        var first = sheet.Row(8);
        Assert.Equal(("=Réserve & \"froid\"", false, "Magasin", "Température", "°C"),
            (first.Cell(1).GetString(), first.Cell(1).HasFormula, first.Cell(2).GetString(), first.Cell(3).GetString(), first.Cell(4).GetString()));
        var local = TimeZoneInfo.ConvertTime(Noon, TimeZoneInfo.FindSystemTimeZoneById(Zone)).DateTime;
        Assert.Equal((local, Noon.UtcDateTime), (first.Cell(5).GetDateTime(), DateTime.SpecifyKind(first.Cell(6).GetDateTime(), DateTimeKind.Utc)));
        Assert.Equal((4.25, 4.25, 9.5), (first.Cell(7).GetDouble(), first.Cell(8).GetDouble(), first.Cell(9).GetDouble()));
        Assert.Equal(7 + 50, sheet.LastRowUsed()!.RowNumber());

        var missing = book.Worksheet(2);
        Assert.Equal((120, "Kiwibi ne sait pas pourquoi.", 300), (missing.Cell(2, 6).GetValue<int>(), missing.Cell(2, 7).GetString(), missing.Cell(2, 8).GetValue<int>()));
    }

    [Fact]
    public async Task Une_ligne_par_heure_en_CSV_et_dans_la_langue_de_la_page()
    {
        var (user, id) = await MeasuredAsync("-Réserve; haute");
        user.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var (content, name) = await ReadAsync(user, Asked(id, ExportDetail.Hourly, ExportFormat.Csv));
        Assert.EndsWith(".zip", name);
        using var zip = new ZipArchive(new MemoryStream(content));
        Assert.Equal(["Readings.csv", "What's missing.csv"], zip.Entries.Select(e => e.FullName));
        var lines = (await new StreamReader(zip.Entries[0].Open()).ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.StartsWith("Device;Place;Reading;Unit;Date and time;Universal time (UTC);Average;Lowest;Highest", lines[0]);
        // Midi, 13 h, 14 h (sa seule première mesure), 16 h, 17 h, 18 h : rien n'est inventé pour 15 h.
        Assert.Equal(1 + 6, lines.Length);
        Assert.StartsWith("\"'-Réserve; haute\";Magasin;Temperature;°C;", lines[1]);
        Assert.EndsWith($"{Noon.UtcDateTime:yyyy-MM-dd HH:mm:ss};4.25;4.25;9.5", lines[1]);
    }

    [Fact]
    public async Task En_JSON_les_noms_des_champs_ne_changent_pas_avec_la_langue()
    {
        var (user, id) = await MeasuredAsync("Réserve");
        user.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var (content, name) = await ReadAsync(user, Asked(id, ExportDetail.Hourly, ExportFormat.Json));
        Assert.EndsWith(".zip", name);
        using var zip = new ZipArchive(new MemoryStream(content));
        Assert.Equal("measures.json", Assert.Single(zip.Entries).FullName);
        var text = await new StreamReader(zip.Entries[0].Open()).ReadToEndAsync();
        Assert.Contains("\"Réserve\"", text);
        var file = JsonDocument.Parse(text).RootElement;
        Assert.Equal((Zone, "hourly"), (file.GetProperty("timeZone").GetString(), file.GetProperty("detail").GetString()));
        var measures = file.GetProperty("measures").Deserialize<List<MeasureRow>>(Json)!;
        Assert.Equal(6, measures.Count);
        Assert.Equal(new MeasureRow(id, "Réserve", "Magasin", "temperature", "Temperature", "°C", measures[0].At, 4.25, 4.25, 9.5), measures[0]);
        // L'heure du lieu, avec son décalage : aucun doute sur l'instant.
        Assert.Equal((Noon, TimeZoneInfo.FindSystemTimeZoneById(Zone).GetUtcOffset(Noon)), (measures[0].At, measures[0].At.Offset));
        // De 14 h à 16 h, puis de 18 h à la fin du jour demandé.
        var gaps = file.GetProperty("missing").Deserialize<List<MissingRow>>(Json)!;
        var missing = gaps[0];
        Assert.Equal(2, gaps.Count);
        Assert.Equal((120, Kiwibi.Core.Readings.GapCause.Unknown, "temperature"), ((int)(missing.To - missing.From).TotalMinutes, missing.Cause, missing.Measure));

        // Jamais dans un e-mail.
        var mails = await user.PutAsJsonAsync("/api/me/readings", new { rhythms = new[] { "daily" }, format = "json", timeZone = Zone }, Json);
        Assert.Equal(HttpStatusCode.BadRequest, mails.StatusCode);
    }

    [Fact]
    public async Task Les_demandes_impossibles_sont_refusees()
    {
        var (user, id) = await MeasuredAsync("Réserve");
        async Task RefusedAsync(HttpClient who, ExportMeasures asked, HttpStatusCode expected) =>
            Assert.Equal(expected, (await who.PostAsJsonAsync("/api/measurements/export", asked, Json)).StatusCode);
        var asked = Asked(id);
        await RefusedAsync(await cloud.NewUserAsync(), asked, HttpStatusCode.NotFound);
        await RefusedAsync(user, asked with { Devices = [] }, HttpStatusCode.BadRequest);
        await RefusedAsync(user, asked with { Devices = [.. Enumerable.Range(0, 11).Select(i => new ExportedDevice($"x{i}"))] }, HttpStatusCode.BadRequest);
        await RefusedAsync(user, asked with { Devices = [new ExportedDevice(id, ["humidity"])] }, HttpStatusCode.BadRequest);
        await RefusedAsync(user, asked with { From = Day(0), To = Day(-1) }, HttpStatusCode.BadRequest);
        await RefusedAsync(user, asked with { From = Day(-400) }, HttpStatusCode.BadRequest);
        await RefusedAsync(user, asked with { From = Day(30), To = Day(31) }, HttpStatusCode.BadRequest);
        await RefusedAsync(user, asked with { TimeZone = "Mars/Olympus" }, HttpStatusCode.BadRequest);
        // Refusé ou terminé, un export ne bloque pas le suivant.
        await ReadAsync(user, asked);
        await ReadAsync(user, asked);
    }

    [Fact]
    public void Un_export_a_la_fois_par_personne()
    {
        var (clock, now) = (Substitute.For<TimeProvider>(), Noon);
        clock.GetUtcNow().Returns(_ => now);
        var gate = new ExportGate(clock);
        var (one, other) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.True(gate.TryEnter(one));
        now = now.AddMinutes(1);
        Assert.False(gate.TryEnter(one));
        Assert.True(gate.TryEnter(other));
        gate.Leave(one);
        Assert.True(gate.TryEnter(one));
        now = now.AddMinutes(16);
        Assert.True(gate.TryEnter(one));
    }
}
