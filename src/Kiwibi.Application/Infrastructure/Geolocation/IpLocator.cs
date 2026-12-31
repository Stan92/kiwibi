using System.IO.Compression;
using System.Net;
using Kiwibi.Core.Geolocation;
using MaxMind.Db;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Infrastructure.Geolocation;

/// <param name="Url">D'où télécharger la base du mois, compressée (« .mmdb.gz ») ; « {0:yyyy-MM} » y est remplacé par le mois.</param>
/// <param name="Directory">Où la garder. Vide : aucun lieu n'est cherché.</param>
/// <param name="Attribution">La mention que l'éditeur de la base demande d'afficher, et son lien.</param>
public sealed record GeolocationSettings(string Url = "", string Directory = "", string Attribution = "", string AttributionUrl = "")
{
    public bool IsSet => Url.Length > 0 && Directory.Length > 0;
}

/// <summary>Cherche dans la base gardée sur le disque. Rien ne sort du serveur : l'adresse d'un visiteur n'est donnée à personne.</summary>
public sealed class IpLocator : IIpLocator, IDisposable
{
    private Reader? _reader;

    /// <summary>La base en service.</summary>
    public string? File { get; private set; }

    public string? Locate(string? address)
    {
        if (_reader is not { } reader || !IPAddress.TryParse(address, out var ip)) return null;
        try { return IpPlaces.Describe(reader.Find<Dictionary<string, object>>(ip)); }
        // La base vient d'être remplacée, ou elle est abîmée : la connexion se passe de lieu.
        catch (Exception e) when (e is ObjectDisposedException or InvalidDatabaseException) { return null; }
    }

    /// <summary>Met une base en service à la place de l'ancienne. Lève une exception si le fichier n'en est pas une.</summary>
    public void Use(string file)
    {
        var next = new Reader(file);
        (File, var old) = (file, Interlocked.Exchange(ref _reader, next));
        old?.Dispose();
    }

    public void Dispose() => _reader?.Dispose();
}

/// <summary>
/// Garde la base à jour : celle du mois est téléchargée dès qu'elle est publiée, mise en service sans redémarrage,
/// et les précédentes sont effacées. Si le téléchargement échoue, l'ancienne continue de servir.
/// </summary>
public sealed class GeolocationUpdater(
    GeolocationSettings settings, IpLocator locator, IHttpClientFactory clients, TimeProvider clock, ILogger<GeolocationUpdater> logger)
    : PeriodicService(TimeSpan.FromHours(6), "Base des adresses IP non mise à jour", logger)
{
    private const string Pattern = "ip-*.mmdb";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Tout de suite au démarrage, puis à chaque tour.
        try { await RunOnceAsync(stoppingToken); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Base des adresses IP non mise à jour : {Reason}", e.Message);
        }
        await base.ExecuteAsync(stoppingToken);
    }

    public async Task RunAsync(CancellationToken stop) => await RunOnceAsync(stop);

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        Directory.CreateDirectory(settings.Directory);
        Serve();   // d'abord celle qu'on a déjà : un téléchargement qui échoue ne doit pas laisser sans rien
        var month = clock.GetUtcNow();
        var wanted = Path.Combine(settings.Directory, $"ip-{month:yyyy-MM}.mmdb");
        if (System.IO.File.Exists(wanted)) return;
        await DownloadAsync(string.Format(settings.Url, month), wanted, stop);
        Serve();
        logger.LogInformation("Base des adresses IP mise à jour : {File}", Path.GetFileName(wanted));
    }

    /// <summary>Met en service la plus récente, et efface les autres. Leur nom porte le mois : l'ordre alphabétique suffit.</summary>
    private void Serve()
    {
        var files = Directory.GetFiles(settings.Directory, Pattern).Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0) return;
        if (locator.File != files[^1]) locator.Use(files[^1]);
        foreach (var old in files[..^1]) System.IO.File.Delete(old);
    }

    private async Task DownloadAsync(string url, string file, CancellationToken stop)
    {
        var part = file + ".part";
        using var response = await clients.CreateClient(nameof(GeolocationUpdater)).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
        response.EnsureSuccessStatusCode();   // 404 les premiers jours du mois : la base n'est pas encore publiée
        try
        {
            await using (var packed = new GZipStream(await response.Content.ReadAsStreamAsync(stop), CompressionMode.Decompress))
            await using (var target = System.IO.File.Create(part))
                await packed.CopyToAsync(target, stop);
            new Reader(part).Dispose();   // refusé ici s'il est tronqué ou si ce n'est pas une base
            System.IO.File.Move(part, file, overwrite: true);
        }
        finally { System.IO.File.Delete(part); }
    }
}
