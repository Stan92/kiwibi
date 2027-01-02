using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Reports;
using Kiwibi.Application.Places;
using Kiwibi.Application.Readings;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Readings;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Kiwibi.Tests;

/// <summary>Ce que raconte un rapport : les dépassements, ce qui manque, à l'heure de la personne.</summary>
public class ReportTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static DateTimeOffset At(int month, int day, int hour = 0, int minute = 0)
    {
        var local = new DateTime(2026, month, day, hour, minute, 0);
        return new DateTimeOffset(local, Paris.GetUtcOffset(local)).ToUniversalTime();
    }

    private static List<Sample> Every5(Span period, Func<DateTimeOffset, double> value, params (DateTimeOffset Since, DateTimeOffset Until)[] holes)
    {
        var samples = new List<Sample>();
        for (var at = period.From; at < period.To; at = at.AddMinutes(5))
            if (!holes.Any(h => at > h.Since && at < h.Until)) samples.Add(new(at, value(at), value(at), value(at)));
        return samples;
    }

    [Fact]
    public void Un_mois_a_une_case_par_jour_et_les_jours_de_changement_d_heure_sont_entiers()
    {
        var march = Report.Split(new Span(At(3, 1), At(4, 1)), Grain.Day, Paris);
        Assert.Equal((31, 23d), (march.Count, (march[28].To - march[28].From).TotalHours));
        var october = Report.Split(new Span(At(10, 1), At(11, 1)), Grain.Day, Paris);
        Assert.Equal((31, 25d), (october.Count, (october[24].To - october[24].From).TotalHours));
        // Les cases se suivent, sans trou ni recouvrement, même la nuit où une heure passe deux fois.
        foreach (var grain in Enum.GetValues<Grain>())
        {
            var slices = Report.Split(new Span(At(10, 20), At(11, 3)), grain, Paris);
            Assert.Equal((At(10, 20), At(11, 3)), (slices[0].From, slices[^1].To));
            Assert.All(slices.Zip(slices.Skip(1)), pair => Assert.Equal(pair.First.To, pair.Second.From));
            Assert.All(slices, slice => Assert.True(slice.To > slice.From));
        }
    }

    [Theory]
    [InlineData(1, Grain.Hour, Grain.HalfHour)]
    [InlineData(7, Grain.Day, Grain.ThreeHours)]
    [InlineData(31, Grain.Day, Grain.Day)]
    [InlineData(92, Grain.Week, Grain.Week)]
    [InlineData(366, Grain.Month, Grain.Week)]
    public void Le_detail_suit_la_longueur_de_la_periode(int days, Grain cells, Grain points)
    {
        var period = new Span(At(1, 1), At(1, 1).AddDays(days));
        Assert.Equal((cells, points), (Report.CellsOf(period), Report.PointsOf(period)));
    }

    [Fact]
    public void Un_depassement_et_un_trou_se_voient_au_bon_jour()
    {
        var period = new Span(At(12, 1), At(12, 8));
        (DateTimeOffset, DateTimeOffset) hole = (At(12, 5, 1), At(12, 5, 7));
        var samples = Every5(period, at => at >= At(12, 3, 2) && at < At(12, 3, 3) ? 9 : 3, hole);
        var series = Report.Build(samples, new Limit(0, 0), new Limit(4, 10), [hole], period, Paris);

        var excess = Assert.Single(series.Excesses);
        Assert.Equal((At(12, 3, 2), 60d, 9d, true), (excess.Since, excess.Lasted.TotalMinutes, excess.Peak, excess.Above));
        Assert.Equal([false, false, true, false, false, false, false], series.Cells.Select(c => c.Over));
        Assert.Equal([false, false, false, false, true, false, false], series.Cells.Select(c => c.Lacks));
        // Une heure hors des limites sur 161 h 55 mesurées : le trou ne compte ni pour, ni contre.
        Assert.Equal(1 - 60 / (7 * 1440 - 5 - 360d), series.Inside!.Value, 6);
        Assert.Equal(24, series.Hours.Count);
        Assert.InRange(series.Worst.Count, 20, 40);
        Assert.Equal(9, series.Worst.Max(w => w.Value));
    }

    [Fact]
    public void Une_pointe_d_un_instant_ne_compte_que_si_la_regle_la_compte()
    {
        var period = new Span(At(12, 1), At(12, 2));
        var samples = Every5(period, _ => 3);
        samples[100] = samples[100] with { High = 6 };
        Assert.Empty(Report.Build(samples, null, new Limit(4, 10), [], period, Paris).Excesses);
        Assert.Equal(6, Assert.Single(Report.Build(samples, null, new Limit(4, 0), [], period, Paris).Excesses).Peak);
    }

    [Fact]
    public void Un_long_depassement_garde_sa_pointe_avec_peu_de_points()
    {
        var period = new Span(At(1, 1), At(12, 1));
        var samples = Every5(period, at => at == At(6, 5, 12) ? 50 : 20);
        var series = Report.Build(samples, null, new Limit(10, 0), [], period, Paris);
        Assert.InRange(series.Worst.Count, 200, 401);
        Assert.Equal(50, series.Worst.Max(w => w.Value));
    }

    [Fact]
    public void Un_logo_blanc_se_montre_sur_un_fond_sombre()
    {
        static byte[] Logo(SKColor ground, SKColor mark)
        {
            using var bitmap = new SKBitmap(100, 40);
            bitmap.Erase(ground);
            bitmap.Erase(mark, new SKRectI(10, 10, 60, 30));
            return bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        }
        Assert.True(LogoTone.IsLight(Logo(SKColors.Transparent, SKColors.White)));
        Assert.False(LogoTone.IsLight(Logo(SKColors.Transparent, SKColors.DarkRed)));
        // Sa propre plaque blanche : rien à changer.
        Assert.False(LogoTone.IsLight(Logo(SKColors.White, SKColors.DarkRed)));
    }

    private static ReportSection Section(ReportSeries series, Limit? max = null, string name = "Réserve", int? missing = 0) => new(name, "Magasin", "Température", "°C", 1, null, max, series, missing, []);

    /// <summary>Toutes les formes qu'un vrai compte peut donner : rien ne doit empêcher le rapport de sortir.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void Le_rapport_se_dessine_quelle_que_soit_la_matiere(string language)
    {
        var period = new Span(At(12, 1), At(12, 2));
        byte[] Draw(params ReportSection[] sections) => ReportPdf.Draw(new ReportContent("Épicerie Ωμέγα 🌱", period, Paris, language, At(12, 2, 7), null, [.. sections], 0));
        var limit = new Limit(4, 0);
        var empty = Report.Build([], null, null, [], period, Paris);
        Assert.Equal(2, Pages(Draw(Section(empty, missing: null))));
        Assert.Equal(2, Pages(Draw(Section(Report.Build([new(At(12, 1, 3), 5, 5, 5)], null, limit, [], period, Paris), limit, missing: null))));
        Assert.Equal(2, Pages(Draw(Section(Report.Build(Every5(period, _ => 0), null, null, [], period, Paris), name: new string('W', 200)))));
        // Toujours au-dessus, puis beaucoup de dépassements : la liste continue page suivante.
        Assert.Equal(2, Pages(Draw(Section(Report.Build(Every5(period, _ => 1e7), null, limit, [], period, Paris), limit))));
        var often = Section(Report.Build(Every5(period, at => at.Minute < 30 ? 3 : 5), null, limit, [], period, Paris), limit);
        Assert.Equal(24, often.Series.Excesses.Count);
        Assert.Equal(3, Pages(Draw(often)));
        Assert.Equal(1 + 1 + 20, Pages(Draw([.. Enumerable.Repeat(Section(empty, missing: null), 20)])));
    }

    internal static int Pages(byte[] pdf)
    {
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        return Regex.Count(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b");
    }
}

