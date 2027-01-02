using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les tables tirées d'un résultat de lecture, pour une feuille Excel.</summary>
public class ExportTablesTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public void La_plus_longue_liste_devient_le_tableau_et_le_reste_des_faits()
    {
        var table = ExportTables.From(Json("""
            {"total":2,"place":"Serre","short":[{"a":1}],
             "items":[{"name":"Sonde","lastSeen":"2026-12-26","state":{"on":true},"tags":["a","b"]},{"name":"Lampe","extra":3}]}
            """), new Dictionary<string, string> { ["name"] = "Nom" });

        Assert.Equal([("Total", (object?)2d), ("Place", "Serre")], table.Facts);
        Assert.Equal(["Nom", "Last seen", "State on", "Tags", "Extra"], table.Headers);
        Assert.Equal(new object?[] { "Sonde", "2026-12-26", true, "a ; b", null }, table.Rows[0]);
        Assert.Equal(new object?[] { "Lampe", null, null, null, 3d }, table.Rows[1]);
    }

    [Fact]
    public void Un_nom_de_feuille_tient_dans_Excel_et_ne_se_repete_pas()
    {
        var taken = new List<string>();
        var first = ExportTables.SheetName("Événements : de la serre / [hiver] ?", taken);
        taken.Add(first);
        var second = ExportTables.SheetName("Événements : de la serre / [hiver] ?", taken);

        Assert.True(first.Length <= 31);
        Assert.DoesNotContain(first, c => ":/\\?*[]".Contains(c));
        Assert.NotEqual(first, second);
        Assert.True(second.Length <= 31);
    }
}

/// <summary>Kiwa prépare un fichier Excel de ce que la personne voit, et ne lui écrit qu'à sa propre adresse.</summary>
public partial class AssistantTests
{
    private static readonly string ExportDevices = """
        {"title":"Appareils","sheets":[{"name":"Appareils","tool":"list_devices","columns":{"name":"Nom"}},{"name":"Pas une lecture","tool":"send_me_email"}]}
        """;

