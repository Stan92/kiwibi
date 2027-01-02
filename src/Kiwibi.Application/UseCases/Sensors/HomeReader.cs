using System.Text;
using System.Text.Json;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenarios;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>
/// Lit ce que disent les Zigbee2MQTT, dans l'ordre où la porte l'a rangé : leur liste d'appareils, leur présence, et les mesures
/// et états des appareils ajoutés. Un message lu est effacé. C'est aussi ici qu'une commande est dite faite : quand l'appareil
/// annonce ce qu'on lui demandait.
/// </summary>
public sealed class HomeReader(IServiceScopeFactory scopes, IAccountNotifier notifier, ScenarioRunner scenarios, TimeProvider clock, ILogger<HomeReader> logger)
    : PeriodicService(TimeSpan.FromSeconds(30), "Lecture de Zigbee2MQTT impossible", logger)
{
    /// <summary>Une liste peut faire 1 Mo.</summary>
    private const int Batch = 50;
    /// <summary>Un appareil sur pile parle au moins une fois par jour. Ne vaut que si Zigbee2MQTT ne dit pas lui-même qui est joignable.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromHours(25);

    private readonly SemaphoreSlim _running = new(1);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(stop);

    public async Task RunAsync(CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            List<(Guid Account, string Id)> due;
            List<Guid> cut;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
                var alive = db.Devices.IgnoreQueryFilters().Where(d => d.Bought && d.DeletedAt == null);
                due = [.. (await db.Sensors.IgnoreQueryFilters().Where(s => s.Home && s.ReadCount < s.MessageCount && alive.Any(d => d.Id == s.Id))
                    .Select(s => new { s.AccountId, s.Id }).ToListAsync(stop)).Select(s => (s.AccountId, s.Id))];
                cut = await db.Sensors.IgnoreQueryFilters().Where(s => s.Home).Select(s => s.AccountId)
                    .Union(Orphans(db, alive).Select(d => d.AccountId)).Distinct().ToListAsync(stop);
            }
            await EachAccountAsync(scopes, due.Select(d => d.Account).Distinct(), async (account, _) =>
            {
                foreach (var (_, id) in due.Where(d => d.Account == account)) await ReadAsync(account, id, stop);
            });
            await EachAccountAsync(scopes, cut, (account, own) => FallAsync(own.GetRequiredService<KiwibiDbContext>(), account, stop));
        }
        finally { _running.Release(); }
    }

    private async Task ReadAsync(Guid account, string id, CancellationToken stop)
    {
        while (true)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account;
            var own = scope.ServiceProvider;
            if (!await ReadBatchAsync(own.GetRequiredService<KiwibiDbContext>(), own.GetRequiredService<CatalogCache>(), id, stop)) return;
        }
    }

    /// <summary>Vrai s'il en reste. Un paquet est enregistré en entier, ou pas du tout.</summary>
    private async Task<bool> ReadBatchAsync(KiwibiDbContext db, CatalogCache catalogs, string id, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var home = await HomeLock.TakeAsync(db, id, stop);
        var gateway = await db.Devices.SingleOrDefaultAsync(d => d.Id == id, stop);
        if (home is null || gateway is null) return false;
        var messages = await db.SensorMessages.AsNoTracking().Where(m => m.SensorId == id && m.Number > home.ReadCount && m.Number <= home.MessageCount)
            .OrderBy(m => m.Number).Take(Batch).ToListAsync(stop);
        var more = messages.Count == Batch;
        // Un numéro peut manquer : au-delà de sa place d'une journée, un message est compté mais pas gardé.
        var upTo = more ? messages[^1].Number : home.MessageCount;
        var things = await db.ZigbeeThings.Where(t => t.HomeId == id).ToListAsync(stop);
        var ids = things.Where(t => t.DeviceId is not null).Select(t => t.DeviceId!).ToArray();
        var devices = await db.Devices.Include(d => d.Latest).Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var waiting = await db.Commands.Where(c => ids.Contains(c.DeviceId) && (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent)).ToListAsync(stop);

        var rows = messages.Count == 0 || ids.Length == 0 ? new MinuteRows() : await MinuteRows.LoadAsync(db, ids, messages.Select(m => m.At), stop);
        var reading = new Reading(db, await catalogs.GetAsync(stop), gateway, home.HomeTopic, things, devices, waiting, rows, logger);
        foreach (var message in messages) reading.Read(message);

        await db.Sensors.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadCount, upTo).SetProperty(x => x.HomeTopic, reading.Root), stop);
        await db.SensorMessages.Where(m => m.SensorId == id && m.Number <= upTo).ExecuteDeleteAsync(stop);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);

        foreach (var (kind, device) in reading.Changed) await notifier.NotifyAsync(device.AccountId, device.PlaceId, kind, device.Id);
        if (reading.Moved) scenarios.Wake();
        return more;
    }

    /// <summary>Ceux que l'on croit là alors que leur maison ne l'est plus : coupée, suspendue, à la corbeille, effacée.</summary>
    private static IQueryable<Device> Orphans(KiwibiDbContext db, IQueryable<Device> devices)
    {
        var (sensors, things, all) = (db.Sensors.IgnoreQueryFilters(), db.ZigbeeThings.IgnoreQueryFilters(), db.Devices.IgnoreQueryFilters());
        return devices.Where(d => d.Bought && d.Online && (sensors.Any(s => s.Id == d.Id && s.Home && s.Suspended)
            || !sensors.Any(s => s.Id == d.Id) && !things.Any(t => t.DeviceId == d.Id && !t.Gone && t.Available != false
                && all.Any(h => h.Id == t.HomeId && h.Online && h.DeletedAt == null) && sensors.Any(s => s.Id == t.HomeId && !s.Suspended))));
    }

    private async Task FallAsync(KiwibiDbContext db, Guid account, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        // Le compte est nommé : IgnoreQueryFilters, dans Orphans, vaut pour toute la requête.
        var fallen = await Orphans(db, db.Devices.Where(d => d.AccountId == account && d.DeletedAt == null)).ToListAsync(stop);
        var old = now - Silence;
        var quiet = await db.ZigbeeThings.AsNoTracking().Where(t => t.DeviceId != null && t.Available == null
            && db.Devices.Any(d => d.Id == t.DeviceId && d.Online && d.LastSeenAt < old)).ToListAsync(stop);
        // Une ampoule que personne ne touche peut se taire des jours : seul un appareil sur pile doit donner des nouvelles.
        var mute = quiet.Where(t => t.Said.Values.Any(v => v.Measure is "battery" or "battery_voltage" || v.Path == "battery_low")).Select(t => t.DeviceId!).ToArray();
        if (mute.Length > 0) fallen.AddRange((await db.Devices.Where(d => mute.Contains(d.Id)).ToListAsync(stop)).Except(fallen));
        if (fallen.Count == 0) return;
        foreach (var device in fallen)
        {
            device.Online = false;
            db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = now, Type = EventType.Offline });
        }
        await db.SaveChangesAsync(stop);
        foreach (var device in fallen) await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        // La maison vient de tomber dans cette passe : ses appareils la suivent à la prochaine, tout de suite.
        Wake();
    }

    /// <summary>La lecture d'un paquet de messages d'une maison.</summary>
    private sealed class Reading(
        KiwibiDbContext db, Catalog catalog, Device gateway, string? root, List<ZigbeeThing> things, Dictionary<string, Device> devices,
        List<DeviceCommand> waiting, MinuteRows rows, ILogger logger)
    {
        private const string Bridge = "/bridge/", Availability = "/availability";

        public string? Root { get; private set; } = root;
        public HashSet<(string Kind, Device Device)> Changed { get; } = [];
        public bool Moved { get; private set; }

        private Device? DeviceOf(ZigbeeThing thing) => thing.DeviceId is { } id ? devices.GetValueOrDefault(id) : null;   // null aussi à la corbeille

        public void Read(SensorMessage message)
        {
            if (message.Topic == SensorChannels.Gone) { Turn(gateway, false, message.At); return; }
            if (gateway.LastSeenAt is null || gateway.LastSeenAt < message.At) gateway.LastSeenAt = message.At;
            gateway.FirstSeenAt ??= message.At;
            var at = message.Topic.IndexOf(Bridge, StringComparison.Ordinal);
            if (at > 0)
            {
                var about = message.Topic[(at + Bridge.Length)..];
                // Son adresse dit que sa liste est arrivée : sa simple présence ne suffit pas, l'écran proposerait une liste vide.
                if (at <= 200 && (Root is not null || about == "devices")) Root = message.Topic[..at];
                if (about == "devices") List(message);
                else if (about == "state" && Word(message.Payload) is { } state) Bridged(state == "online", message.At);
                return;
            }
            if (Root is null || !message.Topic.StartsWith(Root + "/", StringComparison.Ordinal)) return;
            var name = message.Topic[(Root.Length + 1)..];
            if (things.FirstOrDefault(t => t.Name == name && !t.Gone) is { } thing) Say(thing, message);
            else if (name.EndsWith(Availability, StringComparison.Ordinal)
                && things.FirstOrDefault(t => t.Name == name[..^Availability.Length] && !t.Gone) is { } known && Word(message.Payload) is { } word && word is ("online" or "offline"))
            {
                known.Available = word == "online";
                if (DeviceOf(known) is { } device) Turn(device, known.Available == true && gateway.Online, message.At);
            }
        }

        private void Bridged(bool online, DateTimeOffset at)
        {
            Turn(gateway, online, at);
            foreach (var thing in things)
                if (DeviceOf(thing) is { } device && !thing.Gone && thing.Available != false) Turn(device, online, at);
        }

        private void List(SensorMessage message)
        {
            if (ZigbeeList.Read(message.Payload) is not { } said)
            {
                logger.LogWarning("Liste de la maison {Home} illisible", gateway.Id);
                return;
            }
            foreach (var one in said)
            {
                if (things.FirstOrDefault(t => t.Ieee == one.Ieee) is not { } thing)
                {
                    thing = new ZigbeeThing { AccountId = gateway.AccountId, HomeId = gateway.Id, Ieee = one.Ieee, Name = one.Name, Said = one };
                    things.Add(thing);
                    db.ZigbeeThings.Add(thing);
                }
                (thing.Name, thing.Gone, thing.ListedAt) = (one.Name, false, message.At);
                var device = DeviceOf(thing);
                // Ajouté, il garde ce que l'on sait de lui même si une mise à jour de Zigbee2MQTT ne le reconnaît plus.
                if (Same(thing.Said, one) || device is not null && one.Limit != ZigbeeLimit.None) continue;
                thing.Said = one;
                if (device is null) continue;
                ZigbeeDevices.Describe(device, thing, catalog, message.At);
                Changed.Add(("device", device));
            }
            foreach (var thing in things.Where(t => !t.Gone && said.All(s => s.Ieee != t.Ieee)).ToList())
            {
                thing.Gone = true;
                if (DeviceOf(thing) is { } device) Turn(device, false, message.At);
                else if (thing.DeviceId is null)
                {
                    db.ZigbeeThings.Remove(thing);
                    things.Remove(thing);
                }
            }
            Changed.Add(("device", gateway));
        }

        private static bool Same(ZigbeeDevice a, ZigbeeDevice b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

        private void Say(ZigbeeThing thing, SensorMessage message)
        {
            (thing.Last, thing.LastAt) = (message.Payload, message.At);
            if (DeviceOf(thing) is not { } device || thing.Rule is null) return;
            var (measured, moved) = ZigbeeDevices.Apply(db, device, thing, message, rows);
            if (device.LastSeenAt is null || device.LastSeenAt < message.At) device.LastSeenAt = message.At;
            device.FirstSeenAt ??= message.At;
            if (gateway.Online && thing.Available != false) Turn(device, true, message.At);
            if (measured) Changed.Add(("measure", device));
            if (moved) Changed.Add(("device", device));
            Moved |= moved;
            foreach (var command in waiting.Where(c => c.DeviceId == device.Id && c.CreatedAt <= message.At && c.ExpiresAt > message.At).ToList())
                Confirm(command, thing, device, message);
        }

        /// <summary>L'appareil annonce ce qu'on lui demandait : c'est fait.</summary>
        private void Confirm(DeviceCommand command, ZigbeeThing thing, Device device, SensorMessage message)
        {
            if (HomeOrders.Target(thing.Said, command) is not var (target, code) || ZigbeeWords.Read(target, message.Payload) is not { } state
                || !ZigbeeWords.Reached(code, command.Data.GetValueOrDefault("value") ?? "", state)) return;
            (command.Status, command.RepliedAt) = (CommandStatus.Done, message.At);
            waiting.Remove(command);
            db.Events.Add(DeviceEvent.Of(command, EventType.CommandDone, message.At, catalog.For(device.Contract).FindOrder(command.Type)));
            Changed.Add(("command", device));
        }

        private void Turn(Device device, bool online, DateTimeOffset at)
        {
            if (device.Online == online) return;
            device.Online = online;
            if (online) device.OffExpected = false;
            db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = at, Type = online ? EventType.Online : EventType.Offline });
            Changed.Add(("device", device));
        }

        /// <summary>« online », écrit tel quel ou dans {"state":"online"} selon la version et les réglages.</summary>
        private static string? Word(byte[] payload)
        {
            var text = Encoding.UTF8.GetString(payload).Trim();
            if (!text.StartsWith('{')) return text;
            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String ? state.GetString() : null;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
        }
    }
}

