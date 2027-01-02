using System.IO.Compression;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Application.Web;

/// <summary>
/// Réponses de l'API et fichiers du site envoyés compressés : en Brotli, ou en gzip si le navigateur ne connaît que lui.
/// Permis en HTTPS : nos cookies sont « SameSite=Strict » et le jeton voyage dans un en-tête, donc un autre site ne peut pas
/// faire répondre Kiwibi au nom d'une personne pour deviner un secret d'après la taille des réponses (attaque BREACH).
/// </summary>
public static class Compression
{
    public static IServiceCollection AddKiwibiCompression(this IServiceCollection services) => services
        // Le plus rapide : il enlève déjà l'essentiel, et ne retarde pas la réponse.
        .Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest)
        .Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest)
        .AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            // Images, vidéos et fichiers Excel le sont déjà.
            options.MimeTypes = [.. ResponseCompressionDefaults.MimeTypes, "application/problem+json", "application/manifest+json", "image/svg+xml", "text/csv"];
        });
}
