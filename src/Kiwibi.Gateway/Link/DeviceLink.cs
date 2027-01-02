using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    private const int MaxRemembered = 200;
    private static readonly TimeSpan ResendAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);

    /// <param name="Id">Il suit l'heure : le plus petit est le plus ancien.</param>
    private sealed record Waiting(string Id, string Topic, byte[] Message)
    {
        [JsonIgnore] public DateTimeOffset SentAt { get; set; }
    }

    private readonly ConnectionCode _code;
    private readonly byte[] _secret;
    private (byte[] Text, string[] Orders) _contract;
    private byte[]? _elements;
    private readonly string _version;
    private readonly ILogger _log;
    private readonly Topics _topics;
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly MqttClientOptions _options;
    private readonly ConcurrentDictionary<string, Waiting> _waiting = [];
    /// <summary>Par ordre : sa réponse, ou null s'il est en train de s'exécuter.</summary>
    private readonly Dictionary<string, Reply?> _executed = [];
    private readonly Queue<string> _remembered = [];
    private string? _lastFailure;
    /// <summary>Quand la file a été écrite sur le disque. Null : rien n'y est.</summary>
    private DateTimeOffset? _savedAt;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

    public DeviceLink(ConnectionCode code, string contract, string version, ILogger log)
    {
        (_code, _version, _log) = (code, version, log);
        _contract = Read(contract);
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

    private static (byte[], string[]) Read(string contract)
    {
        var text = Encoding.UTF8.GetBytes(contract);
        return (text, [.. (DeviceContract.Read(text).Value ?? throw new ArgumentException("contrat illisible", nameof(contract))).Orders.Select(o => o.Code)]);
    }

    /// <summary>Les envois gardés pendant une coupure : au-delà, les plus anciens sont perdus.</summary>
    public int MaxWaiting { get; init; } = 20;
    /// <summary>Où les garder aussi, pour qu'ils survivent à une coupure de courant pendant la coupure d'Internet. Null : en mémoire seulement.</summary>
    public string? WaitingFile { get; init; }
    /// <summary>Ce qui répond à une question de Kiwibi, en prenant son temps. Null : ce n'en est pas une, voir <see cref="Obey"/>.</summary>
    public Func<CommandMessage, Task<Reply>?> Answer { get; set; } = _ => null;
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
        LoadWaiting();
        try
        {
            do
            {
                try { await KeepAsync(stop); }
                catch (Exception e) when (!stop.IsCancellationRequested) { Fail(e); }
                SaveWaiting(SaveEvery);
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* arrêt demandé */ }
        finally { SaveWaiting(TimeSpan.Zero); }
    }

    private void LoadWaiting()
    {
        if (WaitingFile is null || !File.Exists(WaitingFile)) return;
        try
        {
            foreach (var one in JsonSerializer.Deserialize<Waiting[]>(File.ReadAllText(WaitingFile)) ?? []) _waiting.TryAdd(one.Id, one);
            _savedAt = DateTimeOffset.UtcNow;
        }
        catch (JsonException) { _log.LogWarning("Les mesures gardées pendant la dernière coupure sont illisibles"); }
    }

    /// <summary>La mémoire d'un petit ordinateur s'use : rien n'est écrit tant que les envois passent, et peu souvent sinon.</summary>
    private void SaveWaiting(TimeSpan every)
    {
        if (WaitingFile is null || DateTimeOffset.UtcNow - (_savedAt ?? _startedAt) < every) return;
        try
        {
            if (_waiting.IsEmpty)
            {
                if (_savedAt is not null) File.Delete(WaitingFile);
                _savedAt = null;
            }
            else if (every == TimeSpan.Zero || !_client.IsConnected)
            {
                KeptFile.Write(WaitingFile, JsonSerializer.Serialize(_waiting.Values.OrderBy(w => w.Id, StringComparer.Ordinal)));
                _savedAt = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(e); }
    }

    /// <summary>Un événement, avec son image s'il en a une. Hors ligne, il attend en mémoire.</summary>
    public Task SendAsync(string type, IReadOnlyDictionary<string, string> data, byte[]? jpeg)
    {
        var report = new Report(NewId(), DateTimeOffset.UtcNow, type, data) { Jpeg = jpeg };
        return QueueAsync(report.Jpeg.IsEmpty
            ? new(report.Id, _topics.Event(_code.DeviceId), Json(report))
            : new(report.Id, _topics.Photo(_code.DeviceId), DeviceMessages.WritePhoto(report)));
    }

    /// <summary>Des mesures, à l'heure où elles ont été prises.</summary>
    public Task SendAsync(IReadOnlyDictionary<string, double> values, DateTimeOffset at)
    {
        var measured = new Telemetry(NewId(), at, values);
        return QueueAsync(new(measured.Id, _topics.Telemetry(_code.DeviceId), Json(measured)));
    }

    /// <summary>L'état du moment de ses éléments. Hors ligne, seul le dernier partira.</summary>
    public async Task SetAsync(IReadOnlyList<Element> elements, CancellationToken stop)
    {
        _elements = Json(elements);
        if (_client.IsConnected) await PublishAsync(_topics.Elements(_code.DeviceId), _elements, true, stop);
    }

    /// <summary>Remplace ce que l'appareil annonce de lui-même, sans couper sa liaison.</summary>
    public async Task DescribeAsync(string contract, CancellationToken stop)
    {
        _contract = Read(contract);
        if (!_client.IsConnected) return;
        await PublishAsync(_topics.Contract(_code.DeviceId), _contract.Text, true, stop);
        await PublishStatusAsync(stop);
    }

    private static string NewId() => Guid.CreateVersion7().ToString("N");

    private async Task QueueAsync(Waiting one)
    {
        _waiting[one.Id] = one;
        while (_waiting.Count > MaxWaiting && _waiting.Keys.Min(StringComparer.Ordinal) is { } oldest) _waiting.TryRemove(oldest, out _);
        if (!_client.IsConnected) return;
        try { await SendAsync(one, default); }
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
        foreach (var one in _waiting.Values.Where(w => back || DateTimeOffset.UtcNow - w.SentAt > ResendAfter).OrderBy(w => w.Id, StringComparer.Ordinal))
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
        await PublishAsync(_topics.Contract(_code.DeviceId), _contract.Text, true, stop);
        await PublishStatusAsync(stop);
        if (_elements is { } elements) await PublishAsync(_topics.Elements(_code.DeviceId), elements, true, stop);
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
        Reply? reply;
        bool known;
        lock (_executed) known = _executed.TryGetValue(id, out reply);
        if (known && reply is null) return;   // reçu deux fois, et pas encore fini : il répondra
        if (reply is null)
        {
            if (command.ExpiresAt < DateTimeOffset.UtcNow) return;
            Remember(id, null);
            if (Answer(command) is { } slow)
            {
                // À part : la liaison ne lit rien d'autre tant que ce traitement dure.
                _ = Task.Run(() => AnswerAsync(id, slow));
                return;
            }
            try { reply = Obey(command); }
            catch (Exception e)
            {
                _log.LogError(e, "L'ordre « {Order} » a échoué", command.Type);
                reply = new Reply(false, "erreur de la passerelle");
            }
            Remember(id, reply);
        }
        await ReplyAsync(id, reply);
        await PublishStatusAsync(default);
    }

    private void Remember(string id, Reply? reply)
    {
        lock (_executed)
        {
            if (_executed.TryAdd(id, reply)) _remembered.Enqueue(id);
            else _executed[id] = reply;
            if (_remembered.Count > MaxRemembered) _executed.Remove(_remembered.Dequeue());
        }
    }

    private async Task AnswerAsync(string id, Task<Reply> slow)
    {
        Reply reply;
        try { reply = await slow; }
        catch (Exception e)
        {
            _log.LogError(e, "Une question de Kiwibi est restée sans réponse");
            reply = new Reply(false, "erreur de la passerelle");
        }
        Remember(id, reply);
        // Coupée à cet instant, la réponse repartira si Kiwibi redonne cet ordre.
        try { if (_client.IsConnected) await ReplyAsync(id, reply); }
        catch (Exception e) { Fail(e); }
    }

    private Task ReplyAsync(string id, Reply reply) => PublishAsync(_topics.Reply(_code.DeviceId, id),
        Json(new { status = reply.Ok ? "done" : "failed", error = reply.Error, data = reply.Data }), false, default);

    private Task SendAsync(Waiting one, CancellationToken stop)
    {
        one.SentAt = DateTimeOffset.UtcNow;
        return PublishAsync(one.Topic, one.Message, false, stop);
    }

    private Task PublishStatusAsync(CancellationToken stop) => PublishAsync(_topics.Status(_code.DeviceId), Json(new
    {
        online = true, version = _version, capabilities = (string[])[.. _contract.Orders, .. Skills], state = State(), contract = DeviceContract.Format,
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
