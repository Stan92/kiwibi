using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Diagnosis;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Protocol;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <param name="Address">L'adresse MQTT complète : elle fait partie de ce que le chiffrement contrôle.</param>
public sealed record Incoming(Topic Topic, string Address, ReadOnlyMemory<byte> Payload, bool Retained, DateTimeOffset ReceivedAt);

/// <summary>
/// La seule liaison du programme avec le serveur MQTT. Les messages reçus vont dans une file, vidée par
/// lots : le nombre de cartes ne change rien au nombre de connexions à la base.
/// </summary>
public sealed class MqttConnection(
    MqttSettings settings, Topics topics, MessageStore store, IServiceScopeFactory scopes,
    KiwibiMetrics metrics, ConnectionRefusals refusals, ILogger<MqttConnection> logger) : BackgroundService
{
    private const int MaxBatch = 200;
    private const int MaxPhotoBatch = 8;
    private const string ControlTopic = "$CONTROL/dynamic-security/v1";
    private const string ControlResponseTopic = ControlTopic + "/response";

    private readonly ConcurrentDictionary<string, TaskCompletionSource<string[]>> _answers = [];
    private readonly ResiliencePipeline _control = Resilience.Control();
    private readonly ResiliencePipeline _connecting = Resilience.Connection(logger);

    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();

    // File pleine : la réception attend, et les cartes gardent leurs messages.
    private readonly Channel<Incoming> _queue = Channel.CreateBounded<Incoming>(
        new BoundedChannelOptions(10_000) { SingleReader = true });

    // À part : des photos qui s'accumulent ne retardent pas les mesures, et ne remplissent pas la mémoire.
    private readonly Channel<Incoming> _photos = Channel.CreateBounded<Incoming>(
        new BoundedChannelOptions(32) { SingleReader = true });

    private volatile bool _ready;

    /// <summary>Connecté, abonné et autorisé à écrire.</summary>
    public bool IsReady => _ready && _client.IsConnected;

    /// <summary>Faux si le message n'est pas parti.</summary>
    public Task<bool> PublishAsync(string topic, byte[] payload, CancellationToken cancellationToken) =>
        payload.Length == 0 ? ClearRetainedAsync(topic, cancellationToken) :
        PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload), cancellationToken);

    /// <summary>Efface le message conservé d'une adresse : pour MQTT, c'est en conserver un vide.</summary>
    public Task<bool> ClearRetainedAsync(string topic, CancellationToken cancellationToken) =>
        PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithRetainFlag(), cancellationToken);

    private async Task<bool> PublishAsync(MqttApplicationMessageBuilder message, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _client.PublishAsync(
                message.WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), cancellationToken);
            return result.IsSuccess;
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Message MQTT non envoyé : {Reason}", e.Message);
            return false;
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        metrics.WatchMessaging(() => IsReady, () => _queue.Reader.Count + _photos.Reader.Count);
        return Task.WhenAll(StayConnectedAsync(stoppingToken), StoreAsync(_queue.Reader, MaxBatch, stoppingToken), StoreAsync(_photos.Reader, MaxPhotoBatch, stoppingToken));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        _client.Dispose();
    }

    /// <summary>
    /// Envoie des commandes au module dynamic-security de Mosquitto et attend ses réponses. Elles passent
    /// aussi par MQTT. Rend les erreurs, dans l'ordre des commandes refusées.
    /// </summary>
    public async Task<string[]> ControlAsync(JsonObject[] commands, CancellationToken stop)
    {
        try
        {
            return await _control.ExecuteAsync(async token =>
            {
                // Une reconnexion dure un instant : mieux vaut patienter que refuser.
                while (!IsReady) await Task.Delay(100, token);
                return await SendControlAsync(commands, token);
            }, stop);
        }
        catch (Exception e) when (e is BrokenCircuitException or TimeoutRejectedException) { throw Unavailable(); }
    }

    private static ServiceUnavailableException Unavailable() => new(T("Le serveur MQTT ne répond pas."));

    private async Task<string[]> SendControlAsync(JsonObject[] commands, CancellationToken stop)
    {
        var id = Guid.NewGuid().ToString("N");
        // Des copies : un objet JSON ne peut appartenir qu'à un seul message.
        var sent = commands.Select(c => c.DeepClone().AsObject()).ToArray();
        foreach (var command in sent) command["correlationData"] = id;
        var answer = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answers[id] = answer;
        try
        {
            if (!await PublishAsync(ControlTopic, JsonSerializer.SerializeToUtf8Bytes(new { commands = sent }, DeviceMessages.Json), stop)) throw Unavailable();
            return await answer.Task.WaitAsync(TimeSpan.FromSeconds(5), stop);
        }
        catch (TimeoutException) { throw Unavailable(); }
        finally { _answers.TryRemove(id, out _); }
    }

    private void ReadControlAnswer(ReadOnlySequence<byte> payload)
    {
        var responses = JsonNode.Parse(payload.ToArray())?["responses"]?.AsArray() ?? [];
        if ((string?)responses.FirstOrDefault()?["correlationData"] is { } id && _answers.TryGetValue(id, out var answer))
            answer.TrySetResult([.. responses.Select(r => (string?)r?["error"]).OfType<string>()]);
    }

    private async Task StayConnectedAsync(CancellationToken stop)
    {
        _client.ApplicationMessageReceivedAsync += async args =>
        {
            var message = args.ApplicationMessage;
            if (message.Topic == ControlResponseTopic)
            {
                ReadControlAnswer(message.Payload);
                return;
            }
            if (message.Topic == MosquittoLog.Topic)
            {
                if (MosquittoLog.RefusedClient(message.ConvertPayloadToString()) is { } refused) refusals.Note(refused);
                return;
            }
            if (message.Payload.Length == 0   // un message conservé qui vient d'être effacé
                || topics.Parse(message.Topic) is not { } topic)
                return;
            var isPhoto = topic.Kind == MessageKind.Photo;
            if (message.Payload.Length > DeviceMessages.MaxPayloadBytes + MessageSeal.Overhead + (isPhoto ? DeviceMessages.MaxPhotoBytes : 0)) return;
            metrics.Received(topic.Kind.ToString().ToLowerInvariant());
            await (isPhoto ? _photos : _queue).Writer.WriteAsync(
                new Incoming(topic, message.Topic, message.Payload.ToArray(), message.Retain, DateTimeOffset.UtcNow), stop);
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(settings.Host, settings.Port)
            .WithClientId($"{settings.Username}-{Guid.NewGuid():N}")
            .WithCredentials(settings.Username, settings.Password)
            .Build();
        var subscriptions = new MqttClientSubscribeOptionsBuilder()
            .WithTopicFilter(ControlResponseTopic, MqttQualityOfServiceLevel.AtLeastOnce)
            // Les connexions refusées, pour l'aide au branchement : ce n'est qu'une aide, perdre une ligne est sans gravité.
            .WithTopicFilter(MosquittoLog.Topic, MqttQualityOfServiceLevel.AtMostOnce);
        foreach (var filter in topics.ServerSubscriptions)
            subscriptions.WithTopicFilter(filter, MqttQualityOfServiceLevel.AtLeastOnce);

        try
        {
            while (true)
            {
                await _connecting.ExecuteAsync(
                    async token => await ConnectAsync(options, subscriptions.Build(), token), stop);
                logger.LogInformation("Relié au serveur MQTT {Host}:{Port}", settings.Host, settings.Port);
                while (_client.IsConnected) await Task.Delay(500, stop);
                _ready = false;
                logger.LogWarning("Liaison MQTT perdue");
            }
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
    }

    private async Task ConnectAsync(MqttClientOptions options, MqttClientSubscribeOptions subscriptions, CancellationToken stop)
    {
        // Un essai précédent a pu s'arrêter au milieu : on recommence tout.
        if (_client.IsConnected) await _client.DisconnectAsync(cancellationToken: stop);

        var connected = await _client.ConnectAsync(options, stop);
        if (connected.ResultCode != MqttClientConnectResultCode.Success)
            throw new InvalidOperationException($"connexion refusée ({connected.ResultCode})");
        // On ne sait plus qui est en ligne : les messages d'état conservés vont le redire.
        await MarkAllOfflineAsync(stop);
        var subscribed = await _client.SubscribeAsync(subscriptions, stop);
        if (subscribed.Items.Any(i => i.ResultCode > MqttClientSubscribeResultCode.GrantedQoS2))
            throw new InvalidOperationException("abonnement refusé");

        if (await AllowSelfAsync(stop))
        {
            // Mosquitto coupe un client dont les droits changent : on revient aussitôt.
            await ConnectAsync(options, subscriptions, stop);
            return;
        }
        _ready = true;
    }

    /// <summary>Le compte créé avec Mosquitto gère les accès et lit tout, mais n'écrit rien : on lui ajoute ce droit.</summary>
    /// <returns>Vrai si le droit vient d'être ajouté : au premier démarrage seulement.</returns>
    private async Task<bool> AllowSelfAsync(CancellationToken stop)
    {
        var role = $"server-{settings.Root}";
        // Déjà fait lors d'un démarrage précédent : Mosquitto répond par une erreur.
        var errors = await SendControlAsync([DeviceAccess.Role(role, [("publishClientSend", topics.ServerPublications)])], stop);
        if (errors.Length > 0) return false;
        try
        {
            await SendControlAsync([new() { ["command"] = "addClientRole", ["username"] = settings.Username, ["rolename"] = role }], stop);
        }
        catch (ServiceUnavailableException) { /* la coupure est arrivée avant la réponse */ }
        return true;
    }

    private async Task MarkAllOfflineAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Devices.IgnoreQueryFilters()
            // Un capteur du commerce ne passe pas par Mosquitto : rien ne redirait qu'il est là.
            .Where(d => d.Online && !d.Bought).ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, false), stop);
    }

    private async Task StoreAsync(ChannelReader<Incoming> queue, int maxBatch, CancellationToken stop)
    {
        var batch = new List<Incoming>(maxBatch);
        try
        {
            while (await queue.WaitToReadAsync(stop))
            {
                batch.Clear();
                while (batch.Count < maxBatch && queue.TryRead(out var message)) batch.Add(message);
                var startedAt = Stopwatch.GetTimestamp();
                await store.StoreAsync(batch, PublishAsync, stop);
                metrics.BatchStored(startedAt);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
