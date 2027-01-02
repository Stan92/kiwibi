using System.Buffers;
using System.Collections.Concurrent;
using System.Text.Json;
using Kiwibi.Core;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using MQTTnet;
using MQTTnet.Protocol;

namespace Kiwibi.Simulator;

/// <summary>
/// Se comporte comme une vraie carte : elle garde chaque mesure jusqu'à l'accusé « rangé », n'exécute un
/// ordre qu'une fois et annonce son état.
/// </summary>
public sealed class SimulatedDevice(string id, string key, string host, int port, string root = "kiwibi") : IAsyncDisposable
{
    public string Id => id;
    private static readonly string[] Capabilities = ["notify", "drawing", "switch", "take_photo", "reboot", Order.Unlink];

    /// <summary>Une porte, dessinée : ce que « voit » la caméra.</summary>
    private static readonly byte[] Picture = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDABcQERQRDhcUEhQaGBcbIjklIh8fIkYyNSk5UkhXVVFIUE5bZoNvW2F8Yk5QcptzfIeLkpSSWG2grJ+OqoOPko3/"
        + "2wBDARgaGiIeIkMlJUONXlBejY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY3/wAARCAB4AKADASIAAhEBAxEB/8QA"
        + "GAABAQEBAQAAAAAAAAAAAAAAAAQFAwH/xAAtEAEAAQIDBAoDAQEAAAAAAAAAAQIDBRGRBBIUUhMxNENRU3KBksEhQbEicf/EABgBAQEBAQEAAAAAAAAAAAAA"
        + "AAACAwEE/8QAGREBAAMBAQAAAAAAAAAAAAAAAAECEhEx/9oADAMBAAIRAxEAPwC0BozAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABFiVyujo9yuqnPPPKcvBD09"
        + "7za/lKZvyeLinY62xidPe82v5SdPe82v5S5t3EtsYnT3vNr+UqsPu3K79UV11VRu9Uzn+4Iv2XJpyGiAtAAAAAAAAAAAACDFO69/pntDFO69/pnsbet6eACV"
        + "CzDO0Veif7CNZhnaKvRP9hVfU28aYDZgAAAAAAAAAAAAgxTuvf6Z7QxTuvf6Z7G3rengAlT2mmquqKaKZqqnqiIzlXhsTTtVcVRMTFMxMT+vzDlse0zsl7pI"
        + "pirOMpjPJTst6doxC5dmIjep6o/XUV7pNvF4D0MAAAAAAAAAAAAEGKd17/TPaGKd17/TPY29b08AEqFmGdoq9E/2EazDO0Veif7Cq+pt40wGzBPxtvlr0g42"
        + "3y16QgGO5bYhfxtvlr0g423y16QgDcmIX8bb5a9IONt8tekIA3JiF/G2+WvSDjbfLXpCANyYhfxtvlr0g423y16QgDcmIX8bb5a9IONt8tekIA3JiHTbr0X9"
        + "zcpq/wA555x/xJu1eE6O4mZ6qI44btXhOhu1eE6O4OuG7V4Too2K5Fm9NVcVZTTl+IeBE8cmOr+Nt8tekHG2+WvSEArcpxAAhYAAAAAAAAAAAAAAAAAAAAAA"
        + "AAAAAAAAAAAAAAAD/9k=");

    private readonly byte[] _secret = DeviceKey.Secret(key);
    private readonly Topics _topics = new(root);
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly ConcurrentDictionary<string, Telemetry> _waiting = [];
    private readonly ConcurrentDictionary<string, Reply> _executed = [];
    private string _switch = "off";
    private bool _listening;

    public Action<string> Log { get; init; } = _ => { };
    /// <summary>La version de son programme, annoncée dans son état.</summary>
    public string Version { get; init; } = "1.0.0";
    /// <summary>Vrai : elle n'annonce que les ordres de son contrat, comme une vraie carte (cartes de démonstration).</summary>
    public bool OnlyDescribed { get; init; }
    /// <summary>Ce qu'elle annonce en plus : des ordres du vocabulaire commun (« reboot », « unlink »), ou le direct.</summary>
    public IReadOnlyList<string> Common { get; init; } = [];
    /// <summary>Vrai : liaison chiffrée par TLS, comme vers le Mosquitto en ligne.</summary>
    public bool Tls { get; init; }
    public TimeSpan RebootTime { get; init; } = TimeSpan.FromSeconds(4);
    /// <summary>
    /// Son contrat, en JSON : ce qu'elle décrit elle-même à Kiwibi. Publié à chaque connexion. Ses ordres à un seul
    /// paramètre « value » sont des réglages : la carte les retient et les annonce dans son état.
    /// </summary>
    public string? Contract { get; set; }
    /// <summary>Vrai : la photo demandée arrive comme une détection de personne, pour essayer ce qu'on peut en dire.</summary>
    public bool SeesPerson { get; set; }
    private readonly ConcurrentDictionary<string, string> _settings = [];

    /// <summary>Ses réglages au démarrage, annoncés dès la première connexion : Kiwibi connaît ainsi leur valeur.</summary>
    public IReadOnlyDictionary<string, string> Starting
    {
        init { foreach (var (code, setting) in value) _settings[code] = setting; }
    }

    /// <summary>Chaque ordre traité : son type, ses données, et s'il a réussi (fiches du bac à sable).</summary>
    public event Action<string, IReadOnlyDictionary<string, string>, bool>? Obeyed;

    /// <summary>Les réglages reçus et retenus, tels qu'elle les annonce dans son état.</summary>
    public IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>(_settings);

    /// <summary>Ses ampoules en ce moment.</summary>
    public Element[] CurrentElements
    {
        get { lock (Elements) return [.. Elements]; }
    }

    /// <summary>
    /// Ses ampoules, si son contrat déclare une sorte d'éléments : deux de la première sorte, l'une injoignable. Leurs
    /// ordres répondent plus tard, comme sur une vraie passerelle : une fois l'ampoule jointe, ou jamais pour l'injoignable.
    /// </summary>
    public List<Element> Elements { get; } = [];
    /// <summary>La marque et le modèle que donnent ses éléments, comme des capteurs Zigbee. Null : ils n'en disent rien.</summary>
    public (string Maker, string Model)? Sensor { get; set; }
    /// <summary>Sa puce et ce qui a compilé son programme, comme le SDK 0.11.0. Null : elle n'en dit rien.</summary>
    public DeviceHardware? Hardware { get; set; }
    /// <summary>Le temps qu'un ordre met à joindre une ampoule.</summary>
    public TimeSpan ElementDelay { get; init; } = TimeSpan.FromSeconds(1);
    private string? ElementKind => Contract is null ? null
        : JsonDocument.Parse(Contract).RootElement.TryGetProperty("elements", out var kinds) && kinds.GetArrayLength() > 0
            ? kinds[0].GetProperty("kind").GetString() : null;

    /// <summary>L'état de son premier élément : ce que son contrat en décrit (le premier choix, 85, « off »), ou celui d'une ampoule.</summary>
    private Dictionary<string, string> FirstState => DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(Contract ?? "")).Value?.Kinds?[0].States is { } states
        ? states.ToDictionary(s => s.Code, s => s.Kind switch
        {
            ParameterKind.Choice => s.Choices[0].Code, ParameterKind.Number => "85", ParameterKind.Switch => "off", _ => "exemple",
        })
        : new() { ["on"] = "on", ["brightness"] = "80", ["white"] = "2703" };

    private string[] Described => Contract is null ? [] : [.. JsonDocument.Parse(Contract).RootElement.GetProperty("orders")
        .EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object).Select(o => o.GetProperty("code").GetString()!)];

    /// <summary>Les mesures envoyées dont l'accusé n'est pas encore arrivé.</summary>
    public int WaitingCount => _waiting.Count;
    /// <summary>Le nombre d'ordres réellement exécutés.</summary>
    public int ExecutedCount => _executed.Count;
    public bool IsConnected => _client.IsConnected;

    public async Task ConnectAsync(CancellationToken stop = default)
    {
        if (!_listening) _client.ApplicationMessageReceivedAsync += OnMessageAsync;
        _listening = true;

        // La « dernière volonté » : le serveur MQTT la publie lui-même si la carte disparaît sans prévenir.
        var options = new MqttClientOptionsBuilder().WithTcpServer(host, port);
        if (Tls) options = options.WithTlsOptions(tls => tls.UseTls());
        var connected = await _client.ConnectAsync(options
            .WithClientId(id)
            .WithCredentials(id, DeviceKey.Password(key))
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(15))
            .WithWillTopic(_topics.Status(id))
            .WithWillPayload(MessageSeal.Close(_secret, _topics.Status(id), JsonSerializer.SerializeToUtf8Bytes(new { online = false })))
            .WithWillRetain()
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build(), stop);
        if (connected.ResultCode != MqttClientConnectResultCode.Success)
            throw new InvalidOperationException($"connexion refusée ({connected.ResultCode})");

        var subscriptions = new MqttClientSubscribeOptionsBuilder();
        foreach (var filter in _topics.DeviceSubscriptions(id))
            subscriptions.WithTopicFilter(filter, MqttQualityOfServiceLevel.AtLeastOnce);
        await _client.SubscribeAsync(subscriptions.Build(), stop);

        if (Contract is not null) await PublishAsync(_topics.Contract(id), System.Text.Encoding.UTF8.GetBytes(Contract), retain: true, stop);
        if (ElementKind is { } kind && Elements.Count == 0)
        {
            Elements.Add(new Element("a4c138963672c25b", kind, "Salon", true, FirstState));
            Elements.Add(new Element("0017880104abcd12", kind, "", false));
        }
        if (ElementKind is not null) await PublishElementsAsync(stop);
        await PublishStatusAsync(online: true, stop);
    }

    public async Task DisconnectAsync()
    {
        if (!_client.IsConnected) return;
        await PublishStatusAsync(online: false, default);
        await _client.DisconnectAsync();
    }

    /// <summary>Envoie une mesure. Hors ligne, elle est seulement gardée.</summary>
    public Task MeasureAsync(Dictionary<string, double> values, CancellationToken stop = default, DateTimeOffset? at = null)
    {
        var telemetry = new Telemetry(Guid.CreateVersion7().ToString("N"), at ?? DateTimeOffset.UtcNow, values);
        _waiting[telemetry.Id] = telemetry;
        return _client.IsConnected ? PublishAsync(_topics.Telemetry(id), telemetry, false, stop) : Task.CompletedTask;
    }

    /// <summary>Annonce quelque chose qui vient d'arriver : un mouvement, une alarme.</summary>
    public Task ReportAsync(string type, Dictionary<string, string>? data = null, string? messageId = null) => PublishAsync(
        _topics.Event(id), new Report(messageId ?? Guid.CreateVersion7().ToString("N"), DateTimeOffset.UtcNow, type, data ?? []), false, default);

    /// <summary>
    /// L'image que voit la caméra simulée pour un événement (« person », « motion », « snapshot ») : une porte dessinée,
    /// sauf si on lui en donne d'autres (les photos de la démonstration).
    /// </summary>
    public Func<string, byte[]> Pictures { get; init; } = _ => Picture;

    /// <summary>Un événement et l'image que voit la caméra simulée.</summary>
    public Task SnapshotAsync(string type, Dictionary<string, string> data) => PhotoAsync(type, data, Pictures(type));

    /// <summary>Un événement et son image.</summary>
    public Task PhotoAsync(string type, Dictionary<string, string> data, byte[] jpeg, string? messageId = null, DateTimeOffset? at = null) => PublishAsync(
        _topics.Photo(id), DeviceMessages.WritePhoto(new Report(messageId ?? Guid.CreateVersion7().ToString("N"), at ?? DateTimeOffset.UtcNow, type, data) { Jpeg = jpeg }), false, default);

    /// <summary>Renvoie, de la plus ancienne à la plus récente, les mesures restées sans accusé.</summary>
    public async Task ResendAsync(TimeSpan olderThan, CancellationToken stop = default)
    {
        foreach (var telemetry in _waiting.Values.Where(t => DateTimeOffset.UtcNow - t.At > olderThan).OrderBy(t => t.At))
        {
            if (!_client.IsConnected) return;
            await PublishAsync(_topics.Telemetry(id), telemetry, false, stop);
        }
    }

    private async Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        if (_topics.Parse(args.ApplicationMessage.Topic) is not { Id: { } messageId } topic) return;
        if (MessageSeal.Open(_secret, args.ApplicationMessage.Topic, args.ApplicationMessage.Payload.ToArray()) is not { } payload)
        {
            Log("message ignoré : pas chiffré avec la clé de cette carte");
            return;
        }

        if (topic.Kind == MessageKind.Ack)
        {
            // Rangée ou refusée, la mesure n'a plus à être envoyée.
            var ack = JsonSerializer.Deserialize<Ack>(payload, DeviceMessages.Json);
            _waiting.TryRemove(messageId, out _);
            if (ack is { IsStored: false }) Log($"mesure refusée : {ack.Reason}");
            return;
        }
        if (topic.Kind != MessageKind.Command
            || JsonSerializer.Deserialize<CommandMessage>(payload, DeviceMessages.Json) is not { } command) return;

        // Déjà exécuté : on répond de nouveau, sans recommencer.
        if (_executed.TryGetValue(messageId, out var previous))
        {
            await PublishAsync(_topics.Reply(id, messageId), ToWire(previous), false, default);
            return;
        }
        if (command.ExpiresAt < DateTimeOffset.UtcNow)
        {
            Log($"ordre « {command.Type} » ignoré : expiré");
            return;
        }

        // Un ordre d'ampoule : la réponse part quand l'ampoule a répondu.
        if (Kiwibi.Core.Catalog.Elements.Split(command.Type) is var (_, code))
        {
            _ = Task.Run(() => ObeyElementAsync(messageId, code, command));
            return;
        }
        var reply = Execute(command);
        _executed[messageId] = reply;
        Obeyed?.Invoke(command.Type, command.Data, reply.Ok);
        await PublishAsync(_topics.Reply(id, messageId), ToWire(reply), false, default);
        if (command.Type == "take_photo")
            await (SeesPerson ? SnapshotAsync("person", new() { ["score"] = "66" }) : SnapshotAsync("snapshot", []));
        if (command.Type == "switch" || Described.Contains(command.Type)) await PublishStatusAsync(online: true, default);
        // Hors de ce traitement : la carte ne peut pas attendre ici sa propre déconnexion.
        if (command.Type == "reboot") _ = Task.Run(RebootAsync);
        // Une vraie carte efface son code de connexion et ne revient plus.
        if (command.Type == Order.Unlink) _ = Task.Run(DisconnectAsync);
    }

    private Reply Execute(CommandMessage command)
    {
        switch (command.Type)
        {
            case "notify":
                Log($"message affiché : {command.Data.GetValueOrDefault("title")} {command.Data.GetValueOrDefault("text")}".Trim());
                return new Reply(true, null);
            case "drawing":
                Log($"dessin affiché : {command.Data.GetValueOrDefault("caption")}");
                return new Reply(true, null);
            case "switch":
                _switch = command.Data.GetValueOrDefault("state") == "on" ? "on" : "off";
                Log($"lampe : {_switch}");
                return new Reply(true, null);
            case "take_photo":
                Log("photo envoyée");
                return new Reply(true, null);
            case "reboot":
                Log("redémarrage…");
                return new Reply(true, null);
            case Order.Unlink:
                Log("code de connexion oublié");
                return new Reply(true, null);
            case var own when Described.Contains(own):
                if (command.Data.GetValueOrDefault("value") is { } value) _settings[own] = value;
                Log($"« {own} » exécuté");
                return new Reply(true, null);
            default:
                return new Reply(false, "ordre inconnu de cette carte");
        }
    }

    private async Task ObeyElementAsync(string messageId, string code, CommandMessage command)
    {
        var target = command.Data.GetValueOrDefault(Kiwibi.Core.Catalog.Elements.DataKey);
        // Renommer et retirer se font sans joindre l'ampoule ; le reste passe par la radio.
        if (code is not ("name" or "remove")) await Task.Delay(ElementDelay);
        Reply reply;
        lock (Elements)
        {
            var index = Elements.FindIndex(e => e.Id == target);
            var element = index < 0 ? null : Elements[index];
            if (element is null) reply = new Reply(false, "ampoule inconnue");
            else if (code == "remove")
            {
                Elements.RemoveAt(index);
                reply = new Reply(true, null);
            }
            else if (code == "name")
            {
                Elements[index] = element with { Name = command.Data.GetValueOrDefault("value") ?? "" };
                reply = new Reply(true, null);
            }
            else if (element.Reachable != true) reply = new Reply(false, "ampoule injoignable");
            else
            {
                var state = new Dictionary<string, string>(element.State ?? []) { [code] = command.Data.GetValueOrDefault("value") ?? "" };
                // Blanc ou couleur : un seul des deux est en vigueur.
                if (code == "white") state.Remove("color");
                if (code == "color") state.Remove("white");
                Elements[index] = element with { State = state };
                reply = new Reply(true, null);
            }
        }
        Log($"ampoule, « {code} » : {(reply.Ok ? "fait" : reply.Error)}");
        _executed[messageId] = reply;
        Obeyed?.Invoke(command.Type, command.Data, reply.Ok);
        try
        {
            if (reply.Ok) await PublishElementsAsync(default);
            await PublishAsync(_topics.Reply(id, messageId), ToWire(reply), false, default);
        }
        catch (Exception e) { Log($"réponse impossible : {e.Message}"); }
    }

    private readonly SemaphoreSlim _publishing = new(1, 1);

    /// <summary>
    /// La liste complète, conservée par Mosquitto. Une à la fois : deux ampoules réglées ensemble enverraient sinon
    /// l'ancienne liste après la nouvelle, et c'est elle qui resterait.
    /// </summary>
    public async Task PublishElementsAsync(CancellationToken stop)
    {
        await _publishing.WaitAsync(stop);
        try { await SendElementsAsync(stop); }
        finally { _publishing.Release(); }
    }

    private Task SendElementsAsync(CancellationToken stop)
    {
        Element[] all;
        lock (Elements) all = [.. Elements];
        // Ce que Kiwibi garde à part d'un élément : la marque et le modèle du capteur.
        var written = JsonSerializer.SerializeToNode(all, DeviceMessages.Json)!.AsArray();
        if (Sensor is { } sensor)
            foreach (var one in written) (one!["maker"], one["model"]) = (sensor.Maker, sensor.Model);
        return PublishAsync(_topics.Elements(id), written, retain: true, stop);
    }

    private async Task RebootAsync()
    {
        try { await RestartAsync(null); }
        catch (Exception e) { Log($"retour impossible : {e.Message}"); }
    }

    /// <summary>
    /// S'éteint puis revient. Avec une raison, annonce son redémarrage comme le SDK 0.9.0 (« crash » pour un plantage) ;
    /// un plantage ne prévient pas : Kiwibi l'apprend par la dernière volonté, comme pour une carte qui disparaît.
    /// </summary>
    public async Task RestartAsync(string? reason, CancellationToken stop = default)
    {
        if (reason == "crash") await DropAsync();
        else await DisconnectAsync();
        await Task.Delay(RebootTime, stop);
        _switch = "off";   // comme une vraie lampe après une coupure
        await ConnectAsync(stop);
        if (reason is not null) await ReportAsync(Kiwibi.Core.Fleet.Restarts.Event, new() { [Kiwibi.Core.Fleet.Restarts.Reason] = reason });
        Log("redémarrée");
    }

    /// <summary>Disparaît sans prévenir, comme une carte débranchée : le serveur MQTT publie sa dernière volonté.</summary>
    public async Task DropAsync()
    {
        if (!_client.IsConnected) return;
        await _client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().WithReason(MqttClientDisconnectOptionsReason.DisconnectWithWillMessage).Build());
    }

    private static object ToWire(Reply reply) => new { status = reply.Ok ? "done" : "failed", error = reply.Error };

    /// <summary>La santé jointe à l'état, comme le SDK 0.9.0 ; rien par défaut.</summary>
    public DeviceHealth? Health { get; set; }

    /// <summary>Republie l'état, comme le SDK toutes les 5 minutes.</summary>
    public Task RepeatStatusAsync(CancellationToken stop = default) => PublishStatusAsync(online: true, stop);

    private Task PublishStatusAsync(bool online, CancellationToken stop) => PublishAsync(_topics.Status(id),
        online
            ? new
            {
                online, version = Version, sdk = Kiwibi.Core.Fleet.FleetHealth.LatestSdk,
                capabilities = OnlyDescribed ? Described.Concat(Common) : Capabilities.Concat(Described).Concat(Common),
                state = OnlyDescribed && !Common.Contains("switch") ? new Dictionary<string, string>(_settings) : new Dictionary<string, string>(_settings) { ["switch"] = _switch },
                contract = Contract is null ? (int?)null : DeviceContract.Format,
                health = Health is { } h ? new Dictionary<string, object?>
                {
                    ["wifi"] = h.Wifi, ["uptime"] = h.Uptime, ["lowest_heap"] = h.LowestHeap,
                    ["last_error"] = h.LastError is { } e ? new { code = e.Code, count = e.Count, at = e.At?.ToUnixTimeSeconds() } : null,
                } : null,
                hardware = Hardware is { } w ? new Dictionary<string, object?>
                {
                    ["chip"] = w.Chip, ["revision"] = w.Revision, ["cores"] = w.Cores, ["flash_mb"] = w.FlashMb, ["idf"] = w.Idf, ["built"] = w.Built,
                } : null,
            }
            : (object)new { online }, retain: true, stop);

    private Task PublishAsync(string topic, object message, bool retain, CancellationToken stop) =>
        PublishAsync(topic, JsonSerializer.SerializeToUtf8Bytes(message, DeviceMessages.Json), retain, stop);

    private Task PublishAsync(string topic, byte[] message, bool retain, CancellationToken stop) =>
        _client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(MessageSeal.Close(_secret, topic, message))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(retain)
            .Build(), stop);

    public async ValueTask DisposeAsync()
    {
        try { await DisconnectAsync(); }
        catch (Exception) { /* le serveur est déjà parti */ }
        _client.Dispose();
    }
}
