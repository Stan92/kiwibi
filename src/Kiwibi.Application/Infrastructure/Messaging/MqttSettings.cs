using System.Security.Cryptography.X509Certificates;
using Kiwibi.Application.Devices;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>Les réglages « Kiwibi:Mqtt ».</summary>
public sealed class MqttSettings
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 1883;
    /// <summary>Le premier mot de toutes les adresses.</summary>
    public string Root { get; set; } = "kiwibi";
    public string Username { get; set; } = "kiwibi-cloud";
    public string? Password { get; set; }

    /// <summary>L'adresse chiffrée que les appareils utilisent : « mqtts://kiwibi.example:8883 ». Vide : aucun code de connexion.</summary>
    public string DeviceUrl { get; set; } = "";
    /// <summary>Le certificat que les appareils doivent reconnaître. À laisser vide si celui de Mosquitto est public.</summary>
    public string DeviceCertificate { get; set; } = "";
}

/// <summary>
/// Le texte à recopier une seule fois dans un appareil : où se connecter, avec quel accès, et quel certificat
/// reconnaître (après le « # »). Un seul texte : trois champs à recopier seraient trois occasions de se tromper.
/// </summary>
public sealed class DeviceConnections : IDeviceConnections
{
    private readonly Uri? _url;
    private readonly string _root;
    private readonly string _certificate = "";

    public DeviceConnections(MqttSettings settings)
    {
        _root = settings.Root;
        if (settings.DeviceUrl.Trim() is not { Length: > 0 } url) return;
        // Une clé envoyée en clair pourrait être lue par n'importe qui sur le trajet.
        if (!Uri.TryCreate(url, UriKind.Absolute, out _url) || _url.Scheme != "mqtts" || _url.Port <= 0)
            throw new InvalidOperationException("Kiwibi:Mqtt:DeviceUrl doit avoir la forme mqtts://adresse:port");
        if (settings.DeviceCertificate.Trim() is { Length: > 0 } file) _certificate = "#" + Convert.ToBase64String(X509CertificateLoader.LoadCertificateFromFile(file).RawData);
    }

    public string? CodeFor(string deviceId, string key) =>
        _url is null ? null : $"mqtts://{deviceId}:{key}@{_url.Authority}/{_root}{_certificate}";
}
