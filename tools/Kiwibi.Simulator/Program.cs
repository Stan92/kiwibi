using Kiwibi.Core;
using Kiwibi.Simulator;

// Joue une carte qui mesure la température et l'humidité, et qui exécute les ordres reçus.
var options = new Dictionary<string, string>();
for (var i = 0; i + 1 < args.Length; i += 2) options[args[i]] = args[i + 1];

// Ménage d'une racine d'essai (parcours Playwright) : le mot de passe du serveur arrive par l'environnement.
if (options.TryGetValue("--clear", out var testRoot))
{
    var removed = await TestRoot.ClearAsync(options.GetValueOrDefault("--host", "127.0.0.1"), int.Parse(options.GetValueOrDefault("--port", "1885")),
        "kiwibi-cloud", Environment.GetEnvironmentVariable("Kiwibi__Mqtt__Password") ?? "", testRoot);
    Console.WriteLine($"{testRoot} : {removed} accès d'essai retirés");
    return 0;
}
// De même pour la base des parcours : ce que surveillent les comptes des séries précédentes est mis au repos.
if (options.TryGetValue("--rest", out var testDatabase))
{
    var rested = await TestDatabase.RestAsync(options.GetValueOrDefault("--host", "127.0.0.1"), int.Parse(options.GetValueOrDefault("--port", "5430")),
        "kiwibi", Environment.GetEnvironmentVariable("Kiwibi__DatabasePassword") ?? "", testDatabase);
    Console.WriteLine($"{testDatabase} : {rested} règles, scénarios et programmations d'essai mis au repos");
    return 0;
}
if (options.TryGetValue("--certificate", out var folder))
{
    ZigbeeHome.WriteCertificate(folder);
    return 0;
}
if (options.TryGetValue("--zigbee", out var zigbee))
{
    using var end = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; end.Cancel(); };
    await ZigbeeHome.RunAsync(zigbee, options.GetValueOrDefault("--key", ""), int.Parse(options.GetValueOrDefault("--port", "8884")),
        File.ReadAllText(options["--list"]), text => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}"), end.Token);
    return 0;
}
if (options.TryGetValue("--modbus", out var modbus))
{
    using var end = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; end.Cancel(); };
    await using var machine = new ModbusMachine(int.Parse(modbus));
    await machine.LiveAsync(text => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}"), end.Token);
    return 0;
}
if (options.TryGetValue("--plug", out var plug))
{
    using var end = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; end.Cancel(); };
    await ShellyPlug.RunAsync(plug, options.GetValueOrDefault("--key", ""), int.Parse(options.GetValueOrDefault("--port", "8884")),
        text => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}"), end.Token);
    return 0;
}
// --lorawan NOM --key MOT_DE_PASSE --url http://127.0.0.1:8885 [--server chirpstack|actility|things] [--interval 10]
if (options.TryGetValue("--lorawan", out var lorawan))
{
    using var end = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; end.Cancel(); };
    await LorawanServer.RunAsync(lorawan, options.GetValueOrDefault("--key", ""), new Uri(options.GetValueOrDefault("--url", "http://127.0.0.1:8885")),
        options.GetValueOrDefault("--server", "chirpstack"), TimeSpan.FromSeconds(Math.Max(1, int.Parse(options.GetValueOrDefault("--interval", "10")))),
        text => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}"), end.Token);
    return 0;
}
if (!options.TryGetValue("--device", out var id) || !options.TryGetValue("--key", out var key)
    || key.Length != DeviceKey.Length)
{
    Console.WriteLine("""
        Utilisation : dotnet run --project tools/Kiwibi.Simulator -- --device <identifiant> --key <clé>

        L'identifiant et la clé sont donnés par la page à la création d'un appareil.
        Options : --host localhost   --port 1885   --interval 5 (secondes entre deux mesures)
                  --root kiwibi (premier mot des adresses MQTT)
                  --contract lampe.json (la carte se décrit elle-même : voir contrat-exemple.json ;
                                         contrat-ampoules.json : une passerelle et deux ampoules)
                  --person oui (la photo demandée arrive comme une personne détectée)
                  --live oui (elle dit savoir donner le direct ; aucune vidéo ne part)

        Un Zigbee2MQTT : --zigbee <nom d'utilisateur> --key <mot de passe> --port 8884 --list liste.json
        Un certificat d'essai pour Kiwibi.Intake : --certificate <dossier>
        Ménage d'une racine d'essai : --clear kiwibi-e2e (mot de passe du serveur dans Kiwibi__Mqtt__Password)
        Ménage d'une base d'essai : --rest kiwibi_e2e (mot de passe de la base dans Kiwibi__DatabasePassword)
        """);
    return 1;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

var interval = TimeSpan.FromSeconds(Math.Max(1, int.Parse(options.GetValueOrDefault("--interval", "5"))));
await using var device = new SimulatedDevice(
    id, key, options.GetValueOrDefault("--host", "127.0.0.1"), int.Parse(options.GetValueOrDefault("--port", "1885")),
    options.GetValueOrDefault("--root", "kiwibi"))
{
    Log = text => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}"),
    Contract = options.TryGetValue("--contract", out var file) ? File.ReadAllText(file) : null,
    SeesPerson = options.ContainsKey("--person"),
    Common = options.ContainsKey("--live") ? [Kiwibi.Core.Cameras.LiveVideo.Start] : [],
    // Des valeurs d'exemple, celles d'une carte des portes.
    Hardware = new("ESP32-C6", "0.2", 1, 8, "v6.1.1", new DateOnly(2026, 12, 28)),
    Sensor = ("SONOFF", "SNZB-04P"),
};
// Les mesures qu'elle décrit elle-même, envoyées avec les autres. Un signal radio (dBm) est négatif.
(string Code, bool Radio)[] described = device.Contract is null ? [] : [.. System.Text.Json.JsonDocument.Parse(device.Contract).RootElement
    .GetProperty("measures").EnumerateArray().Where(m => m.ValueKind == System.Text.Json.JsonValueKind.Object)
    .Select(m => (m.GetProperty("code").GetString()!, m.TryGetProperty("unit", out var unit) && unit.GetString() == "dBm"))];

