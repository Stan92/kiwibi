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
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

public class ReadingMailScheduleTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(MailRhythm.Daily, "2027-01-02T05:59:00Z", "2027-01-02T06:00:00Z")]
    [InlineData(MailRhythm.Daily, "2027-01-02T06:00:00Z", "2027-01-03T06:00:00Z")]
    [InlineData(MailRhythm.Weekly, "2027-01-02T12:00:00Z", "2027-01-04T06:00:00Z")]
    [InlineData(MailRhythm.Monthly, "2027-01-01T05:00:00Z", "2027-01-01T06:00:00Z")]
    [InlineData(MailRhythm.Monthly, "2027-01-02T12:00:00Z", "2027-02-01T06:00:00Z")]
    [InlineData(MailRhythm.Monthly, "2026-12-31T23:30:00Z", "2027-01-01T06:00:00Z")]
    [InlineData(MailRhythm.Monthly, "2027-03-05T12:00:00Z", "2027-04-01T05:00:00Z")]
    public void Il_part_a_sept_heures_chez_la_personne(MailRhythm rhythm, string now, string expected) =>
        Assert.Equal(At(expected), ReadingMails.Next(rhythm, At(now), Paris));

    [Theory]
    [InlineData(MailRhythm.Daily, "2027-01-02T06:00:00Z", "2026-12-31T23:00:00Z", "2027-01-01T23:00:00Z")]
    [InlineData(MailRhythm.Weekly, "2027-01-04T06:00:00Z", "2026-12-27T23:00:00Z", "2027-01-03T23:00:00Z")]
    [InlineData(MailRhythm.Monthly, "2027-04-01T05:00:00Z", "2027-02-28T23:00:00Z", "2027-03-31T22:00:00Z")]
    public void Il_raconte_la_periode_ecoulee(MailRhythm rhythm, string due, string from, string to)
    {
        var past = ReadingMails.Past(rhythm, At(due), Paris);
        Assert.Equal((At(from), At(to)), (past.From, past.To));
    }
}

