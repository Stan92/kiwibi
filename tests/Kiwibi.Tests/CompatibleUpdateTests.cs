using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kiwibi.Admin.Compatibility;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application.Compatibility;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Compatibility;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>D'une liste d'appareils Zigbee à la suivante, sans base ni réseau.</summary>
public sealed class CompatibleUpdateTests
{
    private static string Line(string model, string does = "temperature,humidity", string about = "Sensor", string limit = "") => $"Marque\t{model}\t{about}\t{limit}\t{does}";

    /// <summary>De quoi perdre un appareil sans que la liste soit douteuse.</summary>
    private static readonly string[] Crowd = [.. Enumerable.Range(0, 100).Select(i => Line($"Z{i:000}"))];

    [Fact]
    public void Ce_qui_change_est_trie_du_plus_delicat_au_plus_anodin()
    {
        var found = ZigbeeUpdate.Compare(
            [.. Crowd, Line("moins"), Line("perdu"), Line("plus", "temperature"), Line("phrase"), Line("refuse"), Line("technique")],
            [.. Crowd, Line("moins", "temperature"), Line("plus"), Line("phrase", about: "Better sensor"), Line("refuse", "", limit: "unknown"), Line("nouveau"), Line("technique", "temperature,humidity,chip_temperature")]);

        Assert.Null(found.Refused);
        Assert.Equal(
            [(ChangeSort.Worse, "moins"), (ChangeSort.Worse, "refuse"), (ChangeSort.Gone, "perdu"), (ChangeSort.Added, "nouveau"), (ChangeSort.More, "plus"), (ChangeSort.Words, "phrase")],
            found.Changes.Select(c => (c.Sort, c.Device.Model)));
        Assert.Equal("Humidité", Assert.Single(found.Changes[0].Lost).In("fr"));
        Assert.Equal("Humidité", Assert.Single(found.Changes[4].Gained).In("fr"));
    }

    [Fact]
    public void Un_disparu_reste_dans_la_liste_n_est_annonce_qu_une_fois_et_peut_revenir()
    {
        var first = ZigbeeUpdate.Compare([.. Crowd, Line("perdu")], Crowd);
        Assert.Equal(101, first.Lines.Length);
        var kept = Assert.Single(first.Lines, l => l.Contains("perdu"));
        Assert.Equal(Answer.Computer, ZigbeeCompatible.Read(kept).Answer);

        var second = ZigbeeUpdate.Compare(first.Lines, Crowd);
        Assert.Empty(second.Changes);
        Assert.Equal(first.Lines, second.Lines);

        var back = ZigbeeUpdate.Compare(first.Lines, [.. Crowd, Line("perdu")]);
        Assert.Empty(back.Changes);
        Assert.Contains(Line("perdu"), back.Lines);
    }

    [Fact]
    public void Une_liste_qui_a_trop_perdu_ou_qui_dit_un_mot_inconnu_est_refusee()
    {
        Assert.Null(ZigbeeUpdate.Compare(Crowd, Crowd[5..]).Refused);
        var refused = ZigbeeUpdate.Compare(Crowd, Crowd[6..]).Refused;
        Assert.Equal((6, 100), (refused!.Gone, refused.Known));
        Assert.Contains("inventé", ZigbeeUpdate.Compare(Crowd, [.. Crowd, Line("X", "inventé")]).Refused!.Detail);
    }

    [Fact]
    public void La_liste_livree_se_range_et_se_relit_a_l_identique()
    {
        var lines = CompatibleFile.BuiltIn();
        Assert.Equal(lines, CompatibleFile.Unpack(CompatibleFile.Pack(lines)));
        Assert.Equal(lines, ZigbeeUpdate.Sort(lines));
        var list = new CompatibleList([]);
        var count = list.Count;
        list.Use([.. lines, Line("tout neuf")]);
        Assert.Equal((count + 1, "Marque tout neuf"), (list.Count, list.Search("tout neuf")[0].Name));
        // Illisible, elle ne remplace rien.
        Assert.Throws<InvalidDataException>(() => list.Use([Line("X", "inventé")]));
        Assert.Equal(count + 1, list.Count);
        list.Use(null);
        Assert.Equal(count, list.Count);
    }

