using System.IO.Compression;
using System.Text;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Compatibility;

/// <summary>Les lignes de la liste Zigbee : livrées avec Kiwibi, ou compressées dans la base.</summary>
public static class CompatibleFile
{
    /// <summary>La version de la bibliothèque dont vient « zigbee.tsv » : à changer avec lui.</summary>
    public const string BuiltInVersion = "26.149.0";

    public static string[] BuiltIn()
    {
        using var reader = new StreamReader(typeof(CompatibleFile).Assembly.GetManifestResourceStream("Kiwibi.Application.Infrastructure.Compatibility.zigbee.tsv")!, Encoding.UTF8);
        return Lines(reader.ReadToEnd());
    }

    public static byte[] Pack(IEnumerable<string> lines)
    {
        using var packed = new MemoryStream();
        using (var zip = new GZipStream(packed, CompressionLevel.Optimal)) zip.Write(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
        return packed.ToArray();
    }

    public static string[] Unpack(byte[] content)
    {
        using var reader = new StreamReader(new GZipStream(new MemoryStream(content), CompressionMode.Decompress), Encoding.UTF8);
        return Lines(reader.ReadToEnd());
    }

    /// <summary>La plus récente de celle-ci et de celle livrée avec Kiwibi, sauf un retour en arrière demandé.</summary>
    public static bool Serves(string version, bool pinned) => pinned || IsNewer(version, BuiltInVersion);

    public static bool IsNewer(string version, string than) =>
        Version.TryParse(version, out var one) && Version.TryParse(than, out var other) && one > other;

    // Seule la fin de ligne est retirée : des colonnes vides à la fin d'une ligne comptent.
    private static string[] Lines(string text) =>
        [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)];
}

/// <summary>Reprend la liste en service quand l'administration en change, au démarrage, et après une coupure de l'écoute.</summary>
public sealed class CompatibleListener(DatabaseConnection connection, CompatibleList list, IServiceScopeFactory scopes, ILogger<CompatibleListener> logger)
    : DatabaseListener(connection, DatabaseSignals.Compatible, logger)
{
    private Guid? _kept;

    protected override Task OnSignalAsync(string payload, CancellationToken stop) => ReadAsync(stop);

    protected override Task CatchUpAsync(CancellationToken stop) => ReadAsync(stop);

    private async Task ReadAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var head = await db.CompatibleReleases.AsNoTracking().Where(r => r.State == ReleaseState.Current)
            .Select(r => new { r.Id, r.Version, r.Pinned }).FirstOrDefaultAsync(stop);
        var chosen = head is not null && CompatibleFile.Serves(head.Version, head.Pinned) ? head.Id : (Guid?)null;
        if (chosen == _kept) return;
        try
        {
            list.Use(chosen is null ? null : CompatibleFile.Unpack(
                await db.CompatibleReleases.Where(r => r.Id == chosen).Select(r => r.Content).SingleAsync(stop)));
            _kept = chosen;
        }
        // Illisible : la liste d'avant continue de servir.
        catch (InvalidDataException e) { logger.LogWarning("Liste des appareils compatibles illisible : {Reason}", e.Message); }
    }
}