/// <summary>Les mesures envoyées chaque jour, semaine ou mois.</summary>
[Collection(nameof(CloudCollection))]
public class ReadingMailTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    /// <summary>En temps universel : aujourd'hui à sept heures, et hier à midi.</summary>
    private static readonly DateTimeOffset Morning = new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddHours(7), TimeSpan.Zero);
    private static readonly DateTimeOffset Noon = Morning.AddHours(-19);

    private async Task<(HttpClient User, string Email, string Device, Guid Place)> OpenAsync(string name = "Sonde")
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var place = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Serre", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        return (user, email, await DeviceAsync(user, place, name), place);
    }

    /// <summary>Un appareil et ses mesures : de 18 à 22 °C hier de midi à 14 h.</summary>
    private async Task<string> DeviceAsync(HttpClient user, Guid place, string name)
    {
        var id = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null))).Content.ReadFromJsonAsync<DeviceKeyView>(Json))!.DeviceId;
        await cloud.AsAccountOfAsync(id, async db =>
        {
            for (var minute = 0; minute <= 120; minute += 5)
                db.Measurements.Add(new Measurement { DeviceId = id, MessageId = $"{minute}", Metric = "temperature", Value = minute < 60 ? 18 : 22, At = Noon.AddMinutes(minute), ReceivedAt = Noon });
            db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = "temperature", Value = 22, At = Noon });
            await db.SaveChangesAsync();
        });
        return id;
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient user, List<MailRhythm>? rhythms, ExportFormat format = ExportFormat.Excel, List<string>? devices = null, string? zone = "Etc/UTC") =>
        user.PutAsJsonAsync("/api/me/readings", new SetReadingMails(rhythms, format, devices, zone), Json);

    private static async Task<ReadingMailsView> GetAsync(HttpClient user) => (await user.GetFromJsonAsync<ReadingMailsView>("/api/me/readings", Json))!;

    /// <summary>Rend les siens dus à cet instant, sans toucher à ceux des autres essais, puis fait passer l'envoi.</summary>
    private async Task RunAsync(string email, DateTimeOffset due, DateTimeOffset now)
    {
        await cloud.QueryAsync(db => db.ReadingMails.Where(m => m.User!.Email == email).ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAt, due)));
        await cloud.Services.GetRequiredService<ReadingMailSender>().RunAsync(now, CancellationToken.None);
    }

    [Fact]
    public async Task Rien_au_depart_puis_ce_que_la_personne_coche()
    {
        var (user, _, device, _) = await OpenAsync();
        var (_, _, foreign, _) = await OpenAsync();
        var mine = await GetAsync(user);
        Assert.Equal((0, null, null), (mine.Rhythms.Count, mine.Devices, mine.NextAt));
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(user, [MailRhythm.Daily], zone: "Mars/Base")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(user, [MailRhythm.Daily], devices: [])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(user, [MailRhythm.Daily], devices: [foreign])).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(user, [MailRhythm.Monthly, MailRhythm.Daily], ExportFormat.Csv, [device])).StatusCode);
        mine = await GetAsync(user);
        Assert.Equal([MailRhythm.Daily, MailRhythm.Monthly], mine.Rhythms);
        Assert.Equal((ExportFormat.Csv, "Sonde"), (mine.Format, Assert.Single(mine.Devices!).Name));
        Assert.Equal(7, mine.NextAt!.Value.UtcDateTime.Hour);

        Assert.True((await SetAsync(user, [])).IsSuccessStatusCode);
        Assert.Empty((await GetAsync(user)).Rhythms);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/me/readings")).StatusCode);
    }

    [Fact]
    public async Task L_essentiel_est_dans_l_e_mail_et_le_reste_dans_le_fichier_joint()
    {
        var (user, email, device, place) = await OpenAsync();
        await DeviceAsync(user, place, "Coffre");
        await SetAsync(user, [MailRhythm.Daily], devices: [device]);
        await RunAsync(email, Morning, Morning.AddMinutes(1));

        var mail = cloud.Mails.LastTo(email)!;
        Assert.StartsWith("Vos mesures du ", mail.Subject);
        var row = Assert.Single(mail.Content.Table!.Rows);
        Assert.Equal(["Sonde, Température", "18 à 22\u00a0°C", "20,1\u00a0°C"], row[..3]);
        var file = Assert.Single(mail.Attachments!);
        Assert.EndsWith(".xlsx", file.Name);
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        Assert.Equal("Sonde", book.Worksheet(1).Cell(8, 1).GetString());
        Assert.Equal(25, book.Worksheet(1).RowsUsed().Count(r => r.RowNumber() >= 8));
        Assert.True((await GetAsync(user)).NextAt > Morning);

        // Un second passage n'envoie rien de plus ; plus d'un jour de retard non plus.
        await cloud.Services.GetRequiredService<ReadingMailSender>().RunAsync(Morning.AddMinutes(2), CancellationToken.None);
        await RunAsync(email, Morning, Morning.AddHours(25));
        Assert.Same(mail, Assert.Single(cloud.Mails.AllTo(email)));
    }

    [Fact]
    public async Task Le_lien_de_l_e_mail_arrete_tout_sans_connexion()
    {
        var (user, email, _, _) = await OpenAsync();
        await SetAsync(user, [MailRhythm.Weekly, MailRhythm.Monthly]);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync("/api/me/readings/sample", new SendReadingSample("Etc/UTC"), Json)).StatusCode);
        var token = Uri.EscapeDataString(cloud.Mails.LastTo(email)!.Content.Unsubscribe!);
        var visitor = cloud.CreateClient();
        Assert.Contains("\"readings\"", await (await visitor.PostAsync($"/api/unsubscribe?token={token}", null)).Content.ReadAsStringAsync());
        Assert.Empty((await GetAsync(user)).Rhythms);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync($"/api/unsubscribe/undo?token={token}", null)).StatusCode);
    }

    [Fact]
    public async Task Un_membre_ne_recoit_que_les_lieux_qu_il_a_encore()
    {
        var (boss, _, mine, place) = await OpenAsync();
        var second = (await (await boss.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        var other = await DeviceAsync(boss, second, "Coffre");
        var email = $"{Guid.NewGuid():N}@example.com";
        var invitation = (await (await boss.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", email, MemberRole.User, [place, second]), Json)).Content.ReadFromJsonAsync<Kiwibi.Application.Users.InvitationView>(Json))!;
        var member = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(member, await member.PostAsJsonAsync("/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, CloudFixture.Password)));
        Assert.True((await SetAsync(member, [MailRhythm.Daily], devices: [mine, other])).IsSuccessStatusCode);

        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""DELETE FROM "PlaceAccess" WHERE "PlaceId" = {second}"""));
        await RunAsync(email, Morning, Morning.AddMinutes(1));
        Assert.Equal("Sonde, Température", Assert.Single(cloud.Mails.LastTo(email)!.Content.Table!.Rows)[0]);
        Assert.Equal("Sonde", Assert.Single((await GetAsync(member)).Devices!).Name);
    }

    [Fact]
    public async Task Trop_gros_pour_un_e_mail_le_fichier_se_telecharge_dans_Kiwibi()
    {
        var (user, email, device, _) = await OpenAsync();
        await SetAsync(user, [MailRhythm.Daily]);
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Measurements" ("AccountId", "DeviceId", "Metric", "At", "Value", "MessageId", "ReceivedAt")
            SELECT "AccountId", "Id", 'temperature', {Noon} + s * interval '0.14 second', random() * 100, 'g' || s, {Noon} FROM "Devices", generate_series(1, 300000) s WHERE "Id" = {device}
            """));
        await RunAsync(email, Morning, Morning.AddMinutes(1));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.True(mail.Attachments is null or []);
        Assert.Contains(mail.Content.Paragraphs, p => p.Contains("trop gros"));
        var link = new Uri(mail.Content.Button!.Url);
        var day = Noon.ToString("yyyy-MM-dd");
        Assert.Equal($"/readings?rhythm=daily&from={day}&to={day}", link.PathAndQuery);

        var file = await user.PostAsJsonAsync("/api/me/readings/file", new DownloadReadings(MailRhythm.Daily, day, day, "Etc/UTC"), Json);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.True((await file.Content.ReadAsByteArrayAsync()).Length > ReadingMailWriter.MaxAttachment);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/me/readings/file", new DownloadReadings(MailRhythm.Daily, "2026-01-01", "2026-06-01", "Etc/UTC"), Json)).StatusCode);
    }
}
