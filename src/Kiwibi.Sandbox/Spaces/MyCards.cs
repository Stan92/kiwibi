using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Microsoft.AspNetCore.SignalR;
using MQTTnet;
using MQTTnet.Protocol;

namespace Kiwibi.Sandbox.Spaces;

/// <summary>
/// Une ligne du journal de « Ma carte ». <paramref name="Kind"/> : telemetry, event, photo, status, contract,
/// elements (envoyés par la carte), command (envoyé par Kiwibi), reply (sa réponse), ack (accusé de Kiwibi),
/// unreadable (chiffré avec une autre clé, ou pas chiffré). <paramref name="Problem"/> : la raison pour laquelle
/// Kiwibi refuse ce message, telle que ses lecteurs la donnent, sinon null. <paramref name="Counts"/> : pour un
/// contrat lu, ses mesures, événements et ordres.
/// </summary>
public sealed record JournalLine(DateTimeOffset At, string Kind, bool FromCard, string Text, string? Problem, int[]? Counts = null);

/// <summary>
/// Écoute, avec le compte Mosquitto du bac à sable (lecture seule, ouvert par Kiwibi espace par espace), les adresses
/// des « Ma carte » ; déchiffre chaque message avec sa clé et le vérifie avec les règles de Kiwibi. Le journal reste
/// en mémoire : il ne survit pas à un redémarrage, comme l'état des cartes virtuelles.
/// </summary>
public sealed class MyCards(SandboxOptions options, IHubContext<SpaceHub> hub, ILogger<MyCards> logger) : BackgroundService
{
    public const int Kept = 40;
    private const int MaxText = 300;
    /// <summary>Le texte tel que la carte l'a écrit, sans « \u002B » à la place d'un « + ».</summary>
    private static readonly JsonSerializerOptions Shown = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Topics _topics = new(options.Broker.Root);
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly ConcurrentDictionary<string, (Guid Space, byte[] Secret)> _cards = new();
    private readonly ConcurrentDictionary<Guid, LinkedList<JournalLine>> _journals = new();

    public string IdOf(Guid space) => DemoCards.Id(options.Secret, space, DemoCards.MyCard);

    public IReadOnlyList<JournalLine> Journal(Guid space)
    {
        if (!_journals.TryGetValue(space, out var lines)) return [];
        lock (lines) return [.. lines];
    }

    public async Task WatchAsync(Guid space, CancellationToken stop)
    {
        var id = IdOf(space);
        _cards[id] = (space, DeviceKey.Secret(DemoCards.Key(options.Secret, space, DemoCards.MyCard)));
        _journals.TryAdd(space, new());
        if (_client.IsConnected) await SubscribeAsync([id], stop);
    }

    public async Task ForgetAsync(Guid space)
    {
        var id = IdOf(space);
        _cards.TryRemove(id, out _);
        _journals.TryRemove(space, out _);
        if (_client.IsConnected)
            try { await _client.UnsubscribeAsync(_topics.All(id)); } catch (Exception e) when (e is not OperationCanceledException) { }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        _client.ApplicationMessageReceivedAsync += OnMessageAsync;
        // Mosquitto coupe ce compte chaque fois que Kiwibi change ses droits (un espace de plus) : on revient aussitôt.
        while (!stop.IsCancellationRequested)
        {
            if (!_client.IsConnected)
                try
                {
                    var builder = new MqttClientOptionsBuilder().WithTcpServer(options.Broker.Host, options.Broker.Port)
                        .WithClientId($"{DemoCards.WatcherName(options.Broker.Root)}-{Guid.NewGuid():N}"[..23])
                        .WithCredentials(DemoCards.WatcherName(options.Broker.Root), DemoCards.WatcherPassword(options.Secret))
                        .WithKeepAlivePeriod(TimeSpan.FromSeconds(30));
                    if (options.Broker.Tls) builder = builder.WithTlsOptions(tls => tls.UseTls());
                    await _client.ConnectAsync(builder.Build(), stop);
                    await SubscribeAsync([.. _cards.Keys], stop);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Avant le premier espace, Kiwibi n'a pas encore créé ce compte : rien d'anormal.
                    logger.LogDebug("Journal de « Ma carte » pas encore relié : {Reason}", e.Message);
                }
            await Task.Delay(_client.IsConnected ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(5), stop);
        }
    }

