using Kiwibi.Core;
using System.Buffers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using MQTTnet;

namespace Kiwibi.Tests;

/// <summary>Le code recopié dans une carte suffit à la relier, en chiffré.</summary>
[Collection(nameof(CloudCollection))]
public class ConnectionTests(CloudFixture cloud)
{
    [Fact]
    public async Task Le_code_de_connexion_ouvre_la_porte_chiffree_avec_le_seul_certificat_attendu()
    {
        var user = await cloud.NewUserAsync();
        var place = await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<PlaceView>();
        var access = await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place!.Id, null)))
            .Content.ReadFromJsonAsync<DeviceKeyView>();

        var code = new Uri(access!.Connection!);
        Assert.Equal(("mqtts", $"/{CloudFixture.Root}"), (code.Scheme, code.AbsolutePath));
        var account = code.UserInfo.Split(':');
        using var expected = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(code.Fragment[1..]));
        using var other = DifferentAuthority();

        Assert.True(await ConnectsAsync(code, account, expected));
        Assert.False(await ConnectsAsync(code, account, other));
    }

    [Theory]
    [InlineData("mqtt://192.168.1.10:1883")]
    [InlineData("192.168.1.10")]
    public void Une_adresse_non_chiffree_est_refusee(string url) =>
        Assert.Throws<InvalidOperationException>(() => new DeviceConnections(new MqttSettings { DeviceUrl = url }));

    private static X509Certificate2 DifferentAuthority()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Kiwibi", key, System.Security.Cryptography.HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static async Task<bool> ConnectsAsync(Uri code, string[] account, X509Certificate2 authority)
    {
        using var client = new MqttClientFactory().CreateMqttClient();
        var options = new MqttClientOptionsBuilder().WithTcpServer(code.Host, code.Port)
            .WithClientId(account[0]).WithCredentials(account[0], DeviceKey.Password(account[1]))
            .WithTlsOptions(tls => tls.UseTls().WithCertificateValidationHandler(context =>
            {
                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                chain.ChainPolicy.CustomTrustStore.Add(authority);
                return chain.Build(new X509Certificate2(context.Certificate));
            })).Build();
        try { return (await client.ConnectAsync(options)).ResultCode == MqttClientConnectResultCode.Success; }
        catch (Exception) { return false; }
    }
}