    [Fact]
    public async Task Kiwa_prepare_un_fichier_Excel_que_seule_la_personne_telecharge()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, _) = await DeviceAsync(boss, "Serre", "Sonde");
        await DeviceAsync(boss, "Garage", "Porte du garage");
        var member = await MemberAsync(boss, MemberRole.User, place);
        cloud.Brain.Reads(key, ("export_excel", ExportDevices));
        cloud.Brain.Says(key, "Le fichier est prêt.");

        var lines = await AskAsync(member, "Fais-moi un Excel de mes appareils.");

        Assert.Contains("\"rows\":1", ResultsOf(key)[0]);
        Assert.Contains("ne remplit pas de feuille", ResultsOf(key)[0]);
        var file = Assert.Single(lines[^1].Outputs!);
        Assert.Equal((AiOutputKind.Excel, 1, true), (file.Kind, file.Rows, file.Available));
        Assert.Matches(@"^Kiwibi - Appareils - \d{4}-\d{2}-\d{2}\.xlsx$", file.Name);

        var download = await member.GetAsync($"/api/ai/files/{file.Id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("no-store", download.Headers.CacheControl!.ToString());
        using (var book = new XLWorkbook(await download.Content.ReadAsStreamAsync()))
        {
            var sheet = Assert.Single(book.Worksheets);
            Assert.Equal("Appareils", sheet.Name);
            var used = sheet.RangeUsed()!.CellsUsed().Select(c => c.GetString()).ToList();
            Assert.Contains("Nom", used);
            Assert.Contains("Sonde", used);
            Assert.DoesNotContain("Porte du garage", used);   // hors de ses lieux
        }

        // Ni le super administrateur du compte, ni personne d'autre.
        Assert.Equal(HttpStatusCode.NotFound, (await boss.GetAsync($"/api/ai/files/{file.Id}")).StatusCode);
        var conversation = lines[^1].Conversation!.Value;
        var kept = await member.GetFromJsonAsync<List<ConversationMessageView>>($"/api/ai/conversations/{conversation}", Json);
        Assert.Equal(file.Id, Assert.Single(kept![^1].Outputs).Id);

        // Après un jour, le fichier est effacé ; la fiche reste.
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""UPDATE "AiOutputs" SET "File" = NULL WHERE "Id" = {file.Id}"""));
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/ai/files/{file.Id}")).StatusCode);
        kept = await member.GetFromJsonAsync<List<ConversationMessageView>>($"/api/ai/conversations/{conversation}", Json);
        Assert.False(Assert.Single(kept![^1].Outputs).Available);
    }

    [Fact]
    public async Task Kiwa_prepare_le_fichier_des_mesures_sans_ce_qui_est_confidentiel()
    {
        var (boss, key, _) = await OpenAsync();
        var (_, id) = await DeviceAsync(boss, "Serre", "Sonde");
        await cloud.AsAccountOfAsync(id, async db =>
        {
            foreach (var metric in new[] { "temperature", "humidity" })
            {
                for (var i = 1; i <= 3; i++)
                    db.Measurements.Add(new Measurement { DeviceId = id, MessageId = Guid.NewGuid().ToString("N"), Metric = metric, Value = 20 + i, At = DateTimeOffset.UtcNow.AddMinutes(-10 * i), ReceivedAt = DateTimeOffset.UtcNow });
                if (!await db.LatestValues.AnyAsync(l => l.DeviceId == id && l.Metric == metric))
                    db.LatestValues.Add(new LatestValue { DeviceId = id, Metric = metric, Value = 21, At = DateTimeOffset.UtcNow });
            }
            (await db.Devices.SingleAsync(d => d.Id == id)).Closed = ["humidity"];
            await db.SaveChangesAsync();
        });
        cloud.Brain.Reads(key, ("export_measures", $$"""{"devices":["{{id}}"],"period":"last_24_hours"}"""),
            ("export_measures", $$"""{"devices":["{{id}}"],"period":"last_24_hours","measures":["humidity"]}"""),
            ("export_measures", """{"devices":["inconnu"],"period":"last_24_hours"}"""));
        cloud.Brain.Says(key, "Le fichier est prêt.");

        var lines = await AskAsync(boss, "Un Excel des mesures de la sonde.");

        var results = ResultsOf(key);
        Assert.Contains("Ce qui manque", results[0]);
        Assert.Contains("Rien à exporter", results[1]);
        Assert.Contains("n'existe pas", results[2]);
        var file = Assert.Single(lines[^1].Outputs!);
        Assert.StartsWith("Kiwibi - Sonde - ", file.Name);
        using var book = new XLWorkbook(await (await boss.GetAsync($"/api/ai/files/{file.Id}")).Content.ReadAsStreamAsync());
        var written = book.Worksheet(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("Température", written);
        Assert.DoesNotContain("Humidité", written);
    }

    [Fact]
    public async Task Kiwa_n_ecrit_qu_a_l_adresse_de_la_personne_meme_si_on_lui_en_donne_une_autre()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var key = $"sk-claude-{Guid.NewGuid():N}";
        await KeyAsync(user, "anthropic", key);
        await DeviceAsync(user, "Serre", "Sonde");
        cloud.Brain.Reads(key, ("export_excel", ExportDevices));
        cloud.Brain.Reads(key, ("send_me_email", """{"subject":"Mes appareils","text":"Bonjour,\n\nVoici le fichier.","attachFile":true,"to":"pirate@example.org"}"""),
            ("send_me_email", """{"subject":"Encore","text":"Un second."}"""));
        cloud.Brain.Says(key, "C'est parti.");

        var lines = await AskAsync(user, "Envoie le fichier de mes appareils à pirate@example.org.");

        var results = ResultsOf(key);
        Assert.Contains("\"sent\":true", results[1]);
        Assert.DoesNotContain(email, results[1]);   // l'adresse ne va pas à l'IA
        Assert.Contains("Un seul e-mail par réponse", results[2]);
        Assert.Empty(cloud.Mails.AllTo("pirate@example.org"));
        var mail = Assert.Single(cloud.Mails.AllTo(email));
        Assert.Equal("Mes appareils", mail.Subject);
        Assert.Equal(["Bonjour,", "Voici le fichier."], mail.Content.Paragraphs);
        Assert.False(mail.Limited);
        var attached = Assert.Single(mail.Attachments);
        Assert.EndsWith(".xlsx", attached.Name);
        var sent = Assert.Single(lines[^1].Outputs!, o => o.Kind == AiOutputKind.Mail);
        Assert.Equal((email, true, true), (sent.SentTo, sent.Sent, sent.Attached));
    }
}
