using System.Text.Json;
using Kiwibi.Core.Accounts;
using Kiwibi.Demo;

// « --machines » : de fausses machines Modbus, pour montrer Kiwibi sans matériel (deploy/modbus-demo).
if (args is ["--machines", ..]) return await DemoMachines.RunAsync();

// Fait vivre les cartes de démonstration décrites dans un fichier de réglages (voir demo.example.json), ou, sans
// fichier, celles du compte de démonstration de Kiwibi d'après les variables KIWIBI_DEMO_* (conteneur « demo »).
var file = args.FirstOrDefault() ?? "demo.json";
var settings = File.Exists(file)
    ? JsonSerializer.Deserialize<DemoSettings>(File.ReadAllText(file), DemoProfile.Json) ?? throw new InvalidDataException($"{file} : réglages vides")
    : DemoSettings.FromEnvironment();
if (settings is null)
{
    Console.WriteLine("""
        Utilisation : dotnet run --project tools/Kiwibi.Demo -- demo.json

        Le fichier dit où est Mosquitto et quelles cartes faire vivre, chacune avec son profil (dossier profiles)
        et l'identifiant et la clé donnés par Kiwibi à la création de l'appareil. Modèle : demo.example.json.
        Ce fichier contient des clés : il ne va jamais dans le dépôt.

        Ou, pour le compte de démonstration de Kiwibi : KIWIBI_DEMO_SECRET (le même que Kiwibi:Demo:Secret),
        KIWIBI_DEMO_HOST, KIWIBI_DEMO_PORT, KIWIBI_DEMO_TLS (true / false), KIWIBI_DEMO_ROOT.
        """);
    return 1;
}
var folder = Path.Combine(AppContext.BaseDirectory, "profiles");
void Log(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {text}");

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

var cards = settings.AllCards().Select(c => new DemoCard(c.Profile, DemoProfile.Read(Path.Combine(folder, $"{c.Profile}.json")),
    c.Device, c.Key, settings.Broker, Log)).ToList();
var every = TimeSpan.FromSeconds(Math.Max(5, settings.IntervalSeconds));
try
{
    while (true)
    {
        await Task.WhenAll(cards.Select(c => c.TickAsync(every, Random.Shared, stop.Token)));
        await Task.Delay(every, stop.Token);
    }
}
catch (OperationCanceledException) { }
finally
{
    foreach (var card in cards) await card.DisposeAsync();
}
return 0;

/// <summary>
/// Les réglages de la démonstration : les cartes une à une, ou le secret du compte de démonstration de Kiwibi, d'où
/// se tirent l'identifiant et la clé de chacune de ses cartes (<see cref="DemoCards"/>).
/// </summary>
internal sealed record DemoSettings(Broker Broker, IReadOnlyList<CardSettings>? Cards = null, string? Secret = null, int IntervalSeconds = 30)
{
    public IEnumerable<CardSettings> AllCards() => Secret is { } secret
        ? DemoSeed.Default.Cards.Select(c => new CardSettings(c.Profile, DemoCards.Id(secret, c.Profile), DemoCards.Key(secret, c.Profile)))
        : Cards ?? [];

    public static DemoSettings? FromEnvironment()
    {
        string? Read(string name) => Environment.GetEnvironmentVariable($"KIWIBI_DEMO_{name}") is { Length: > 0 } value ? value : null;
        if (Read("SECRET") is not { } secret) return null;
        return new DemoSettings(
            new Broker(Read("HOST") ?? "127.0.0.1", int.Parse(Read("PORT") ?? "1883"), bool.Parse(Read("TLS") ?? "false"), Read("ROOT") ?? "kiwibi"),
            Secret: secret);
    }
}

/// <summary>Une carte : son profil, et l'identifiant et la clé de l'appareil créé dans Kiwibi.</summary>
internal sealed record CardSettings(string Profile, string Device, string Key);
