using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Intake;

/// <summary>
/// Le certificat public de la porte, tel que Let's Encrypt l'écrit (fullchain.pem, privkey.pem). Renouvelé, il est relu sans
/// redémarrer ; illisible, l'ancien sert encore.
/// </summary>
public sealed class CertificateFiles(string chain, string key, ILogger<CertificateFiles> logger, TimeProvider? clock = null)
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private SslStreamCertificateContext? _current;
    private (DateTime, DateTime) _written;
    private DateTimeOffset _next;

    public SslStreamCertificateContext Current()
    {
        lock (_gate)
        {
            if (_current is not null && _clock.GetUtcNow() < _next) return _current;
            _next = _clock.GetUtcNow() + Every;
            var written = (File.GetLastWriteTimeUtc(chain), File.GetLastWriteTimeUtc(key));
            if (_current is not null && written == _written) return _current;
            try
            {
                _current = Read();
                _written = written;
                logger.LogInformation("Certificat lu, valable jusqu'au {End:yyyy-MM-dd}", _current.TargetCertificate.NotAfter);
            }
            // Le remplacement est peut-être en cours : on réessaie une minute plus tard.
            catch (Exception e) when (_current is not null) { logger.LogWarning("Nouveau certificat illisible, l'ancien sert encore : {Reason}", e.Message); }
            return _current;
        }
    }

    private SslStreamCertificateContext Read()
    {
        using var read = X509Certificate2.CreateFromPemFile(chain, key);
        // Windows ne sait pas chiffrer avec une clé lue directement d'un fichier PEM.
        var certificate = X509CertificateLoader.LoadPkcs12(read.Export(X509ContentType.Pkcs12), null);
        var all = new X509Certificate2Collection();
        all.ImportFromPemFile(chain);
        return SslStreamCertificateContext.Create(certificate, all, offline: true);
    }
}