/// <summary>Le rapport d'un vrai compte : ses limites viennent de ses alertes, et le logo est le sien.</summary>
[Collection(nameof(CloudCollection))]
public class AccountReportTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    private static readonly DateTimeOffset Noon = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-2).AddHours(12), TimeSpan.Zero);

    private async Task<(HttpClient User, string Id, Guid Place)> MeasuredAsync()
    {
        var user = await cloud.NewUserAsync();
        var place = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Magasin", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        var id = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Réserve", place, null))).Content.ReadFromJsonAsync<DeviceKeyView>(Json))!.DeviceId;
        await cloud.AsAccountOfAsync(id, async db =>
        {
            for (var minute = 0; minute < 360; minute += 5)
                db.Measurements.Add(new Measurement { DeviceId = id, MessageId = Guid.NewGuid().ToString("N"), Metric = "temperature", Value = minute is >= 60 and < 120 ? 9 : 3, At = Noon.AddMinutes(minute), ReceivedAt = Noon });
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "temperature", Value = 3, At = Noon });
            // Une mesure qu'il n'envoie plus : elle n'a pas sa page.
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "humidity", Value = 50, At = Noon.AddDays(-40) });
            await db.SaveChangesAsync();
        });
        return (user, id, place);
    }

    private static ExportMeasures Asked(string id) => new([new ExportedDevice(id)], Noon.ToString("yyyy-MM-dd"), Noon.ToString("yyyy-MM-dd"), "Etc/UTC", ExportDetail.All, ExportFormat.Pdf);

    [Fact]
    public async Task Le_rapport_se_telecharge()
    {
        var (user, id, _) = await MeasuredAsync();
        var response = await user.PostAsJsonAsync("/api/measurements/export", Asked(id), Json);
        Assert.Equal((HttpStatusCode.OK, "application/pdf"), (response.StatusCode, response.Content.Headers.ContentType!.MediaType));
        Assert.EndsWith(".pdf", response.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(2, ReportTests.Pages(await response.Content.ReadAsByteArrayAsync()));

        var other = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/measurements/export", Asked(id), Json)).StatusCode);
    }

    [Fact]
    public async Task Les_limites_sont_celles_de_l_alerte_la_plus_proche()
    {
        var (_, id, place) = await MeasuredAsync();
        await cloud.AsAccountOfAsync(id, async db =>
        {
            AlertRule Rule(Comparison way, double threshold, string? device, int minutes = 10) =>
                new() { Name = "Froid", Kind = AlertKind.Measure, Signal = "temperature", Comparison = way, Threshold = threshold, Minutes = minutes, DeviceId = device, PlaceId = device is null ? place : null };
            db.AlertRules.AddRange(
                Rule(Comparison.Above, 2, null), Rule(Comparison.Above, 4, id, 30), Rule(Comparison.Above, 6, id), Rule(Comparison.Below, 1, null),
                new AlertRule { Name = "Éteinte", Kind = AlertKind.Measure, Signal = "temperature", Comparison = Comparison.Below, Threshold = 2, DeviceId = id, Enabled = false },
                new AlertRule { Name = "La nuit", Kind = AlertKind.Measure, Signal = "temperature", Comparison = Comparison.Below, Threshold = 2, DeviceId = id, Modes = [Kiwibi.Core.Modes.HouseMode.Night] },
                new AlertRule { Name = "Autre mesure", Kind = AlertKind.Measure, Signal = "humidity", Comparison = Comparison.Above, Threshold = 3, DeviceId = id });
            await db.SaveChangesAsync();
        });
        var content = await GatherAsync(id);
        var section = Assert.Single(content.Sections);
        Assert.Equal((new Limit(1, 10), new Limit(4, 30)), (section.Min, section.Max));
        Assert.Equal((Noon.AddHours(1), 60d), (Assert.Single(section.Series.Excesses).Since, section.Series.Excesses[0].Lasted.TotalMinutes));
        Assert.Null(content.Logo);
    }

    private async Task<ReportContent> GatherAsync(string id)
    {
        ReportContent? content = null;
        await cloud.InAccountOfAsync(id, async services =>
        {
            var day = new DateTimeOffset(Noon.UtcDateTime.Date, TimeSpan.Zero);
            content = await services.GetRequiredService<MeasureReporter>().GatherAsync(
                [new(id, "Réserve", "Magasin", "temperature", "Température", "°C", 1), new(id, "Réserve", "Magasin", "humidity", "Humidité", "%", 0)],
                new Span(day, day.AddDays(1)), TimeZoneInfo.Utc, "fr", CancellationToken.None);
        });
        return content!;
    }

    private static ByteArrayContent Image(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Transparent);
        return new(bitmap.Encode(format, 90).ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } };
    }

    [Fact]
    public async Task Le_logo_se_choisit_se_voit_et_se_retire()
    {
        var (user, id, _) = await MeasuredAsync();
        Assert.Null((await user.GetFromJsonAsync<LogoView>("/api/account/logo"))!.At);
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync("/api/account/logo/image")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync("/api/account/logo", new StringContent("<svg onload='x'/>"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsync("/api/account/logo", Image(1001, 10))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PutAsync("/api/account/logo", Image(300, 90))).StatusCode);

        Assert.NotNull((await user.GetFromJsonAsync<LogoView>("/api/account/logo"))!.At);
        var image = await user.GetAsync("/api/account/logo/image");
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal(await image.Content.ReadAsByteArrayAsync(), (await GatherAsync(id)).Logo);
        Assert.Equal(2, ReportTests.Pages(await (await user.PostAsJsonAsync("/api/measurements/export", Asked(id), Json)).Content.ReadAsByteArrayAsync()));
        // Un autre compte ne le voit pas.
        Assert.Equal(HttpStatusCode.NotFound, (await (await cloud.NewUserAsync()).GetAsync("/api/account/logo/image")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync("/api/account/logo")).StatusCode);
        Assert.Null((await GatherAsync(id)).Logo);
    }
}
