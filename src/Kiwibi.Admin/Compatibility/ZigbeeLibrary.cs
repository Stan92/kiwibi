using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kiwibi.Admin.Compatibility;

/// <summary>La bibliothèque a été reçue, mais ne se lit pas.</summary>
public sealed class UnreadableLibraryException(string message) : Exception(message);

/// <summary>D'où vient la liste des appareils Zigbee.</summary>
public interface IZigbeeLibrary
{
    /// <summary>Faux : aucune source n'est réglée, rien n'est cherché.</summary>
    bool Enabled { get; }
    Task<string> LatestAsync(CancellationToken stop);
    /// <summary>Les lignes de cette version. Peut prendre une minute.</summary>
    /// <exception cref="UnreadableLibraryException"/>
    Task<string[]> ReadAsync(string version, CancellationToken stop);
}

/// <summary>
/// Le registre public npm, où la bibliothèque de Zigbee2MQTT est publiée (licence MIT). Chaque paquet est comparé à
/// l'empreinte que donne le registre, puis lu par <see cref="ZigbeeReader"/> dans un programme à part, qui ne reçoit
/// aucun des réglages de l'administration.
/// </summary>
public sealed class ZigbeeLibrary(HttpClient http) : IZigbeeLibrary
{
    private const int MostPacked = 60_000_000, MostFiles = 20_000;
    private const long MostUnpacked = 300_000_000;
    private static readonly TimeSpan MostReading = TimeSpan.FromMinutes(4);

    private sealed record Dist(string Tarball, string Integrity);
    private sealed record Package(string Name, string Version, Dist Dist, Dictionary<string, string>? Dependencies);
    private sealed record Packages([property: JsonPropertyName("dist-tags")] Dictionary<string, string> Tags, Dictionary<string, Package> Versions);

    public bool Enabled => http.BaseAddress is not null;

    public async Task<string> LatestAsync(CancellationToken stop) => (await PackageAsync($"{ZigbeeReader.Library}/latest", stop)).Version;

