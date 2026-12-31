using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Kiwibi.Core.Messages;

namespace Kiwibi.Gateway.Link;

/// <summary>Reconnaît le serveur de Kiwibi, pour les messages comme pour la vidéo.</summary>
public sealed class ServerTrust(ConnectionCode code)
{
    private readonly X509Certificate2? _authority = code.Authority is null ? null : X509CertificateLoader.LoadCertificate(code.Authority);

    /// <summary>Faux : le certificat du serveur est public, et vérifié comme celui d'un site web.</summary>
    public bool HasOwnAuthority => _authority is not null;

    /// <summary>Cette autorité n'a signé que le certificat de ce serveur : la reconnaître suffit, quel que soit le nom.</summary>
    public bool Accepts(X509Certificate? certificate, SslPolicyErrors errors)
    {
        if (_authority is null) return errors == SslPolicyErrors.None;
        if (certificate is null) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(_authority);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        using var server = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        return chain.Build(server);
    }
}