    [Theory]
    [InlineData("26.150.0", false, true)]
    [InlineData("26.149.0", false, false)]
    [InlineData("26.20.0", false, false)]
    [InlineData("26.20.0", true, true)]
    [InlineData("bizarre", false, false)]
    public void La_plus_recente_sert_sauf_retour_en_arriere(string version, bool pinned, bool serves) =>
        Assert.Equal(serves, CompatibleFile.Serves(version, pinned));
}

/// <summary>Le téléchargement et la lecture de la bibliothèque, avec une petite bibliothèque écrite ici.</summary>
public sealed class ZigbeeLibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("kiwibi-essai-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string path, string text)
    {
        path = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void WriteLibrary(string thermometer)
    {
        Write("zigbee-herdsman-converters/package.json", """{ "main": "dist/index.js" }""");
        Write("zigbee-herdsman-converters/dist/index.js", """
            const fs = require('node:fs'); const { thing } = require('inconnu'); fs.readFileSync('/etc/passwd'); thing.go();
            const semver = require('semver'); const EventEmitter = require('events'); new EventEmitter();
            exports.prepareDefinition = (d) => ({ ...d, description: d.description + (semver.ok ? '' : '?') });
            """);
        Write("semver/package.json", """{ "main": "index.js" }""");
        Write("semver/index.js", "module.exports = { ok: Buffer.from('6f6b', 'hex').length === 2 };");
        Write("zigbee-herdsman-converters/dist/devices/index.js", "throw new Error('jamais lu');");
        Write("zigbee-herdsman-converters/dist/devices/one.js", thermometer);
    }

    private const string Good = """
        const temperature = { type: 'numeric', name: 'temperature', property: 'temperature', access: 1, unit: '°C' };
        exports.definitions = [
          { vendor: 'Marque', model: 'T1', description: 'A  thermometer', exposes: (device) => device.isDummyDevice ? [temperature] : [],
            whiteLabel: [{ vendor: 'Autre', model: 'T1-B' }] },
          { vendor: 'Marque', model: 'Casse', description: 'x', exposes: () => { throw new Error('cassé'); } },
        ];
        """;

    [Fact]
    public void Une_bibliotheque_JavaScript_se_lit_sans_Node_ni_acces_au_disque()
    {
        WriteLibrary(Good);
        Assert.Equal(["Autre\tT1-B\tA thermometer\t\ttemperature", "Marque\tT1\tA thermometer\t\ttemperature"], ZigbeeReader.Read(_folder));
    }

    [Theory]
    [InlineData("System.IO.File.ReadAllText('x');")]
    [InlineData("require('../../../../../dehors');")]
    [InlineData("while (true) { const a = []; a.length = 0; throw new Error('panne'); }")]
    public void Ce_qu_elle_n_a_pas_le_droit_de_faire_arrete_la_lecture(string code)
    {
        WriteLibrary(code);
        var target = Path.Combine(_folder, "liste.tsv");
        Assert.Equal(1, ZigbeeReader.Run(_folder, target));
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData("^7.8.6", "7.9.1")]
    [InlineData("^0.3.4", "0.3.9")]
    [InlineData("7.8.0", "7.8.0")]
    [InlineData("^9.0.0", null)]
    public void La_version_choisie_est_celle_que_prendrait_npm(string range, string? expected) =>
        Assert.Equal(expected, ZigbeeLibrary.Highest(range, ["0.3.2", "0.3.9", "0.4.0", "7.8.0", "7.9.1", "7.10.0-beta.1", "8.0.0"]));

    [Fact]
    public async Task Un_paquet_s_ouvre_dans_son_dossier_et_jamais_ailleurs()
    {
        static async Task<MemoryStream> PackAsync(params string[] names)
        {
            var packed = new MemoryStream();
            await using (var zip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            await using (var tar = new TarWriter(zip))
                foreach (var name in names)
                    await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("1")) });
            packed.Position = 0;
            return packed;
        }

        var inside = Path.Combine(_folder, "dedans");
        await ZigbeeLibrary.UnpackAsync(await PackAsync("package/dist/a.js", "package/README.md"), inside, default);
        Assert.Equal(["a.js"], Directory.GetFiles(inside, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
        await Assert.ThrowsAsync<UnreadableLibraryException>(async () => await ZigbeeLibrary.UnpackAsync(await PackAsync("package/../../dehors.js"), inside, default));
        Assert.False(File.Exists(Path.Combine(_folder, "dehors.js")));
    }
}

/// <summary>De la recherche à la mise en service, dans l'administration.</summary>
[Collection(nameof(AdminCollection))]
public sealed class CompatibleReleaseTests(AdminFixture admin) : IAsyncLifetime
{
    private static readonly string[] BuiltIn = CompatibleFile.BuiltIn();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    public Task InitializeAsync() => CleanAsync();
    public Task DisposeAsync() => CleanAsync();

    private async Task CleanAsync()
    {
        admin.Zigbee.Failure = null;
        await using var scope = admin.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await db.CompatibleReleases.ExecuteDeleteAsync();
        await db.CompatibleChecks.ExecuteDeleteAsync();
    }

    private CompatibleWatcher Watcher => admin.Services.GetRequiredService<CompatibleWatcher>();
    private static Task<CompatibleListsView?> ViewAsync(HttpClient http) => http.GetFromJsonAsync<CompatibleListsView>("/api/compatible", Json);

    private async Task<(HttpClient Client, string Email)> SuperAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        return (http, email);
    }

    private async Task FindAsync(string version, string[] lines)
    {
        (admin.Zigbee.Version, admin.Zigbee.Lines) = (version, lines);
        await Watcher.CheckAsync(default);
    }

    [Fact]
    public async Task Une_nouvelle_liste_se_relit_se_met_en_service_et_se_defait()
    {
        var (http, _) = await SuperAsync();
        var before = (await ViewAsync(http))!;
        Assert.Equal((null, CompatibleFile.BuiltInVersion, BuiltIn.Length, null), (before.InService.Id, before.InService.Version, before.InService.Count, before.LastCheck));

        // Un de moins, un de plus.
        await FindAsync("99.1.0", [.. BuiltIn[1..], "Marque\tNeuf\tThermometer\t\ttemperature"]);
        var view = (await ViewAsync(http))!;
        Assert.Null(view.InService.Id);
        Assert.Equal((1, 1), (view.Ready!.Changes[ChangeSort.Gone], view.Ready.Changes[ChangeSort.Added]));
        Assert.Equal(CheckOutcome.Fine, view.LastCheck!.Outcome);
        Assert.Equal(1, TimeZoneInfo.ConvertTimeBySystemTimeZoneId(view.NextCheckAt!.Value, "Europe/Paris").Day);
        var added = Assert.Single((await http.GetFromJsonAsync<Kiwibi.Application.Page<ChangeView>>("/api/compatible/changes?sort=added&search=neuf", Json))!.Items);
        Assert.Equal(("Marque Neuf", true, "Température"), (added.Name, added.Works, Assert.Single(added.Gained)));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/compatible/changes?sort=zzz")).StatusCode);

        (await http.PostAsJsonAsync("/api/compatible/serve", new { id = view.Ready.Id })).EnsureSuccessStatusCode();
        view = (await ViewAsync(http))!;
        Assert.Equal(("99.1.0", BuiltIn.Length + 1), (view.InService.Version, view.InService.Count));
        Assert.Null(view.Ready);
        Assert.Null(Assert.Single(view.Before).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/compatible/serve", new { id = view.InService.Id })).StatusCode);

        // Retour à celle livrée avec Kiwibi, puis de nouveau à l'autre.
        var served = view.InService.Id;
        (await http.PostAsJsonAsync("/api/compatible/serve", new { id = (Guid?)null })).EnsureSuccessStatusCode();
        view = (await ViewAsync(http))!;
        Assert.Null(view.InService.Id);
        Assert.Equal(served, Assert.Single(view.Before).Id);
        (await http.PostAsJsonAsync("/api/compatible/serve", new { id = served })).EnsureSuccessStatusCode();
        Assert.Equal(served, (await ViewAsync(http))!.InService.Id);

        var journal = await http.GetStringAsync("/api/journal");
        Assert.Contains("compatible-found", journal);
        Assert.Contains("compatible-served", journal);
        Assert.Contains("compatible-restored", journal);
    }

    [Fact]
    public async Task Une_liste_ecartee_ne_revient_pas_mais_la_suivante_si()
    {
        var (http, _) = await SuperAsync();
        string[] lines = [.. BuiltIn, "Marque\tNeuf\tThermometer\t\ttemperature"];
        await FindAsync("99.1.0", lines);
        var ready = (await ViewAsync(http))!.Ready!;
        (await http.PostAsync($"/api/compatible/{ready.Id}/ignore", null)).EnsureSuccessStatusCode();
        var read = admin.Zigbee.Read;
        await FindAsync("99.1.0", lines);
        Assert.Null((await ViewAsync(http))!.Ready);
        Assert.Equal(read, admin.Zigbee.Read);
        await FindAsync("99.2.0", lines);
        // Une plus récente encore prend sa place : une seule à relire.
        await FindAsync("99.3.0", lines);
        Assert.Equal("99.3.0", (await ViewAsync(http))!.Ready!.Version);
    }

    [Fact]
    public async Task Une_liste_douteuse_ou_une_source_muette_ne_change_rien_et_le_dit()
    {
        var (http, _) = await SuperAsync();
        await FindAsync("99.1.0", BuiltIn[..1000]);
        var view = (await ViewAsync(http))!;
        Assert.Equal((CheckOutcome.Shrunk, null, null), (view.LastCheck!.Outcome, view.Ready, view.InService.Id));
        Assert.Contains((BuiltIn.Length - 1000).ToString(), view.LastCheck.Message);

        admin.Zigbee.Failure = new HttpRequestException("muet");
        await Watcher.CheckAsync(default);
        view = (await ViewAsync(http))!;
        Assert.Equal(CheckOutcome.Unreachable, view.LastCheck!.Outcome);
        // Réessayée le lendemain, pas dans un mois.
        Assert.Equal(TimeSpan.FromDays(1), view.NextCheckAt - view.LastCheck.At);
    }

    [Fact]
    public async Task On_peut_chercher_tout_de_suite_et_seul_un_super_administrateur_le_peut()
    {
        var (http, email) = await SuperAsync();
        (admin.Zigbee.Version, admin.Zigbee.Lines) = ("99.5.0", [.. BuiltIn, "Marque\tNeuf\tThermometer\t\ttemperature"]);
        (await http.PostAsync("/api/compatible/check", null)).EnsureSuccessStatusCode();
        var until = DateTime.UtcNow.AddSeconds(15);
        while ((await ViewAsync(http))!.Ready is null) { Assert.True(DateTime.UtcNow < until, "Recherche jamais finie."); await Task.Delay(100); }

        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/compatible")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsync("/api/compatible/check", null)).StatusCode);
    }
}

/// <summary>Kiwibi prend la liste mise en service, sans redémarrer.</summary>
[Collection(nameof(CloudCollection))]
public sealed class CompatibleListenerTests(CloudFixture cloud)
{
    [Fact]
    public async Task Une_liste_mise_en_service_sert_aussitot_puis_se_retire()
    {
        var user = await cloud.NewUserAsync();
        async Task UntilAsync(int total)
        {
            var until = DateTime.UtcNow.AddSeconds(15);
            while ((await user.GetFromJsonAsync<JsonElement>("/api/compatible?q=marqueneuve")).GetProperty("total").GetInt32() != total)
            {
                Assert.True(DateTime.UtcNow < until, "Liste jamais reprise.");
                await Task.Delay(100);
            }
        }
        Task SignalAsync() => cloud.QueryAsync(async db =>
        {
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Compatible, [""], CancellationToken.None);
            return 0;
        });

        await UntilAsync(0);
        await cloud.QueryAsync(async db =>
        {
            db.CompatibleReleases.Add(new CompatibleRelease
            {
                Id = Guid.NewGuid(), Version = "99.1.0", Count = 1, State = ReleaseState.Current, FoundAt = DateTimeOffset.UtcNow,
                Content = CompatibleFile.Pack([.. CompatibleFile.BuiltIn(), "MarqueNeuve\tT1\tThermometer\t\ttemperature"]),
            });
            return await db.SaveChangesAsync();
        });
        try
        {
            await SignalAsync();
            await UntilAsync(1);
        }
        finally
        {
            await cloud.QueryAsync(db => db.CompatibleReleases.ExecuteDeleteAsync());
            await SignalAsync();
        }
        await UntilAsync(0);
    }
}
