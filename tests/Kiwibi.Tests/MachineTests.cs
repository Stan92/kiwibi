using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Machines;
using Kiwibi.Application.Machines;
using Kiwibi.Application.Places;
using Kiwibi.Application.Readings;
using Kiwibi.Application.Schedules;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Sensors;
using Kiwibi.Gateway.Link;
using Kiwibi.Gateway.Machines;
using Kiwibi.Simulator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Kiwibi.Tests;

/// <summary>De la machine à l'écran : une fausse machine du réseau local, un vrai boîtier, et le serveur.</summary>
[Collection(nameof(CloudCollection))]
public class MachineTests(CloudFixture cloud, ITestOutputHelper output)
{
    /// <summary>Un boîtier relié par son vrai code de connexion, arrêté avec l'essai.</summary>
    private sealed class Box(string code, string file, params MachineLineReader[] lines) : IAsyncDisposable
    {
        public bool Writes { get; init; }
        private readonly CancellationTokenSource _stop = new();
        private readonly DeviceLink _link = new(ConnectionCode.Parse(code)!, MachineService.Contract, "1.3.0", NullLogger.Instance) { Skills = [MachineTalk.Read] };
        private Task _running = Task.CompletedTask;

        public Box Start()
        {
            _running = new MachineBox(_link, lines, file, "1.3.0", Writes, NullLoggerFactory.Instance).RunAsync(_stop.Token);
            return this;
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _running;
            await _link.DisposeAsync();
            _stop.Dispose();
        }
    }

    private static ValueRule Measure(string path, string measure, string unit, double factor) => new("", path, ValueUse.Measure, measure, Unit: unit, Factor: factor);

    private static readonly JsonSerializerOptions Words = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    private static async Task DoneAsync(Task<HttpResponseMessage> sending)
    {
        var answer = await sending;
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var answer = await sending;
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
        return (await answer.Content.ReadFromJsonAsync<T>(Words))!;
    }

