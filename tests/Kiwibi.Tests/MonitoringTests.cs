using Kiwibi.Core;
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Messages;
using MQTTnet;
using MQTTnet.Protocol;

namespace Kiwibi.Tests;

/// <summary>Ce que Kiwibi envoie à Loki et à Prometheus, et surtout ce qu'il n'y met pas.</summary>
[Collection(nameof(CloudCollection))]
public class MonitoringTests(CloudFixture cloud)
{
    [Fact]
    public async Task Les_journaux_ne_contiennent_ni_jeton_ni_mot_de_passe_ni_email()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var token = user.DefaultRequestHeaders.Authorization!.Parameter!;
        await user.PostAsJsonAsync("/api/auth/login", new { email, password = "mauvais-mot-de-passe" });
        await user.GetAsync("/api/devices?search=texte-cherche");
        await user.PostAsync($"/api/live/negotiate?negotiateVersion=1&access_token={token}", null);

        // La ligne est écrite juste après la réponse.
        await CloudFixture.UntilAsync(() => Task.FromResult(cloud.Logs.Any(l => l.Contains("/api/live/negotiate"))), "la dernière ligne");
        Assert.Contains(cloud.Logs, l => l.Contains("/api/devices"));
        foreach (var secret in new[] { email, token, CloudFixture.Password, "mauvais-mot-de-passe", "texte-cherche" })
            Assert.DoesNotContain(cloud.Logs, l => l.Contains(secret));
    }

    [Fact]
    public async Task Chaque_message_de_mesures_est_compte_selon_son_sort()
    {
        var user = await cloud.NewUserAsync();
        var place = await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null))).Content.ReadFromJsonAsync<PlaceView>();
        var access = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place!.Id, null)))
            .Content.ReadFromJsonAsync<DeviceKeyView>())!;

        var counted = new ConcurrentDictionary<string, long>();
        var tags = new ConcurrentBag<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == KiwibiMetrics.MeterName) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, labels, _) =>
        {
            foreach (var (key, label) in labels)
            {
                tags.Add($"{label}");
                counted.AddOrUpdate($"{instrument.Name}:{key}={label}", value, (_, sum) => sum + value);
            }
        });
        listener.Start();

        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", cloud.MqttPort)
            .WithClientId(access.DeviceId).WithCredentials(access.DeviceId, DeviceKey.Password(access.Key)).Build());
        var topic = new Topics(CloudFixture.Root).Telemetry(access.DeviceId);
        foreach (var json in new[]
                 {
                     """{ "id": "m1", "values": { "temperature": 20 } }""", """{ "id": "m1", "values": { "temperature": 20 } }""",
                     """{ "id": "m2", "values": { "temperature": "chaud" } }""",
                 })
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic)
                .WithPayload(MessageSeal.Close(DeviceKey.Secret(access.Key), topic, System.Text.Encoding.UTF8.GetBytes(json)))
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());

        long Count(string name) => counted.GetValueOrDefault(name);
        await CloudFixture.UntilAsync(() => Task.FromResult(Count("kiwibi.telemetry:result=rejected") == 1), "le message refusé");
        Assert.Equal((1, 1), (Count("kiwibi.telemetry:result=stored"), Count("kiwibi.telemetry:result=duplicate")));
        Assert.Equal(3, Count("kiwibi.messages.received:kind=telemetry"));
        Assert.DoesNotContain(access.DeviceId, tags);
    }
}