internal static class HomeLock
{
    /// <summary>
    /// La maison, réservée jusqu'à la fin de la transaction : un message lu pendant que l'on ajoute son appareil ne se perd pas
    /// entre les deux. Null : elle n'existe pas, ou pas pour cette personne.
    /// </summary>
    public static Task<Sensor?> TakeAsync(KiwibiDbContext db, string id, CancellationToken stop) =>
        db.Sensors.FromSql($"""SELECT * FROM "Sensors" WHERE "Id" = {id} AND "Home" FOR NO KEY UPDATE""").AsNoTracking().SingleOrDefaultAsync(stop);
}

/// <summary>Un appareil Zigbee, vu comme un appareil de Kiwibi : son contrat, et ce que ses messages y changent.</summary>
internal static class ZigbeeDevices
{
    private static readonly string[] Tints = ["white", "color"];

    public static void Describe(Device device, ZigbeeThing thing, Catalog catalog, DateTimeOffset at)
    {
        var common = PreviewSensorRuleHandler.Common(catalog);
        // Une ampoule n'a souvent rien à mesurer. Les codes déjà donnés restent : la courbe continue.
        thing.Rule = thing.Said.Values.Length == 0 ? new SensorRule(null, [])
            : SensorRule.Check(null, thing.Said.Values, thing.Rule, common).Rule ?? new SensorRule(null, []);
        var contract = ZigbeeWords.Contract(thing.Said, thing.Rule, common);
        device.Closed = AiView.Close(device.Contract, contract, device.Closed);
        (device.Contract, device.ContractAt) = (contract, at);

        var switches = ZigbeeWords.Named(thing.Said.Switches);
        List<Element> elements =
        [
            .. thing.Rule.Values.Where(v => v.IsState).Select(v => new Element(v.Code!, SensorStates.Of(v.Use).Kind, v.Name!)),
            .. switches.Select(s => new Element(s.Id, s.Switch.IsLight ? "light" : "switch",
                switches.Count == 1 ? device.Name : $"{device.Name} {switches.IndexOf(s) + 1}", Orders: OrdersOf(s.Switch))),
        ];
        device.Elements = [.. elements.Select(e => e with { State = device.Elements.FirstOrDefault(o => o.Id == e.Id && o.Kind == e.Kind)?.State })];
        var kept = thing.Rule.Values.Where(v => v.Code is not null).Select(v => v.Code!).ToHashSet();
        device.Latest.RemoveAll(l => !kept.Contains(l.Metric));
    }