    [Fact]
    public async Task Une_machine_est_trouvee_decrite_lue_puis_oubliee()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)));
        async Task<DeviceKeyView> CardAsync(string name) => await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place.Id, null)));
        var (first, second) = (await CardAsync("Boîtier"), await CardAsync("Boîtier de secours"));
        var folder = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}");
        await using var machine = new ModbusMachine();
        var host = $"127.0.0.1:{machine.Port}";
        try
        {
            string File(string name) => Path.Combine(folder, name, "machines.json");
            var box = new Box(first.Connection!, File("un"), new MachineLineReader(new NetworkWire(host))).Start();
            await using var spare = new Box(second.Connection!, File("deux"), new MachineLineReader(new NetworkWire(host))).Start();
            await CloudFixture.UntilAsync(async () => (await ReadAsync<List<MachineBoxView>>(user.GetAsync("/api/machines/boxes"))).Count(b => b.Online && b.Lines.Count == 1) == 2, "les boîtiers");

            // Chercher son adresse, explorer, puis lire d'après la notice.
            var way = new MachineWay(first.DeviceId, host, 1, 9600, "N", 1);
            Assert.Equal([1], (await ReadAsync<FoundMachinesView>(user.PostAsJsonAsync("/api/machines/find", new { way }))).Units.Select(u => (int)u));
            var cells = await ReadAsync<MachineCellsView>(user.PostAsJsonAsync("/api/machines/cells", new { way, cells = new[] { "input:0", "input:1", "input:2", "holding:257", "holding:5" } }));
            Assert.Equal([1, 2, 257], cells.Cells.Select(c => c.Address));
            Assert.Equal("temperature", cells.Cells[0].Measure);
            Assert.True((await ReadAsync<MachineCellsView>(user.PostAsJsonAsync("/api/machines/cells", new { way = way with { Unit = 9 }, cells = new[] { "input:1" } }))).Silent);
            var guesses = await ReadAsync<MachineGuessesView>(user.PostAsJsonAsync("/api/machines/guess", new { way, number = "30002", measure = "temperature", unit = "°C" }));
            Assert.Contains(guesses.Guesses, g => g is { Spot: "input:1:int16", Value: 21.3, Likely: true });

            ValueRule[] rules = [Measure("input:1:int16", "temperature", "°C", 0.1), Measure("input:2:uint16", "humidity", "%", 0.1)];
            var trials = await ReadAsync<MachineTrialsView>(user.PostAsJsonAsync("/api/machines/try", new { way, values = rules.Append(Measure("input:90:int16", "pressure", "hPa", 1)) }));
            Assert.Null(trials.Problem);
            Assert.Equal([21.3, 48.1, null], trials.Values.Select(v => v.Item?.Value));

            // Enregistrée, elle devient un appareil comme un autre, en ligne avec ses mesures.
            var sheet = new MachineSheet(host, 1, 9600, "N", 1, 5, new(null, rules));
            var id = (await ReadAsync<MachineCreatedView>(user.PostAsJsonAsync("/api/machines", new MachineRequest(first.DeviceId, "Chambre froide", place.Id, sheet)))).Id;
            Task<DeviceView> DeviceAsync() => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));
            async Task<double?> ValueAsync(string code) => (await DeviceAsync()).Latest.FirstOrDefault(l => l.Metric == code)?.Value;
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: true, Machine: true } && await ValueAsync("temperature") == 21.3, "les mesures de la machine");
            Assert.Equal(48.1, await ValueAsync("humidity"));
            Assert.Equal(20_160 * 5, (await ReadAsync<GapsView>(user.GetAsync($"/api/devices/{id}/gaps?metric=temperature&hours=24"))).KeptSeconds);

            // Le boîtier redémarre : il la reprend d'après son fichier.
            await box.DisposeAsync();
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: false }, "la machine hors ligne avec son boîtier");
            machine.Cells[(4, 1)] = 250;
            box = new Box(first.Connection!, File("un"), new MachineLineReader(new NetworkWire(host))).Start();
            await CloudFixture.UntilAsync(async () => await ValueAsync("temperature") == 25, "la machine après un redémarrage");

            // Muette : hors ligne, alors que son boîtier est là.
            machine.Silent = true;
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: false }, "la machine muette", 60);
            Assert.True((await ReadAsync<MachineView>(user.GetAsync($"/api/machines/{id}"))).BoxOnline);
            machine.Silent = false;
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: true }, "la machine de retour", 60);

            // Un état de plus, puis un autre boîtier : son historique reste.
            machine.Cells[(2, 0)] = 1;
            await DoneAsync(user.PutAsJsonAsync($"/api/machines/{id}", sheet with
            {
                Rule = new(null, [.. rules, new ValueRule("", "discrete:0:bit", ValueUse.Opening, On: "1", Off: "0")]),
            }));
            await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements.Any(e => e.State?.Count > 0), "la porte ouverte");
            await DoneAsync(user.PostAsJsonAsync($"/api/machines/{id}/move", new MachineMoveRequest(second.DeviceId, host)));
            machine.Cells[(4, 1)] = 199;
            await CloudFixture.UntilAsync(async () => await ValueAsync("temperature") == 19.9, "la machine lue par l'autre boîtier");
            Assert.Equal("Boîtier de secours", (await ReadAsync<MachineView>(user.GetAsync($"/api/machines/{id}"))).BoxName);

            // Sa clé ne se donne à personne, et un autre compte n'en voit rien.
            Assert.False((await user.PostAsync($"/api/devices/{id}/key", null)).IsSuccessStatusCode);
            var stranger = await cloud.NewUserAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/machines/{id}")).StatusCode);
            Assert.False((await stranger.PostAsJsonAsync("/api/machines/cells", new { way, cells = new[] { "input:1" } })).IsSuccessStatusCode);

            // « Mes données » emporte sa description.
            var export = await user.PostAsJsonAsync("/api/me/export", new ConfirmRequest(CloudFixture.Password));
            using (var zip = new ZipArchive(new MemoryStream(await export.Content.ReadAsByteArrayAsync())))
            using (var machines = new StreamReader(zip.GetEntry("machines-modbus.json")!.Open()))
            {
                var text = await machines.ReadToEndAsync();
                Assert.Contains(id, text);
                Assert.Contains("input:1:int16", text);
            }

            // Effacée pour de bon, son boîtier l'oublie.
            (await user.DeleteAsync($"/api/devices/{id}")).EnsureSuccessStatusCode();
            await DoneAsync(user.PostAsJsonAsync($"/api/trash/device/{id}/erase", new ConfirmRequest(CloudFixture.Password)));
            await CloudFixture.UntilAsync(() => Task.FromResult(!System.IO.File.ReadAllText(File("deux")).Contains(id)), "la machine oubliée par son boîtier");
            await box.DisposeAsync();
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Un_boitier_qui_ne_prend_pas_la_machine_la_laisse_au_sien(bool silent)
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)));
        async Task<DeviceKeyView> CardAsync(string name) => await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place.Id, null)));
        var (first, second) = (await CardAsync("Boîtier"), await CardAsync("Boîtier têtu"));
        var folder = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}");
        await using var machine = new ModbusMachine();
        var host = $"127.0.0.1:{machine.Port}";
        var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var stop = new CancellationTokenSource();
        var stubborn = new DeviceLink(ConnectionCode.Parse(second.Connection!)!, MachineService.Contract, "1.3.0", NullLogger.Instance)
        {
            Skills = [MachineTalk.Read],
            Present = true,
            State = () => new Dictionary<string, string> { [MachineTalk.Lines] = MachineTalk.Write([new NetworkWire(host).Line]) },
            Answer = async question =>
            {
                asked.Enqueue(question.Type);
                if (silent && question.Type == MachineTalk.Keep) await Task.Delay(Timeout.Infinite, stop.Token);
                return new(question.Type != MachineTalk.Keep, null);
            },
        };
        var running = stubborn.RunAsync(stop.Token);
        var box = new Box(first.Connection!, Path.Combine(folder, "machines.json"), new MachineLineReader(new NetworkWire(host))).Start();
        try
        {
            await CloudFixture.UntilAsync(async () => (await ReadAsync<List<MachineBoxView>>(user.GetAsync("/api/machines/boxes"))).Count(b => b.Online && b.Lines.Count == 1) == 2, "les boîtiers");
            var sheet = new MachineSheet(host, 1, 9600, "N", 1, 5, new(null, [Measure("input:1:int16", "temperature", "°C", 0.1)]));
            var id = (await ReadAsync<MachineCreatedView>(user.PostAsJsonAsync("/api/machines", new MachineRequest(first.DeviceId, "Chambre froide", place.Id, sheet)))).Id;
            async Task<double?> ValueAsync() => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Latest.FirstOrDefault(l => l.Metric == "temperature")?.Value;
            await CloudFixture.UntilAsync(async () => await ValueAsync() == 21.3, "les mesures de la machine");

            Assert.Equal(HttpStatusCode.Conflict, (await user.PostAsJsonAsync($"/api/machines/{id}/move", new MachineMoveRequest(second.DeviceId, host))).StatusCode);

            // Rien n'a bougé : le premier la lit toujours, et l'autre est prié de l'oublier.
            Assert.Equal("Boîtier", (await ReadAsync<MachineView>(user.GetAsync($"/api/machines/{id}"))).BoxName);
            machine.Cells[(4, 1)] = 199;
            await CloudFixture.UntilAsync(async () => await ValueAsync() == 19.9, "la machine toujours lue par son boîtier");
            Assert.Equal([MachineTalk.Keep, MachineTalk.Forget], asked);
        }
        finally
        {
            await stop.CancelAsync();
            await running;
            await stubborn.DisposeAsync();
            await box.DisposeAsync();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Une_machine_ne_se_commande_qu_avec_les_trois_accords()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)));
        var card = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Boîtier", place.Id, null)));
        var folder = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}");
        await using var machine = new ModbusMachine();
        machine.Cells[(3, 10)] = 40;
        var host = $"127.0.0.1:{machine.Port}";
        Box Open(bool writes) => new Box(card.Connection!, Path.Combine(folder, "machines.json"), new MachineLineReader(new NetworkWire(host))) { Writes = writes }.Start();
        var box = Open(false);
        try
        {
            async Task<bool> WritesAsync(bool wanted) => (await ReadAsync<List<MachineBoxView>>(user.GetAsync("/api/machines/boxes"))).Any(b => b.Online && b.Lines.Count == 1 && b.Writes == wanted);
            await CloudFixture.UntilAsync(() => WritesAsync(false), "le boîtier");
            var sheet = new MachineSheet(host, 1, 9600, "N", 1, 5, new(null, [Measure("input:1:int16", "temperature", "°C", 0.1)]),
                [new("coil:0:bit", "Pompe", ControlKind.Switch), new("holding:10:int16", "Température voulue", ControlKind.Number, "°C", 0.1, 0, 2, 8, Automated: true)], Commanded: true);
            var id = (await ReadAsync<MachineCreatedView>(user.PostAsJsonAsync("/api/machines", new MachineRequest(card.DeviceId, "Chambre froide", place.Id, sheet)))).Id;
            Task<DeviceView> DeviceAsync() => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));
            Task<MachineView> MachineAsync() => ReadAsync<MachineView>(user.GetAsync($"/api/machines/{id}"));
            Task<HttpResponseMessage> AllowAsync(bool allowed, string? password = CloudFixture.Password) =>
                user.PutAsJsonAsync($"/api/machines/{id}/controls", new MachineControlsRequest(allowed, password));
            Task<HttpResponseMessage> OrderAsync(string type, string value) =>
                user.PostAsJsonAsync($"/api/devices/{id}/commands", new { type, data = new Dictionary<string, string> { ["value"] = value } });
            async Task<DeviceCommandView> LastAsync() => (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{id}/commands"))).Items[0];
            async Task EndsAsync(string type, string value, CommandStatus status)
            {
                await DoneAsync(OrderAsync(type, value));
                await CloudFixture.UntilAsync(async () => (await LastAsync()).Status == status, $"{type} {value} : {status}");
            }
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: true, ContractAt: not null }, "la machine");

            // L'écran ne peut pas se donner l'accord, ni le demander à un boîtier qui ne fait que lire.
            Assert.False((await MachineAsync()).Sheet.Commanded);
            Assert.Equal(HttpStatusCode.Conflict, (await AllowAsync(true)).StatusCode);
            await box.DisposeAsync();
            box = Open(true);
            await CloudFixture.UntilAsync(() => WritesAsync(true), "le boîtier qui écrit");
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: true }, "la machine de retour");
            Assert.False((await AllowAsync(true, "pas le bon")).IsSuccessStatusCode);
            await DoneAsync(AllowAsync(true));
            await DoneAsync(user.PutAsJsonAsync($"/api/machines/{id}", sheet with { Commanded = false }));
            Assert.True((await MachineAsync()).Sheet.Commanded);
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { State.Count: 2, Capabilities.Length: 2 }, "ses commandes et leur valeur");
            Assert.Equal(("off", "4"), ((await DeviceAsync()).State["set_pompe"], (await DeviceAsync()).State["set_temperature_voulue"]));

            // « Fait » quand la machine a gardé la valeur ; déjà réglée, elle n'est pas réécrite.
            await EndsAsync("set_temperature_voulue", "4.5", CommandStatus.Done);
            Assert.Equal(45, machine.Cells[(3, 10)]);
            await EndsAsync("set_pompe", "on", CommandStatus.Done);
            Assert.Equal(1, machine.Cells[(1, 0)]);
            var written = machine.Written.Count;
            await EndsAsync("set_pompe", "on", CommandStatus.Done);
            Assert.Equal(written, machine.Written.Count);
            await CloudFixture.UntilAsync(async () => (await DeviceAsync()).State["set_pompe"] == "on", "la pompe en marche à l'écran");

            // Hors limites : arrêtée avant le boîtier. Têtue : ce n'est pas « fait ».
            Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync("set_temperature_voulue", "20")).StatusCode);
            machine.Stubborn = true;
            await EndsAsync("set_temperature_voulue", "6", CommandStatus.Failed);
            machine.Stubborn = false;

            // Un automatisme n'a droit qu'à ce qui est coché.
            Task<HttpResponseMessage> PlanAsync(string type, string value) => user.PostAsJsonAsync($"/api/devices/{id}/schedules",
                new { type, data = new Dictionary<string, string> { ["value"] = value }, days = "1", time = "08:00", timeZone = "Europe/Paris" });
            Assert.Contains("pas permise aux automatismes", await (await PlanAsync("set_pompe", "off")).Content.ReadAsStringAsync());
            await DoneAsync(PlanAsync("set_temperature_voulue", "5"));
            // Et une fois par minute au plus : sa mémoire s'use. Deux semaines passent ici en quelques secondes.
            async Task RunAsync()
            {
                var at = Assert.Single(await ReadAsync<List<ScheduleView>>(user.GetAsync($"/api/devices/{id}/schedules"))).NextAt!.Value;
                await cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(at.AddSeconds(5), CancellationToken.None);
            }
            async Task<int> ScheduledAsync() => (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{id}/commands"))).Items.Count(c => c.Scheduled);
            await RunAsync();
            Assert.Equal(1, await ScheduledAsync());
            await CloudFixture.UntilAsync(() => Task.FromResult(machine.Cells[(3, 10)] == 50), "la programmation");
            await RunAsync();
            Assert.Equal(1, await ScheduledAsync());

            // L'accord retiré, plus rien ne part.
            await DoneAsync(AllowAsync(false, null));
            Assert.False((await OrderAsync("set_pompe", "off")).IsSuccessStatusCode);
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { State.Count: 0, Capabilities.Length: 0 }, "les commandes retirées");
            Assert.Equal(2, (await MachineAsync()).Sheet.Controls!.Length);
        }
        finally
        {
            await box.DisposeAsync();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Les_mesures_d_une_coupure_survivent_a_un_redemarrage()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}");
        var file = Path.Combine(folder, "waiting.json");
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)));
        var card = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Compteur", place.Id, null)));
        var code = ConnectionCode.Parse(card.Connection!)!;
        var at = DateTimeOffset.UtcNow.AddHours(-2);
        async Task LiveAsync(ConnectionCode to, Func<DeviceLink, Task> during)
        {
            using var stop = new CancellationTokenSource();
            await using var link = new DeviceLink(to, MachineService.Contract, "1.4.0", NullLogger.Instance, new KeptSends(20, file)) { Present = true };
            var running = link.RunAsync(stop.Token);
            await during(link);
            await stop.CancelAsync();
            await running;
        }
        try
        {
            // Internet coupé : personne à cette adresse. Le boîtier s'arrête avec sa mesure, et la retrouve.
            await LiveAsync(code with { Port = 1 }, async link => await link.SendAsync(new Dictionary<string, double> { ["temperature"] = 12.5 }, at));
            Assert.Contains("waiting", Assert.Single(Directory.GetFiles(folder)));
            await LiveAsync(code, _ => CloudFixture.UntilAsync(async () =>
                (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{card.DeviceId}"))).Latest.Any(l => l.Value == 12.5), "la mesure gardée"));
            // Arrêté juste avant l'accusé de Kiwibi, il la garde encore, et la renvoie sous le même numéro.
            await CloudFixture.UntilAsync(async () =>
            {
                if (Directory.GetFiles(folder).Length > 0) await LiveAsync(code, _ => Task.Delay(1000));
                return Directory.GetFiles(folder).Length == 0;
            }, "le fichier effacé");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData("20160", 20_160)]
    [InlineData(null, 2_880)]   // une passerelle d'avant la 1.4.0 n'en dit rien
    [InlineData("beaucoup", 2_880)]
    [InlineData("-3", 2_880)]
    public void Un_boitier_plus_ancien_garde_moins_longtemps(string? said, int kept) =>
        Assert.Equal(kept, MachineBoxes.Keeps(said is null ? [] : new Dictionary<string, string> { [MachineTalk.Kept] = said }));

    [Fact]
    public async Task Ce_que_le_boitier_a_jete_est_dit_a_Kiwibi()
    {
        var (user, card) = await CardAsync();
        var sends = new KeptSends(20, null);
        await using var link = new DeviceLink(ConnectionCode.Parse(card.Connection!)!, MachineService.Contract, "1.4.0", NullLogger.Instance, sends) { Present = true };
        for (var i = 0; i < 60; i++) await link.SendAsync(new Dictionary<string, double> { ["temperature"] = i }, DateTimeOffset.UtcNow.AddMinutes(-60 + i));
        using var stop = new CancellationTokenSource();
        var running = link.RunAsync(stop.Token);
        Task<GapsView> GapsAsync() => ReadAsync<GapsView>(user.GetAsync($"/api/devices/{card.DeviceId}/gaps?metric=temperature&hours=24"));
        await CloudFixture.UntilAsync(async () => await GapsAsync() is { Lost: 40, Readings: 20 }, "les envois perdus");
        // Répété à chaque état, le compte ne grossit pas. Sans boîtier, rien n'est dit de ce qu'il garderait.
        await link.AnnounceAsync();
        await link.AnnounceAsync();
        await link.SendAsync(new Dictionary<string, double> { ["temperature"] = 60 }, DateTimeOffset.UtcNow);
        await CloudFixture.UntilAsync(async () => (await GapsAsync()).Readings == 21, "la mesure suivante");
        Assert.Equal((40, null), ((await GapsAsync()).Lost, (await GapsAsync()).KeptSeconds));
        await stop.CancelAsync();
        await running;
    }

    /// <summary>La durée du rattrapage se mesure avec KIWIBI_CATCH_UP=20160, la file pleine d'un boîtier.</summary>
    [Fact]
    public async Task Un_long_rattrapage_ne_gene_pas_le_compte_voisin()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("KIWIBI_CATCH_UP"), out var asked) ? asked : 3000;
        var ((_, box), (_, other)) = (await CardAsync(), await CardAsync());
        var (kept, live) = (new KeptSends(count, null), new KeptSends(20, null));
        await using var late = new DeviceLink(ConnectionCode.Parse(box.Connection!)!, MachineService.Contract, "1.4.0", NullLogger.Instance, kept) { Present = true };
        await using var neighbour = new DeviceLink(ConnectionCode.Parse(other.Connection!)!, MachineService.Contract, "1.4.0", NullLogger.Instance, live) { Present = true };
        using var stop = new CancellationTokenSource();
        var running = neighbour.RunAsync(stop.Token);
        await CloudFixture.UntilAsync(() => Task.FromResult(neighbour.IsConnected), "le voisin");

        var start = DateTimeOffset.UtcNow.AddSeconds(-30 * count);
        for (var i = 0; i < count; i++) await late.SendAsync(new Dictionary<string, double> { ["temperature"] = i % 50, ["humidity"] = 40 }, start.AddSeconds(30 * i));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        running = Task.WhenAll(running, late.RunAsync(stop.Token));
        var (waits, present) = (new List<double>(), 0.0);
        while (kept.Count > 0)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromMinutes(5), $"encore {kept.Count} mesures à rattraper");
            var sent = clock.Elapsed;
            await neighbour.SendAsync(new Dictionary<string, double> { ["temperature"] = 20 }, DateTimeOffset.UtcNow);
            while (live.Count > 0 && clock.Elapsed - sent < TimeSpan.FromSeconds(20)) await Task.Delay(5);
            waits.Add((clock.Elapsed - sent).TotalMilliseconds);
            await Task.Delay(200);
        }
        var took = clock.Elapsed;
        waits.Sort();
        output.WriteLine($"{count} mesures en {took.TotalSeconds:0.0} s ; voisin servi en {waits[waits.Count / 2]:0} ms (médiane), {waits[^1]:0} ms au pire, {waits.Count} envois");
        Assert.True(waits[^1] < 5000, $"le voisin a attendu {waits[^1]:0} ms");
        Assert.Equal(count, await cloud.QueryAsync(db => db.Measurements.IgnoreQueryFilters().CountAsync(m => m.DeviceId == box.DeviceId && m.Metric == "temperature")));
        await stop.CancelAsync();
        await running;
    }

    private async Task<(HttpClient User, DeviceKeyView Card)> CardAsync()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Atelier", null)));
        return (user, await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Compteur", place.Id, null))));
    }

    [Fact]
    public async Task Une_fiche_abimee_ou_introuvable_n_est_jamais_lue()
    {
        var sheet = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Machines", "xy-md02.mbmap.json"));
        var handler = new Served { Content = sheet };
        var library = new ModelLibrary(new HttpClient(handler) { BaseAddress = new Uri("https://models.example/") }, new());
        Assert.True(library.Count > 1700);
        var found = library.Search("xy md02", 5)[0];
        var model = (await library.OpenAsync(found.Id, default))!;
        Assert.Contains(model.Values, v => v.Chosen && v.Rule is { Path: "input:1:int16", Measure: "temperature", Factor: 0.1 });
        Assert.Null(await library.OpenAsync("../secret", default));

        sheet[^10] ^= 1;
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => new ModelLibrary(new HttpClient(handler) { BaseAddress = new Uri("https://models.example/") }, new()).OpenAsync(found.Id, default));
    }

    private sealed class Served : HttpMessageHandler
    {
        public byte[] Content { get; init; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) });
    }
}