    private async Task SubscribeAsync(string[] ids, CancellationToken stop)
    {
        if (ids.Length == 0) return;
        var subscriptions = new MqttClientSubscribeOptionsBuilder();
        foreach (var id in ids) subscriptions.WithTopicFilter(_topics.All(id), MqttQualityOfServiceLevel.AtMostOnce);
        await _client.SubscribeAsync(subscriptions.Build(), stop);
    }

    private async Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        var name = args.ApplicationMessage.Topic;
        if (_topics.Parse(name) is not { } topic || !_cards.TryGetValue(topic.DeviceId, out var card)) return;
        var payload = args.ApplicationMessage.Payload.ToArray();
        // Un message gardé que l'on efface (contrat, état) : rien à montrer.
        if (payload.Length == 0) return;
        var line = MessageSeal.Open(card.Secret, name, payload) is { } open
            ? Describe(topic, open, DateTimeOffset.UtcNow)
            : new JournalLine(DateTimeOffset.UtcNow, "unreadable", true, "", null);
        Add(card.Space, line);
        await hub.Clients.Group(SpaceHub.Group(card.Space)).SendAsync("journal", line);
    }

    /// <summary>Ce que dit le message, et ce que Kiwibi en refuse : les mêmes lecteurs que Kiwibi.</summary>
    public static JournalLine Describe(Topic topic, byte[] payload, DateTimeOffset at)
    {
        var text = Compact(payload);
        string? problem = topic.Kind switch
        {
            MessageKind.Telemetry => DeviceMessages.ReadTelemetry(payload).Error,
            MessageKind.Event => DeviceMessages.ReadReport(payload).Error,
            MessageKind.Photo => DeviceMessages.ReadPhoto(payload).Error,
            MessageKind.Status => DeviceMessages.ReadStatus(payload).Error,
            MessageKind.Reply => DeviceMessages.ReadReply(payload).Error,
            MessageKind.Elements => Elements.Read(payload).Error,
            MessageKind.Contract => DeviceContract.Read(payload).Error,
            _ => null,
        };
        int[]? counts = null;
        if (topic.Kind == MessageKind.Contract && problem is null && DeviceContract.Read(payload).Value is { } contract)
        {
            text = $"{contract.Name} ({contract.Model})";
            counts = [contract.Signals.Count(s => s.Kind == SignalKind.Measure), contract.Signals.Count(s => s.Kind != SignalKind.Measure), contract.Orders.Length];
        }
        // Une photo : la taille seulement, pas l'image.
        if (topic.Kind == MessageKind.Photo) text = $"{payload.Length / 1024} KB";
        var fromCard = topic.Kind is not (MessageKind.Command or MessageKind.Ack);
        return new JournalLine(at, Code(topic.Kind), fromCard, text, problem, counts);
    }

    private static string Code(MessageKind kind) => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());

    private static string Compact(byte[] payload)
    {
        string text;
        try { text = JsonSerializer.Serialize(JsonDocument.Parse(payload).RootElement, Shown); }
        catch (JsonException) { text = Encoding.UTF8.GetString(payload); }
        return text.Length > MaxText ? text[..MaxText] + "…" : text;
    }

    private void Add(Guid space, JournalLine line)
    {
        if (!_journals.TryGetValue(space, out var lines)) return;
        lock (lines)
        {
            lines.AddFirst(line);
            while (lines.Count > Kept) lines.RemoveLast();
        }
    }

    public override async Task StopAsync(CancellationToken stop)
    {
        await base.StopAsync(stop);
        // Mosquitto peut couper au même instant, et le client se fermer sous nos pieds : on part de toute façon.
        try { if (_client.IsConnected) await _client.DisconnectAsync(); }
        catch (Exception e) when (e is not OperationCanceledException) { }
        _client.Dispose();
    }
}