    private static string[] OrdersOf(ZigbeeSwitch s) =>
        [.. new[] { "on", s.Brightness is null ? null : "brightness", s.White is null ? null : "white", s.Color is null ? null : "color" }.OfType<string>()];

    public static (bool Measured, bool Moved) Apply(KiwibiDbContext db, Device device, ZigbeeThing thing, SensorMessage message, MinuteRows rows)
    {
        // Ses règles ne portent pas d'adresse : son nom peut changer.
        var bare = new SensorMessage { Id = message.Id, Number = message.Number, At = message.At, SensorId = message.SensorId, Topic = "", Payload = message.Payload };
        var (measured, moved, _) = SensorReader.Apply(db, device, thing.Rule!, [bare], rows);
        var said = ZigbeeWords.Named(thing.Said.Switches).ToDictionary(s => s.Id, s => ZigbeeWords.Read(s.Switch, message.Payload));
        List<Element> after = [.. device.Elements.Select(e => said.GetValueOrDefault(e.Id) is { } state ? e with { State = Merge(e.State, state) } : e)];
        if (Elements.Same(device.Elements, after)) return (measured, moved);
        device.Elements = after;
        return (measured, true);
    }

    /// <summary>Un message peut ne parler que de la marche : le reste ne change pas. Blanc et couleur s'excluent.</summary>
    private static Dictionary<string, string> Merge(Dictionary<string, string>? before, Dictionary<string, string> said)
    {
        var state = new Dictionary<string, string>(before ?? []);
        if (Tints.Any(said.ContainsKey)) foreach (var tint in Tints) state.Remove(tint);
        foreach (var (key, value) in said) state[key] = value;
        return state;
    }
}
