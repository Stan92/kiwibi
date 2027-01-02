using System.Security.Cryptography;
using System.Text;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Machines;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Search;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Machines;

/// <summary>
/// Les fiches de mbmap-library (https://github.com/nobrega8/mbmap-library, domaine public, CC0). Kiwibi n'en garde que la
/// liste ; une fiche n'est cherchée que lorsqu'on l'ouvre, et refusée si elle n'est pas, à l'octet près, celle de la liste.
/// </summary>
public sealed class ModelLibrary(HttpClient http, ModelLibrary.Guard guard) : IModelLibrary
{
    private sealed record Entry(string Id, string Vendor, string Model, string Aliases, string About, int Size, string Sha256);

    /// <summary>Gardé d'une demande à l'autre, pour que le coupe-circuit se souvienne des échecs.</summary>
    public sealed class Guard
    {
        public ResiliencePipeline Pipeline { get; } = Resilience.Control();
    }

    private static readonly Lazy<Entry[]> All = new(() =>
    {
        using var reader = new StreamReader(typeof(ModelLibrary).Assembly.GetManifestResourceStream("Kiwibi.Application.Infrastructure.Machines.models.tsv")!, Encoding.UTF8);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\t'))
            .Select(p => new Entry(p[0], p[1], p[2], p[3], p[4], int.Parse(p[5]), p[6]))];
    });

    /// <summary>Toute la liste, pour le catalogue des appareils.</summary>
    public static IReadOnlyList<ModelFound> Known => [.. All.Value.Select(e => new ModelFound(e.Id, e.Vendor, e.Model, e.About))];

    public int Count => All.Value.Length;

    public List<ModelFound> Search(string text, int most) =>
    [
        .. All.Value.Where(e => SearchText.Matches(text, e.Vendor, e.Model, e.Aliases, e.About))
            // Le nom du modèle d'abord : « md02 » ne doit pas commencer par une fiche qui n'en parle qu'en passant.
            .OrderBy(e => SearchText.Matches(text, e.Vendor, e.Model) ? 0 : SearchText.Matches(text, e.Vendor, e.Model, e.Aliases) ? 1 : 2)
            .Take(most).Select(e => new ModelFound(e.Id, e.Vendor, e.Model, e.About)),
    ];

    public async Task<MachineModel?> OpenAsync(string id, CancellationToken stop)
    {
        if (All.Value.FirstOrDefault(e => e.Id == id) is not { } entry) return null;
        try
        {
            var content = await guard.Pipeline.ExecuteAsync(async token => await DownloadAsync(entry, token), stop);
            return MachineModel.Read(content) ?? throw Unavailable();
        }
        catch (Exception e) when (e is BrokenCircuitException or TimeoutRejectedException) { throw Unavailable(); }
    }

    private static ServiceUnavailableException Unavailable() => new(T("Cette fiche n'a pas pu être lue. Réessayez, ou décrivez la machine vous-même."));

    private async Task<byte[]> DownloadAsync(Entry entry, CancellationToken stop)
    {
        // Sa taille est connue d'avance : rien de plus n'est lu.
        var content = new byte[entry.Size];
        try
        {
            using var response = await http.GetAsync($"maps/{entry.Id}.mbmap.json", HttpCompletionOption.ResponseHeadersRead, stop);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(stop);
            await stream.ReadExactlyAsync(content, stop);
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw Unavailable(); }
        return Convert.ToHexStringLower(SHA256.HashData(content)) == entry.Sha256 ? content : throw Unavailable();
    }
}
