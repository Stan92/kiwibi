using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Protocol;

namespace Kiwibi.Simulator;

/// <summary>
/// Remet à zéro, dans Mosquitto, une racine réservée aux essais : chaque série crée des appareils et ne les retire
/// pas ; sans ce ménage, leurs accès et leurs messages gardés s'accumulent et ralentissent Mosquitto. Seuls les accès
/// « device-{racine}-… » sont retirés : ni celui du serveur, ni ceux d'une autre racine.
/// </summary>
public static class TestRoot
{
    private const string Control = "$CONTROL/dynamic-security/v1";
    private const int Batch = 100;

    /// <summary>Retire les accès et efface les messages gardés ; rend le nombre d'accès retirés.</summary>
    public static async Task<int> ClearAsync(string host, int port, string user, string password, string root, CancellationToken stop = default)
    {
        if (!root.Contains("test", StringComparison.Ordinal) && !root.Contains("e2e", StringComparison.Ordinal))
            throw new ArgumentException($"« {root} » n'est pas une racine d'essai.", nameof(root));

        using var client = new MqttClientFactory().CreateMqttClient();
        var answers = new Queue<JsonNode?>();
        var retained = new HashSet<string>();
        var signal = new SemaphoreSlim(0);
        var last = DateTime.UtcNow;
        client.ApplicationMessageReceivedAsync += args =>
        {
            var message = args.ApplicationMessage;
            if (message.Topic == Control + "/response")
            {
                lock (answers) answers.Enqueue(JsonNode.Parse(message.Payload.ToArray()));
                signal.Release();
            }
            else if (message.Retain && message.Payload.Length > 0)
                lock (retained) { retained.Add(message.Topic); last = DateTime.UtcNow; }
            return Task.CompletedTask;
        };
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer(host, port)
            .WithClientId($"{user}-menage-{Guid.NewGuid():N}").WithCredentials(user, password).Build(), stop);
        await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
            .WithTopicFilter(Control + "/response", MqttQualityOfServiceLevel.AtLeastOnce)
            .WithTopicFilter(root + "/#", MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop);

        async Task<JsonNode?> SendAsync(IEnumerable<object> commands)
        {
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(Control)
                .WithPayload(JsonSerializer.SerializeToUtf8Bytes(new { commands }))
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop);
            if (!await signal.WaitAsync(TimeSpan.FromSeconds(30), stop)) throw new TimeoutException("Mosquitto ne répond pas.");
            lock (answers) return answers.Dequeue();
        }

        var prefix = $"device-{root}-";
        var listed = await SendAsync([new { command = "listRoles", count = -1, offset = 0 }]);
        var ids = (listed?["responses"]?[0]?["data"]?["roles"]?.AsArray() ?? [])
            .Select(r => r?.GetValue<string>() ?? "").Where(r => r.StartsWith(prefix, StringComparison.Ordinal))
            .Select(r => r[prefix.Length..]).ToList();
        foreach (var chunk in ids.Chunk(Batch))
            await SendAsync(chunk.SelectMany(id => new object[]
            {
                new { command = "deleteClient", username = id },
                new { command = "deleteRole", rolename = prefix + id },
            }));

        // Les messages gardés arrivent juste après l'abonnement : on attend qu'il n'en vienne plus.
        while (DateTime.UtcNow - last < TimeSpan.FromSeconds(1)) await Task.Delay(200, stop);
        string[] topics;
        lock (retained) topics = [.. retained];
        foreach (var topic in topics)
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload([]).WithRetainFlag()
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop);
        await client.DisconnectAsync(cancellationToken: stop);
        return ids.Count;
    }
}
