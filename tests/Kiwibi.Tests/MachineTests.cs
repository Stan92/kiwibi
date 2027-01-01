using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Infrastructure.Machines;
using Kiwibi.Application.Machines;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Sensors;
using Kiwibi.Gateway.Link;
using Kiwibi.Gateway.Machines;
using Kiwibi.Simulator;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiwibi.Tests;

/// <summary>De la machine à l'écran : une fausse machine du réseau local, un vrai boîtier, et le serveur.</summary>
[Collection(nameof(CloudCollection))]
public class MachineTests(CloudFixture cloud)
{
    /// <summary>Un boîtier relié par son vrai code de connexion, arrêté avec l'essai.</summary>
    private sealed class Box(string code, string file, params MachineLineReader[] lines) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly DeviceLink _link = new(ConnectionCode.Parse(code)!, MachineService.Contract, "1.3.0", NullLogger.Instance) { Skills = [MachineTalk.Read] };
        private Task _running = Task.CompletedTask;

        public Box Start()
        {
            _running = new MachineBox(_link, lines, file, "1.3.0", NullLoggerFactory.Instance).RunAsync(_stop.Token);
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