    public async Task<string[]> ReadAsync(string version, CancellationToken stop)
    {
        var folder = Directory.CreateTempSubdirectory("kiwibi-zigbee-").FullName;
        try
        {
            var modules = Path.Combine(folder, "modules");
            var waiting = new Queue<Package>([await PackageAsync($"{ZigbeeReader.Library}/{Uri.EscapeDataString(version)}", stop)]);
            HashSet<string> taken = [ZigbeeReader.Library];
            while (waiting.TryDequeue(out var package))
            {
                await DownloadAsync(package, Path.Combine(modules, package.Name), stop);
                foreach (var (name, range) in package.Dependencies ?? [])
                    if (ZigbeeReader.Needed.Contains(name) && taken.Add(name)) waiting.Enqueue(await PickAsync(name, range, stop));
            }
            var target = Path.Combine(folder, "liste.tsv");
            await ReadApartAsync(modules, target, stop);
            return await File.ReadAllLinesAsync(target, stop);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private async Task<Package> PackageAsync(string path, CancellationToken stop) =>
        await http.GetFromJsonAsync<Package>(path, stop) ?? throw new HttpRequestException("Réponse vide du registre.");

    /// <summary>La plus récente que permet « ^7.8.6 » : npm choisirait la même.</summary>
    private async Task<Package> PickAsync(string name, string range, CancellationToken stop)
    {
        var all = await http.GetFromJsonAsync<Packages>(name, stop) ?? throw new HttpRequestException("Réponse vide du registre.");
        return Highest(range, all.Versions.Keys) is { } version ? all.Versions[version] : all.Versions[all.Tags["latest"]];
    }

    internal static string? Highest(string range, IEnumerable<string> versions)
    {
        if (!range.StartsWith('^') || !Version.TryParse(range[1..], out var least)) return versions.FirstOrDefault(v => v == range);
        // « ^0.3.4 » reste en 0.3 : avant la 1.0, le deuxième nombre annonce les ruptures.
        bool Fits(Version v) => v >= least && v.Major == least.Major && (least.Major > 0 || v.Minor == least.Minor);
        return versions.Select(v => (Name: v, Read: Version.TryParse(v, out var read) ? read : null))
            .Where(v => v.Read is not null && Fits(v.Read)).OrderByDescending(v => v.Read).Select(v => v.Name).FirstOrDefault();
    }

    private async Task DownloadAsync(Package package, string folder, CancellationToken stop)
    {
        var address = new Uri(package.Dist.Tarball);
        // Le registre ne nous envoie pas chercher ailleurs.
        if (address.Host != http.BaseAddress!.Host) throw new HttpRequestException($"Adresse inattendue pour {package.Name}.");
        using var packed = new MemoryStream();
        using (var answer = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop))
        {
            answer.EnsureSuccessStatusCode();
            await using var body = await answer.Content.ReadAsStreamAsync(stop);
            await CopyAsync(body, packed, MostPacked, stop);
        }
        packed.Position = 0;
        if (package.Dist.Integrity != $"sha512-{Convert.ToBase64String(await SHA512.HashDataAsync(packed, stop))}")
            throw new HttpRequestException($"L'empreinte de {package.Name} {package.Version} n'est pas la bonne.");
        packed.Position = 0;
        await UnpackAsync(packed, folder, stop);
    }

    /// <summary>Seulement les fichiers utiles, et jamais hors du dossier.</summary>
    internal static async Task UnpackAsync(Stream packed, string folder, CancellationToken stop)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        await using var unzipped = new GZipStream(packed, CompressionMode.Decompress);
        await using var tar = new TarReader(unzipped);
        var (left, files) = (MostUnpacked, 0);
        while (await tar.GetNextEntryAsync(cancellationToken: stop) is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null
                || Path.GetExtension(entry.Name) is not (".js" or ".json")) continue;
            // « package/dist/index.js » : le premier dossier n'est qu'une enveloppe.
            var path = Path.GetFullPath(Path.Combine(root, entry.Name[(entry.Name.IndexOf('/') + 1)..]));
            if (!path.StartsWith(root, StringComparison.Ordinal)) throw new UnreadableLibraryException($"Chemin inattendu : {entry.Name}");
            if ((left -= entry.Length) < 0 || ++files > MostFiles) throw new UnreadableLibraryException("Bibliothèque trop grosse.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var file = File.Create(path);
            await entry.DataStream.CopyToAsync(file, stop);
        }
    }

    private static async Task CopyAsync(Stream from, Stream to, int most, CancellationToken stop)
    {
        var buffer = new byte[81_920];
        for (int read, total = 0; (read = await from.ReadAsync(buffer, stop)) > 0;)
        {
            if ((total += read) > most) throw new HttpRequestException("Paquet trop gros.");
            await to.WriteAsync(buffer.AsMemory(0, read), stop);
        }
    }

    private static async Task ReadApartAsync(string modules, string target, CancellationToken stop)
    {
        var start = new ProcessStartInfo("dotnet", [typeof(ZigbeeReader).Assembly.Location, ZigbeeReader.Command, modules, target])
        {
            RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false,
        };
        // Ni mot de passe ni adresse : seulement de quoi trouver et lancer .NET.
        foreach (var name in start.Environment.Keys.Where(k => !Kept.Contains(k)).ToList()) start.Environment.Remove(name);
        using var process = Process.Start(start) ?? throw new UnreadableLibraryException("Le programme de lecture ne démarre pas.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(MostReading);
        try
        {
            _ = process.StandardOutput.ReadToEndAsync(limit.Token);
            var said = await process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode != 0) throw new UnreadableLibraryException(said.Trim() is { Length: > 0 } text ? text[..Math.Min(text.Length, 300)] : $"Code {process.ExitCode}");
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new UnreadableLibraryException("La lecture dure trop longtemps."); }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }

    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase)
        { "PATH", "DOTNET_ROOT", "HOME", "USERPROFILE", "TEMP", "TMP", "TMPDIR", "SystemRoot", "LOCALAPPDATA", "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "DOTNET_RUNNING_IN_CONTAINER" };
}