var (temperature, humidity) = (21.0, 48.0);
var lastAttempt = DateTimeOffset.MinValue;
var wasConnected = false;
try
{
    while (true)
    {
        // Le délai laisse à la carte le temps de finir un redémarrage demandé par un ordre.
        if (!device.IsConnected && DateTimeOffset.UtcNow - lastAttempt > TimeSpan.FromSeconds(10))
        {
            lastAttempt = DateTimeOffset.UtcNow;
            try
            {
                await device.ConnectAsync(stop.Token);
                device.Log(wasConnected ? "de nouveau en ligne" : "en ligne");
                wasConnected = true;
            }
            catch (Exception e) when (!stop.IsCancellationRequested) { device.Log($"connexion impossible : {e.Message}"); }
        }
        else if (device.IsConnected) lastAttempt = DateTimeOffset.UtcNow;

        // Des valeurs qui varient doucement et reviennent vers la normale.
        temperature += (21 - temperature) * 0.05 + (Random.Shared.NextDouble() - 0.5) * 0.4;
        humidity += (48 - humidity) * 0.05 + (Random.Shared.NextDouble() - 0.5) * 1.5;
        try
        {
            await device.ResendAsync(TimeSpan.FromSeconds(10), stop.Token);
            var values = new Dictionary<string, double> { ["temperature"] = Math.Round(temperature, 1), ["humidity"] = Math.Round(humidity, 0) };
            foreach (var (code, radio) in described) values[code] = radio ? -45 - Random.Shared.Next(30) : 400 + Random.Shared.Next(40);
            await device.MeasureAsync(values, stop.Token);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { device.Log($"envoi remis à plus tard : {e.Message}"); }
        if (device.WaitingCount > 1) device.Log($"{device.WaitingCount} mesures en attente d'accusé");
        await Task.Delay(interval, stop.Token);
    }
}
catch (OperationCanceledException) { }
return 0;
