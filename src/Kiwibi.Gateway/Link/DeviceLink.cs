using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Kiwibi.Core;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using MQTTnet;
using MQTTnet.Protocol;

namespace Kiwibi.Gateway.Link;

/// <summary>
/// Un appareil relié à Kiwibi, comme une carte avec le SDK : il se décrit, annonce son état, garde chaque envoi jusqu'à
/// l'accusé « rangé » et n'exécute un ordre qu'une fois. Se reconnecte seul.
/// </summary>
public sealed class DeviceLink : IAsyncDisposable
{
    /// <summary>Les envois gardés pendant une coupure : au-delà, les plus anciens sont perdus.</summary>
    private const int MaxWaiting = 20;
    private const int MaxRemembered = 200;
    private static readonly TimeSpan ResendAfter = TimeSpan.FromSeconds(15);

    private sealed record Waiting(Report Report)
    {
        public DateTimeOffset SentAt { get; set; }
    }

    private readonly ConnectionCode _code;
    private readonly byte[] _secret, _contract;
    private readonly string[] _orders;
    private readonly string _version;
    private readonly ILogger _log;
    private readonly Topics _topics;
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly MqttClientOptions _options;
    private readonly ConcurrentDictionary<string, Waiting> _waiting = [];
    private readonly Dictionary<string, Reply> _executed = [];
    private readonly Queue<string> _remembered = [];
    private string? _lastFailure;

    public DeviceLink(ConnectionCode code, string contract, string version, ILogger log)
    {
        (_code, _version, _log) = (code, version, log);
        _contract = Encoding.UTF8.GetBytes(contract);
        _orders = [.. (DeviceContract.Read(_contract).Value ?? throw new ArgumentException("contrat illisible", nameof(contract))).Orders.Select(o => o.Code)];
        _secret = DeviceKey.Secret(code.Key);
        _topics = new Topics(code.Root);
        var trust = new ServerTrust(code);
        _options = new MqttClientOptionsBuilder()
            .WithTcpServer(code.Host, code.Port)
            .WithClientId(code.DeviceId)
            .WithCredentials(code.DeviceId, DeviceKey.Password(code.Key))
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .WithTlsOptions(tls =>
            {
                tls.UseTls();
                if (trust.HasOwnAuthority) tls.WithCertificateValidationHandler(context => trust.Accepts(context.Certificate, context.SslPolicyErrors));
            })
            // Publié par le serveur lui-même si ce programme disparaît sans prévenir.
            .WithWillTopic(_topics.Status(code.DeviceId))
            .WithWillPayload(Close(_topics.Status(code.DeviceId), new { online = false }))
            .WithWillRetain()
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
        _client.ApplicationMessageReceivedAsync += OnMessageAsync;
    }

    /// <summary>Ce qui exécute un ordre. Doit rendre la main vite.</summary>
    public Func<CommandMessage, Reply> Obey { get; set; } = _ => new Reply(false, "ordre inconnu");
    /// <summary>Les réglages à montrer dans Kiwibi.</summary>
    public Func<IReadOnlyDictionary<string, string>> State { get; set; } = () => new Dictionary<string, string>();
    /// <summary>Ce que l'appareil sait faire pour Kiwibi lui-même, sans le proposer parmi ses commandes.</summary>
    public string[] Skills { get; init; } = [];
    /// <summary>Faux : le matériel ne répond plus, et l'appareil doit apparaître hors ligne.</summary>
    public bool Present { get; set; }
    public bool IsConnected => _client.IsConnected;

