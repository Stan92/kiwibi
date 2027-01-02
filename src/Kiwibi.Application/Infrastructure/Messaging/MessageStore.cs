using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Infrastructure.Vision;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Cameras;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Machines;
using Kiwibi.Application.Scenarios;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Vision;
using Microsoft.EntityFrameworkCore;
using Polly;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>Range les messages des appareils dans la base, puis leur répond.</summary>
public sealed class MessageStore(
    Topics topics, IServiceScopeFactory scopes, IAccountNotifier notifier, KiwibiMetrics metrics, CatalogCache catalogs,
    DeviceSecrets secrets, PhotoSafe photos, ScenarioRunner scenarios, OpenQuestions questions, ILogger<MessageStore> logger, IPersonDetector? detector = null)
{
    /// <summary>Un contenu vide efface le message conservé à cette adresse.</summary>
    public delegate Task<bool> Publish(string topic, byte[] payload, CancellationToken stop);

    private readonly ResiliencePipeline _resilience = Resilience.Storage(logger);

    public async Task StoreAsync(
        IReadOnlyList<Incoming> batch, Publish publish, CancellationToken stop)
    {
        try
        {
            await _resilience.ExecuteAsync(
                async token => await StoreOnceAsync(batch, publish, token), stop);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (batch.Count == 1)
            {
                metrics.MessageFailed();
                logger.LogError(e, "Message de {Device} impossible à ranger", batch[0].Topic.DeviceId);
                return;
            }
            // Un message pose problème : un par un, il ne bloque plus les autres.
            foreach (var message in batch) await StoreAsync([message], publish, stop);
        }
    }

    private async Task StoreOnceAsync(
        IReadOnlyList<Incoming> batch, Publish publish, CancellationToken stop)
    {
        var catalog = await catalogs.GetAsync(stop);
        Dictionary<string, Guid> owners;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var ids = batch.Select(m => m.Topic.DeviceId).Distinct().ToArray();
            owners = await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Devices
                .IgnoreQueryFilters().Where(d => ids.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, d => d.AccountId, stop);
        }

        // Un appareil inconnu (supprimé, par exemple) ne range rien.
        foreach (var account in batch.Where(m => owners.ContainsKey(m.Topic.DeviceId))
                     .GroupBy(m => owners[m.Topic.DeviceId]))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account.Key;
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            var work = new AccountBatch(db, catalog, secrets, photos, metrics, questions, logger, detector);
            await work.StoreAsync([.. account], stop);

            // L'accusé ne part qu'après l'enregistrement : la carte peut alors oublier son message.
            foreach (var (device, id, ack) in work.Acks)
            {
                var topic = topics.Ack(device.Id, id);
                if (secrets.Close(device, topic, ack) is { } closed) await publish(topic, closed, stop);
            }
            // Sinon Mosquitto le rendrait à chaque démarrage, et il reviendrait selon l'ordre d'arrivée des messages.
            foreach (var device in work.Undescribed) await publish(topics.Contract(device), [], stop);
            foreach (var (device, place, kind) in work.Changes) await notifier.NotifyAsync(account.Key, place, kind, device);
            // « Mouvement, donc lumière », « porte ouverte, donc lumière » n'attendent pas le passage suivant.
            if (work.ElementsMoved || work.Changes.Any(c => c.Kind == "event")) scenarios.Wake();
            foreach (var (device, command) in await work.CommandsToResendAsync(stop))
                await CommandSender.SendAsync(db, device, command, topics, secrets, publish, stop);
        }
    }

    /// <summary>Les messages d'un même compte, lus et enregistrés ensemble.</summary>
    private sealed class AccountBatch(
        KiwibiDbContext db, Catalog catalog, DeviceSecrets secrets, PhotoSafe photos, KiwibiMetrics metrics, OpenQuestions questions, ILogger logger,
        IPersonDetector? detector)
    {
        private static readonly TimeSpan ResendWindow = TimeSpan.FromDays(7);
        /// <summary>Une carte parle au moins toutes les cinq minutes : muette plus longtemps, elle est vraiment partie.</summary>
        private static readonly TimeSpan ShortCut = TimeSpan.FromMinutes(15);

        private readonly Dictionary<string, Device> _backOnline = [];
        private readonly List<(string Type, string Result)> _finished = [];
        private int _stored, _duplicates, _rejected;

        private readonly Dictionary<Device, (DateTimeOffset From, DateTimeOffset To, DateTimeOffset ReceivedAt)> _late = [];
        private readonly Dictionary<(Device Device, DateTimeOffset Hour), int> _lateHours = [];
        private readonly Dictionary<Device, IReadOnlyDictionary<DateTimeOffset, int>> _lost = [];

        public List<(Device Device, string Id, Ack Ack)> Acks { get; } = [];
        public HashSet<(string Device, Guid Place, string Kind)> Changes { get; } = [];
        /// <summary>L'état d'un élément a changé : une porte, une ampoule.</summary>
        public bool ElementsMoved { get; private set; }
        /// <summary>Les cartes dont le programme n'a plus de contrat : celui que Mosquitto conserve est à effacer.</summary>
        public HashSet<string> Undescribed { get; } = [];

        public async Task StoreAsync(List<Incoming> received, CancellationToken stop)
        {
            var ids = received.Select(m => m.Topic.DeviceId).Distinct().ToArray();
            var devices = await db.Devices.Include(d => d.Latest).Where(d => ids.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, stop);
            var messages = Open(received, devices);

            var telemetry = messages.Where(m => m.Topic.Kind == MessageKind.Telemetry)
                .Select(m => (Message: m, Parsed: DeviceMessages.ReadTelemetry(m.Payload))).ToList();
            var known = await AlreadyStoredAsync(ids, telemetry, stop);

            foreach (var (message, parsed) in telemetry)
                if (devices.TryGetValue(message.Topic.DeviceId, out var device)) AddTelemetry(device, message, parsed, known);

            await AddReportsAsync([.. messages.Where(m => m.Topic.Kind is MessageKind.Event or MessageKind.Photo)], devices, stop);
            foreach (var message in messages)
            {
                if (!devices.TryGetValue(message.Topic.DeviceId, out var device)) continue;
                if (message.Topic.Kind == MessageKind.Contract) ReadContract(device, message);
                if (message.Topic.Kind == MessageKind.Elements) ReadElements(device, message);
                if (message.Topic.Kind == MessageKind.Status) await ReadStatusAsync(device, message, stop);
                if (message.Topic.Kind == MessageKind.Reply) await ReadReplyAsync(device, message, stop);
            }
            foreach (var (device, late) in _late) await LateReadings.NoteAsync(db, device, late.From, late.To, late.ReceivedAt, stop);
            await db.SaveChangesAsync(stop);

            // Après l'enregistrement seulement : un essai raté ne compte pas.
            await LateReadings.CountAsync(db, _lateHours.Select(l => (l.Key.Device, l.Key.Hour, l.Value)), stop);
            foreach (var (device, lost) in _lost.OrderBy(l => l.Key.Id, StringComparer.Ordinal)) await LateReadings.CountLostAsync(db, device, lost, stop);
            metrics.Telemetry("stored", _stored);
            metrics.Telemetry("duplicate", _duplicates);
            metrics.Telemetry("rejected", _rejected);
            foreach (var (type, result) in _finished) metrics.CommandFinished(type, result);
        }

        /// <summary>
        /// Déchiffre, et écarte ce qui n'a pas été écrit avec la clé de l'appareil. Pas d'accusé dans ce cas :
        /// la carte garde ses mesures jusqu'à ce que sa clé soit corrigée.
        /// </summary>
        private List<Incoming> Open(List<Incoming> received, Dictionary<string, Device> devices)
        {
            var opened = new List<Incoming>(received.Count);
            foreach (var message in received)
            {
                if (!devices.TryGetValue(message.Topic.DeviceId, out var device)) continue;
                if (secrets.Open(device, message.Address, message.Payload.Span) is { } payload)
                    opened.Add(message with { Payload = payload });
                else
                {
                    metrics.MessageUnreadable();
                    logger.LogWarning("Message de {Device} écarté : il n'est pas chiffré avec sa clé", device.Id);
                }
            }
            return opened;
        }

        private async Task<HashSet<(string, string)>> AlreadyStoredAsync(
            string[] devices, List<(Incoming Message, Parsed<Telemetry> Parsed)> telemetry, CancellationToken stop)
        {
            var read = telemetry.Where(t => t.Parsed.Value is not null).ToList();
            if (read.Count == 0) return [];
            var ids = read.Select(t => t.Parsed.Value!.Id).Distinct().ToArray();
            // Une période évite de chercher dans tous les mois. La marge sert aux cartes sans heure : leurs
            // mesures portent la date de réception, différente à chaque envoi.
            var from = read.Min(t => DeviceClock.Resolve(t.Parsed.Value!.At, t.Message.ReceivedAt)) - ResendWindow;
            var stored = await db.Measurements
                .Where(m => devices.Contains(m.DeviceId) && ids.Contains(m.MessageId) && m.At >= from)
                .Select(m => new { m.DeviceId, m.MessageId }).Distinct().ToListAsync(stop);
            return [.. stored.Select(m => (m.DeviceId, m.MessageId))];
        }

        private void AddTelemetry(
            Device device, Incoming message, Parsed<Telemetry> parsed, HashSet<(string, string)> known)
        {
            if (parsed.Value is not { } telemetry)
            {
                _rejected++;
                logger.LogWarning("Mesure de {Device} refusée : {Reason}", device.Id, parsed.Error);
                if (MessageId.IsValid(parsed.Id)) Acks.Add((device, parsed.Id!, Ack.Rejected(parsed.Error!)));
                return;
            }

            Acks.Add((device, telemetry.Id, Ack.Stored));
            if (!known.Add((device.Id, telemetry.Id)))   // déjà rangé : l'accusé s'était perdu
            {
                _duplicates++;
                return;
            }
            _stored++;

            var at = DeviceClock.Resolve(telemetry.At, message.ReceivedAt);
            if (message.ReceivedAt - at > LateReadings.Late)
            {
                _late[device] = _late.TryGetValue(device, out var late)
                    ? (at < late.From ? at : late.From, at > late.To ? at : late.To, message.ReceivedAt) : (at, at, message.ReceivedAt);
                var hour = new DateTimeOffset(at.UtcDateTime.Date.AddHours(at.UtcDateTime.Hour), TimeSpan.Zero);
                _lateHours[(device, hour)] = _lateHours.GetValueOrDefault((device, hour)) + 1;
            }
            foreach (var (metric, value) in telemetry.Values)
            {
                // Une grandeur inconnue du catalogue est gardée : la refuser la perdrait pour toujours.
                if (catalog.Find(metric, SignalKind.Measure) is { } signal && !signal.Accepts(value))
                {
                    metrics.ValueIgnored();
                    logger.LogWarning("Valeur impossible de {Device} écartée : {Metric} = {Value}", device.Id, metric, value);
                    continue;
                }
                db.Measurements.Add(new Measurement
                {
                    DeviceId = device.Id, MessageId = telemetry.Id, Metric = metric, Value = value, At = at,
                    ReceivedAt = message.ReceivedAt,
                    RejectedAt = telemetry.At is null || at == telemetry.At ? null : telemetry.At,
                });

                var latest = device.Latest.FirstOrDefault(l => l.Metric == metric);
                if (latest is null) device.Latest.Add(new LatestValue { DeviceId = device.Id, Metric = metric, Value = value, At = at });
                else if (at >= latest.At) (latest.Value, latest.At) = (value, at);   // une mesure en retard ne la remplace pas
            }
            Seen(device, message);
            Changes.Add((device.Id, device.PlaceId, "measure"));
        }

        private async Task AddReportsAsync(List<Incoming> messages, Dictionary<string, Device> devices, CancellationToken stop)
        {
            var reports = messages.Where(m => devices.ContainsKey(m.Topic.DeviceId))
                .Select(m => (Message: m, Device: devices[m.Topic.DeviceId],
                    Parsed: m.Topic.Kind == MessageKind.Photo ? DeviceMessages.ReadPhoto(m.Payload) : DeviceMessages.ReadReport(m.Payload))).ToList();
            if (reports.Count == 0) return;
            var (from, ids) = (reports.Select(r => r.Device.Id).Distinct().ToArray(), reports.Select(r => r.Parsed.Id).Distinct().ToArray());
            // Comme pour les mesures : une période évite de chercher dans tous les mois, et sa marge couvre les
            // cartes sans heure, dont l'événement porte la date de réception, différente à chaque envoi.
            var since = reports.Min(r => DeviceClock.Resolve(r.Parsed.Value?.At, r.Message.ReceivedAt)) - ResendWindow;
            var known = (await db.Events.Where(e => from.Contains(e.DeviceId) && ids.Contains(e.MessageId) && e.At >= since)
                .Select(e => new { e.DeviceId, e.MessageId }).ToListAsync(stop)).Select(e => (e.DeviceId, e.MessageId!)).ToHashSet();

            foreach (var (message, device, parsed) in reports)
            {
                if (parsed.Value is not { } report)
                {
                    logger.LogWarning("Événement de {Device} refusé : {Reason}", device.Id, parsed.Error);
                    if (MessageId.IsValid(parsed.Id)) Acks.Add((device, parsed.Id!, Ack.Rejected(parsed.Error!)));
                    continue;
                }
                Acks.Add((device, report.Id, Ack.Stored));
                if (!known.Add((device.Id, report.Id))) continue;
                var at = DeviceClock.Resolve(report.At, message.ReceivedAt);
                // En pause, rien n'est gardé, photo comprise. C'est l'heure de l'événement qui compte : il a pu attendre une coupure.
                if (device.Surveillance is not null && Signs.Events.Contains(report.Type.Split('.', 2)[0]) && await CameraPauses.IsPausedAsync(db, device, at, stop))
                {
                    Seen(device, message);
                    continue;
                }
                var (signal, data) = (report.Type, new Dictionary<string, string>(report.Data));
                // Second avis : l'IA d'une carte voit parfois quelqu'un dans une pièce vide.
                if (signal == SecondOpinion.Person && !report.Jpeg.IsEmpty && detector?.Score(report.Jpeg) is { } score)
                    signal = SecondOpinion.Review(data, score, detector.Threshold);
                var reported = new DeviceEvent
                {
                    DeviceId = device.Id, Type = EventType.Reported, Signal = signal, MessageId = report.Id,
                    Data = data, At = at,
                };
                db.Events.Add(reported);
                if (!report.Jpeg.IsEmpty)
                    db.Photos.Add(new Photo
                    {
                        EventId = reported.Id, DeviceId = device.Id, At = reported.At, Signal = reported.Signal, Content = photos.Close(report.Jpeg),
                    });
                Seen(device, message);
                Changes.Add((device.Id, device.PlaceId, "event"));
            }
        }

        private async Task ReadStatusAsync(Device device, Incoming message, CancellationToken stop)
        {
            if (DeviceMessages.ReadStatus(message.Payload).Value is not { } status) return;
            // Seulement un vrai changement : une carte répète son état à chaque lampe allumée, et Mosquitto le
            // renvoie à chaque démarrage du serveur.
            // Pourquoi elle n'avait pas pu se connecter : envoyé une fois, dans le premier état de la liaison.
            // Rejoué par Mosquitto au démarrage du serveur, il a déjà été lu.
            var lastError = message.Retained ? null : status.Health?.LastError;
            if (device.Online != status.Online && !(status.Online && await NeverLeftAsync(device, message, stop)))
                db.Events.Add(new DeviceEvent
                {
                    DeviceId = device.Id, At = message.ReceivedAt,
                    Type = status.Online ? EventType.Online : EventType.Offline,
                    Data = lastError is null || !status.Online ? []
                        : new() { ["last_error"] = lastError.Code, ["count"] = lastError.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                });
            if (lastError is not null && status.Online)
            {
                device.LastErrorCode = lastError.Code;
                device.LastErrorCount = lastError.Count;
                device.LastErrorAt = lastError.At ?? message.ReceivedAt;
            }
            device.Online = status.Online;
            if (status.Online)
            {
                device.OffExpected = false;
                // Écrit avec la nouvelle clé : c'est bien la nouvelle carte.
                if (device.Swap is { } swap && (!swap.Answered || swap.Describes != status.Described))
                    device.Swap = swap with { Answered = true, Describes = status.Described };
                device.Version = status.Version;
                device.Sdk = status.Sdk;
                if (device.Hardware != status.Hardware) device.Hardware = status.Hardware;
                if (status.Health is { } health)
                {
                    device.WifiSignal = health.Wifi;
                    device.LowestHeap = health.LowestHeap;
                    // La carte le redonne toutes les 5 minutes : le démarrage ne bouge pas pour quelques secondes d'écart.
                    if (health.Uptime is { } uptime && !message.Retained)
                        device.StartedAt = Kiwibi.Core.Fleet.Restarts.StartedAt(message.ReceivedAt, uptime, device.StartedAt);
                }
                var oldest = message.ReceivedAt.AddDays(-DeviceMessages.MaxLostDays - 1);
                var lost = status.Lost.Where(l => l.Key >= oldest && l.Key <= message.ReceivedAt).ToDictionary();
                if (lost.Count > 0) _lost[device] = lost;
                device.Capabilities = [.. status.Capabilities];
                device.State = new Dictionary<string, string>(status.State);
                // Un programme sans contrat a remplacé l'autre : tout revient au catalogue.
                if (!status.Described) Describe(device, null, message);
                _backOnline[device.Id] = device;
            }
            // Un message conservé peut être ancien : il ne prouve pas que l'appareil vient de parler.
            if (!message.Retained) Seen(device, message);
            Changes.Add((device.Id, device.PlaceId, "device"));
        }

        /// <summary>
        /// En se reliant à Mosquitto, Kiwibi tient tout le monde pour hors ligne, puis relit l'état de chacun. Une carte
        /// restée reliée pendant ce temps, ou coupée un instant avec Mosquitto, n'est pas « de retour » : ses propriétaires
        /// seraient prévenus à chaque mise à jour de Kiwibi. Un vrai départ, lui, est au journal.
        /// </summary>
        private async Task<bool> NeverLeftAsync(Device device, Incoming message, CancellationToken stop)
        {
            if (!message.Retained && !(device.LastSeenAt >= message.ReceivedAt - ShortCut)) return false;
            // Un départ noté dans ce même lot n'est pas encore enregistré.
            if (db.Events.Local.Any(e => e.DeviceId == device.Id && e.Type == EventType.Offline)) return false;
            return await db.Events.Where(e => e.DeviceId == device.Id && (e.Type == EventType.Online || e.Type == EventType.Offline))
                .OrderByDescending(e => e.Id).Select(e => (EventType?)e.Type).FirstOrDefaultAsync(stop) == EventType.Online;
        }

        private void ReadContract(Device device, Incoming message)
        {
            var parsed = DeviceContract.Read(message.Payload);
            if (parsed.Value is null) logger.LogWarning("Contrat de {Device} refusé : {Reason}", device.Id, parsed.Error);
            else
            {
                if (device.Swap is { Described: false } swap)
                {
                    device.Swap = swap with { Described = true };
                    // Une mesure que seule l'ancienne carte connaissait n'a plus de nom : ses valeurs passées restent.
                    var own = catalog.For(parsed.Value);
                    device.Latest.RemoveAll(l => l.At < swap.At && own.Find(l.Metric, SignalKind.Measure) is null);
                }
                Describe(device, parsed.Value, message);
            }
        }

        /// <summary>Seulement un vrai changement : la carte republie sa liste à chaque connexion.</summary>
        private void ReadElements(Device device, Incoming message)
        {
            var parsed = Elements.Read(message.Payload);
            if (parsed.Value is not { } elements) logger.LogWarning("Éléments de {Device} refusés : {Reason}", device.Id, parsed.Error);
            else
            {
                var sensors = DeviceSensor.Read(message.Payload);
                if (Elements.Same(elements, device.Elements) && sensors.SequenceEqual(device.Sensors)) return;
                db.ElementChanges.AddRange(Signs.Changes(device.Contract?.Kinds ?? [], device.Elements, elements).Select(c => new ElementChange
                {
                    AccountId = device.AccountId, DeviceId = device.Id, At = message.ReceivedAt, Element = c.Element, Signal = c.Signal, Value = c.Value,
                }));
                (device.Elements, device.Sensors) = ([.. elements], sensors);
                ElementsMoved = true;
                Changes.Add((device.Id, device.PlaceId, "device"));
            }
        }

        /// <summary>Seulement un vrai changement : la carte répète son contrat à chaque connexion.</summary>
        private void Describe(Device device, DeviceContract? contract, Incoming message)
        {
            if (contract is null ? device.Contract is null : contract.Same(device.Contract)) return;
            if (contract is null) Undescribed.Add(device.Id);
            else Undescribed.Remove(device.Id);
            device.Closed = AiView.Close(device.Contract, contract, device.Closed);
            (device.Contract, device.ContractAt) = (contract, message.ReceivedAt);
            Changes.Add((device.Id, device.PlaceId, "device"));
        }

        private async Task ReadReplyAsync(Device device, Incoming message, CancellationToken stop)
        {
            if (!Guid.TryParse(message.Topic.Id, out var id)
                || DeviceMessages.ReadReply(message.Payload).Value is not { } reply || questions.Answered(device.Id, id, reply)) return;
            var command = await db.Commands.SingleOrDefaultAsync(c => c.Id == id && c.DeviceId == device.Id, stop);
            if (command is null or { Status: CommandStatus.Done or CommandStatus.Failed }) return;

            // Même après l'expiration : si la carte dit l'avoir fait, c'est fait.
            command.Status = reply.Ok ? CommandStatus.Done : CommandStatus.Failed;
            _finished.Add((command.Type, reply.Ok ? "done" : "failed"));
            command.Error = reply.Error;
            command.RepliedAt = message.ReceivedAt;
            db.Events.Add(DeviceEvent.Of(command, reply.Ok ? EventType.CommandDone : EventType.CommandFailed, message.ReceivedAt,
                catalog.For(device.Contract).FindOrder(command.Type)));
            Seen(device, message);
            Changes.Add((device.Id, device.PlaceId, "command"));
        }

        private static void Seen(Device device, Incoming message)
        {
            if (device.LastSeenAt is null || device.LastSeenAt < message.ReceivedAt) device.LastSeenAt = message.ReceivedAt;
            if (device.FirstSeenAt is null || device.FirstSeenAt > message.ReceivedAt) device.FirstSeenAt = message.ReceivedAt;
        }

        /// <summary>Une carte qui revient reçoit les ordres encore valables auxquels elle n'a pas répondu.</summary>
        public async Task<List<(Device Device, DeviceCommand Command)>> CommandsToResendAsync(CancellationToken stop)
        {
            if (_backOnline.Count == 0) return [];
            var ids = _backOnline.Keys.ToArray();
            var now = DateTimeOffset.UtcNow;
            var waiting = await db.Commands.AsNoTracking()
                .Where(c => ids.Contains(c.DeviceId) && c.ExpiresAt > now
                            && (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent))
                .OrderBy(c => c.CreatedAt).ToListAsync(stop);
            return [.. waiting.Where(c => c.Status == CommandStatus.Pending
                    || catalog.For(_backOnline[c.DeviceId].Contract).FindOrder(c.Type) is { CanResend: true })
                .Select(c => (_backOnline[c.DeviceId], c))];
        }
    }
}
