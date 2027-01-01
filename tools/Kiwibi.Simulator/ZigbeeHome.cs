using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Kiwibi.Simulator;

/// <summary>
/// Joue un Zigbee2MQTT : il donne la liste de ses appareils (un fichier tiré d'un vrai), leurs états, et obéit aux commandes
/// comme le ferait une ampoule, en annonçant son nouvel état.
/// </summary>
public static class ZigbeeHome
{
    private const string Root = "zigbee2mqtt";

    public static async Task RunAsync(string user, string password, int port, string list, Action<string> log, CancellationToken stop)
    {
        var devices = JsonNode.Parse(list)!.AsArray().Where(d => (string?)d!["type"] != "Coordinator")
            .ToDictionary(d => (string)d!["ieee_address"]!, d => (string)d!["friendly_name"]!);
        var states = devices.ToDictionary(d => d.Key, d => new JsonObject());
        states["0xa4c1380000000001"] = new JsonObject { ["state"] = "OFF", ["brightness"] = 254 };
        states["0x00158d0000000002"] = new JsonObject { ["temperature"] = 21.4, ["humidity"] = 55.2, ["battery"] = 90 };
        states["0x00158d0000000003"] = new JsonObject { ["contact"] = true, ["battery"] = 80 };
        states["0x00158d0000000006"] = new JsonObject { ["state"] = "OFF" };

        using var client = new MqttClientFactory().CreateMqttClient();
        Task SayAsync(string topic, string text) => client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"{Root}/{topic}")
            .WithPayload(text).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop);
        client.ApplicationMessageReceivedAsync += async m =>
        {
            // « zigbee2mqtt/0xa4c1380000000001/set »
            if (m.ApplicationMessage.Topic.Split('/') is not [Root, var ieee, "set"] || !states.TryGetValue(ieee, out var state)) return;
            var asked = m.ApplicationMessage.ConvertPayloadToString();
            log($"{devices[ieee]} : {asked}");
            foreach (var (name, value) in JsonNode.Parse(asked)!.AsObject()) state[name] = value?.DeepClone();
            await SayAsync(devices[ieee], state.ToJsonString());
        };

        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).WithClientId("mqttjs_essai")
            .WithProtocolVersion(MqttProtocolVersion.V311).WithCredentials(user, password)
            // Le certificat d'essai n'est signé par personne.
            .WithTlsOptions(o => o.WithCertificateValidationHandler(_ => true)).Build(), stop);
        await client.SubscribeAsync($"{Root}/#", cancellationToken: stop);
        await SayAsync("bridge/state", """{"state":"online"}""");
        await SayAsync("bridge/devices", list);
        foreach (var (ieee, state) in states.Where(s => s.Value.Count > 0)) await SayAsync(devices[ieee], state.ToJsonString());
        log("relié");
        try { await Task.Delay(Timeout.Infinite, stop); } catch (OperationCanceledException) { }
    }

    /// <summary>Un certificat d'essai, pour la réception des capteurs.</summary>
    public static void WriteCertificate(string folder)
    {
        Directory.CreateDirectory(folder);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("capteurs.example");
        var request = new CertificateRequest("CN=capteurs.example", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        File.WriteAllText(Path.Combine(folder, "fullchain.pem"), certificate.ExportCertificatePem());
        File.WriteAllText(Path.Combine(folder, "privkey.pem"), key.ExportPkcs8PrivateKeyPem());
    }
}