    /// <summary>Tient la liaison jusqu'à l'arrêt.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            do
            {
                try { await KeepAsync(stop); }
                catch (Exception e) when (!stop.IsCancellationRequested) { Fail(e); }
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* arrêt demandé */ }
    }

    /// <summary>Un événement, avec son image s'il en a une. Hors ligne, il attend en mémoire.</summary>
    public async Task SendAsync(string type, IReadOnlyDictionary<string, string> data, byte[]? jpeg)
    {
        var report = new Report(Guid.CreateVersion7().ToString("N"), DateTimeOffset.UtcNow, type, data) { Jpeg = jpeg };
        _waiting[report.Id] = new Waiting(report);
        // L'identifiant suit l'heure : le plus petit est le plus ancien.
        while (_waiting.Count > MaxWaiting && _waiting.Keys.Min() is { } oldest) _waiting.TryRemove(oldest, out _);
        if (!_client.IsConnected) return;
        try { await SendAsync(_waiting.GetValueOrDefault(report.Id), default); }
        catch (Exception e) { Fail(e); }   // il repartira à la reconnexion
    }

    /// <summary>À appeler quand un réglage a changé sans ordre.</summary>
    public Task AnnounceAsync(CancellationToken stop = default) => _client.IsConnected ? PublishStatusAsync(stop) : Task.CompletedTask;

    private async Task KeepAsync(CancellationToken stop)
    {
        if (!Present)
        {
            await LeaveAsync();
            return;
        }
        var back = !_client.IsConnected;
        if (back) await ConnectAsync(stop);
        foreach (var one in _waiting.Values.Where(w => back || DateTimeOffset.UtcNow - w.SentAt > ResendAfter).OrderBy(w => w.Report.Id, StringComparer.Ordinal))
            await SendAsync(one, stop);
    }

    private async Task ConnectAsync(CancellationToken stop)
    {
        var connected = await _client.ConnectAsync(_options, stop);
        if (connected.ResultCode != MqttClientConnectResultCode.Success)
            throw new InvalidOperationException($"Kiwibi refuse la connexion ({connected.ResultCode})");
        var subscriptions = new MqttClientSubscribeOptionsBuilder();
        foreach (var filter in _topics.DeviceSubscriptions(_code.DeviceId)) subscriptions.WithTopicFilter(filter, MqttQualityOfServiceLevel.AtLeastOnce);
        await _client.SubscribeAsync(subscriptions.Build(), stop);
        await PublishAsync(_topics.Contract(_code.DeviceId), _contract, true, stop);
        await PublishStatusAsync(stop);
        _lastFailure = null;
        _log.LogInformation("Relié à Kiwibi ({Device})", _code.ToString());
    }

    private async Task LeaveAsync()
    {
        if (!_client.IsConnected) return;
        await PublishAsync(_topics.Status(_code.DeviceId), Json(new { online = false }), true, default);
        await _client.DisconnectAsync();
    }

    private async Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        var address = args.ApplicationMessage.Topic;
        if (_topics.Parse(address) is not { Id: { } id } topic) return;
        if (MessageSeal.Open(_secret, address, args.ApplicationMessage.Payload.ToArray()) is not { } payload)
        {
            _log.LogWarning("Message ignoré : il n'est pas chiffré avec la clé de cet appareil");
            return;
        }
        try
        {
            if (topic.Kind == MessageKind.Ack)
            {
                _waiting.TryRemove(id, out _);
                if (JsonSerializer.Deserialize<Ack>(payload, DeviceMessages.Json) is { IsStored: false } refused)
                    _log.LogWarning("Envoi refusé par Kiwibi : {Reason}", refused.Reason);
            }
            else if (topic.Kind == MessageKind.Command && JsonSerializer.Deserialize<CommandMessage>(payload, DeviceMessages.Json) is { } command)
                await ObeyAsync(id, command);
        }
        catch (JsonException) { _log.LogWarning("Message de Kiwibi illisible"); }
    }

    private async Task ObeyAsync(string id, CommandMessage command)
    {
        // Déjà exécuté, la réponse s'était perdue : on répond de nouveau, sans recommencer.
        if (!_executed.TryGetValue(id, out var reply))
        {
            if (command.ExpiresAt < DateTimeOffset.UtcNow) return;
            try { reply = Obey(command); }
            catch (Exception e)
            {
                _log.LogError(e, "L'ordre « {Order} » a échoué", command.Type);
                reply = new Reply(false, "erreur de la passerelle");
            }
            _executed[id] = reply;
            _remembered.Enqueue(id);
            if (_remembered.Count > MaxRemembered) _executed.Remove(_remembered.Dequeue());
        }
        await PublishAsync(_topics.Reply(_code.DeviceId, id), Json(new { status = reply.Ok ? "done" : "failed", error = reply.Error }), false, default);
        await PublishStatusAsync(default);
    }

    private Task SendAsync(Waiting? one, CancellationToken stop)
    {
        if (one is null) return Task.CompletedTask;
        one.SentAt = DateTimeOffset.UtcNow;
        return one.Report.Jpeg.IsEmpty
            ? PublishAsync(_topics.Event(_code.DeviceId), Json(one.Report), false, stop)
            : PublishAsync(_topics.Photo(_code.DeviceId), DeviceMessages.WritePhoto(one.Report), false, stop);
    }

    private Task PublishStatusAsync(CancellationToken stop) => PublishAsync(_topics.Status(_code.DeviceId), Json(new
    {
        online = true, version = _version, capabilities = (string[])[.. _orders, .. Skills], state = State(), contract = DeviceContract.Format,
    }), true, stop);

    private Task PublishAsync(string topic, byte[] message, bool retain, CancellationToken stop) =>
        _client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(MessageSeal.Close(_secret, topic, message))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(retain)
            .Build(), stop);

    private byte[] Close(string topic, object message) => MessageSeal.Close(_secret, topic, Json(message));

    private static byte[] Json(object message) => JsonSerializer.SerializeToUtf8Bytes(message, DeviceMessages.Json);

    /// <summary>La même panne n'est écrite qu'une fois au journal.</summary>
    private void Fail(Exception error)
    {
        var reason = error.InnerException?.Message ?? error.Message;
        if (reason == _lastFailure) return;
        _lastFailure = reason;
        _log.LogWarning("Liaison avec Kiwibi impossible : {Reason}", reason);
    }

    public async ValueTask DisposeAsync()
    {
        try { await LeaveAsync(); }
        catch (Exception) { /* le serveur est déjà parti */ }
        _client.Dispose();
    }
}
