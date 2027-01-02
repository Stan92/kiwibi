using System.Collections.Concurrent;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Scenarios;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>
/// Lit les messages des capteurs qualifiés, dans l'ordre où la porte les a rangés, et en fait les mesures et les états de leur
/// appareil. Ce qui est arrivé pendant une mise à jour de Kiwibi est lu au démarrage. Dit aussi « silencieux » celui qui ne
/// parle plus : il n'a pas de liaison permanente, et ne prévient pas de son départ.
/// </summary>
public sealed class SensorReader(IServiceScopeFactory scopes, IAccountNotifier notifier, ScenarioRunner scenarios, TimeProvider clock, ILogger<SensorReader> logger)
    : PeriodicService(TimeSpan.FromSeconds(30), "Lecture des capteurs du commerce impossible", logger)
{
    private const int Batch = 200;
    /// <summary>Le rythme et le ménage ne se refont pas à chaque message.</summary>
    private const int Upkeep = 20;
    private const int RhythmOver = 60;

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(stop);

    private readonly SemaphoreSlim _running = new(1);

    public async Task RunAsync(CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try { await ReadAllAsync(stop); }
        finally { _running.Release(); }
    }

    /// <summary>Ceux qu'un modèle choisi n'a pas suffi à qualifier, et leur dernier message d'alors : rien de neuf, rien à refaire.</summary>
    private readonly ConcurrentDictionary<string, long> _followed = new();

    /// <summary>Un modèle vient d'être choisi : ceux qui attendent sont regardés de nouveau.</summary>
    internal void FollowAgain()
    {
        _followed.Clear();
        Wake();
    }

    /// <summary>Les nouveaux capteurs d'un modèle choisi deviennent des appareils, avant la lecture de leurs messages.</summary>
    private async Task FollowAsync(CancellationToken stop)
    {
        List<(Guid Account, string Id)> waiting;
        List<Guid> untold;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var sensors = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Sensors.IgnoreQueryFilters();
            waiting = [.. (await SensorFollower.Waiting(sensors, sensors).Select(s => new { s.AccountId, s.Id, s.MessageCount }).ToListAsync(stop))
                .Where(s => _followed.GetValueOrDefault(s.Id) != s.MessageCount).Select(s => { _followed[s.Id] = s.MessageCount; return (s.AccountId, s.Id); })];
        }
        await EachAccountAsync(scopes, waiting.Select(w => w.Account).Distinct(),
            (account, services) => services.GetRequiredService<SensorFollower>().FollowAsync([.. waiting.Where(w => w.Account == account).Select(w => w.Id)], stop));
        await using (var scope = scopes.CreateAsyncScope())
        {
            var sensors = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Sensors.IgnoreQueryFilters();
            untold = await SensorFollower.Untold(sensors, sensors, clock.GetUtcNow()).Select(s => s.AccountId).Distinct().ToListAsync(stop);
        }
        await EachAccountAsync(scopes, untold, (account, services) => services.GetRequiredService<SensorFollower>().TellAsync(account, stop));
    }

    private async Task ReadAllAsync(CancellationToken stop)
    {
        await FollowAsync(stop);
        List<(Guid Account, string Id)> due;
        List<Guid> quiet, chatty;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            var now = clock.GetUtcNow();
            var alive = db.Devices.IgnoreQueryFilters().Where(d => d.Bought && d.DeletedAt == null);
            due = [.. (await db.Sensors.IgnoreQueryFilters().Where(s => s.QualifiedAt != null && !s.Home && s.ReadCount < s.MessageCount && alive.Any(d => d.Id == s.Id))
                .OrderBy(s => s.LastMessageAt).Select(s => new { s.AccountId, s.Id }).ToListAsync(stop)).Select(s => (s.AccountId, s.Id))];
            chatty = await Chatty(db.Sensors.IgnoreQueryFilters().Where(s => alive.Any(d => d.Id == s.Id)), now).Select(s => s.AccountId).Distinct().ToListAsync(stop);
            quiet = await Silent(db, alive, now).Select(d => d.AccountId).Distinct().ToListAsync(stop);
        }
        await EachAccountAsync(scopes, due.Select(d => d.Account).Distinct(), async (account, _) =>
        {
            foreach (var (_, id) in due.Where(d => d.Account == account)) await ReadAsync(account, id, stop);
        });
        await EachAccountAsync(scopes, chatty, (_, services) => ChattyAsync(services.GetRequiredService<KiwibiDbContext>(), stop));
        await EachAccountAsync(scopes, quiet, (account, services) => SilenceAsync(services.GetRequiredService<KiwibiDbContext>(), account, stop));
    }

    /// <summary>Tous ses messages en attente, par paquets. Chaque paquet est enregistré en entier, ou pas du tout.</summary>
    private async Task ReadAsync(Guid account, string id, CancellationToken stop)
    {
        while (true)
        {
            await using var scope = scopes.CreateAsyncScope();
            var own = scope.ServiceProvider;
            own.GetRequiredService<CurrentAccount>().Id = account;
            if (!await ReadBatchAsync(own.GetRequiredService<KiwibiDbContext>(), own.GetRequiredService<CatalogCache>(), id, stop)) return;
        }
    }

    /// <summary>Vrai s'il en reste.</summary>
    private async Task<bool> ReadBatchAsync(KiwibiDbContext db, CatalogCache catalogs, string id, CancellationToken stop)
    {
        var sensor = await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, stop);
        var device = await db.Devices.Include(d => d.Latest).SingleOrDefaultAsync(d => d.Id == id, stop);
        if (sensor?.Rule is not { } rule || device is null) return false;
        var messages = await db.SensorMessages.AsNoTracking().Where(m => m.SensorId == id && m.Number > sensor.ReadCount && m.Number <= sensor.MessageCount)
            .OrderBy(m => m.Number).Take(Batch).ToListAsync(stop);
        var times = messages.ToDictionary(m => m.Id, m => TimeOf(rule, m));
        var more = messages.Count == Batch;
        // Un numéro peut manquer : au-delà de sa place d'une journée, un message est compté mais pas gardé.
        var upTo = more ? messages[^1].Number : sensor.MessageCount;

        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // La règle a changé pendant la lecture : ce paquet sera relu avec la nouvelle.
        if (await db.Sensors.Where(s => s.Id == id && s.QualifiedAt == sensor.QualifiedAt && s.ReadCount == sensor.ReadCount)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadCount, upTo), stop) == 0) return true;
        await ForgetAsync(db, sensor, messages, stop);
        var waiting = !sensor.Commanded ? [] : await db.Commands
            .Where(c => c.DeviceId == id && (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent)).ToListAsync(stop);
        // Relus après un changement de règle, ils refont leurs lignes : les anciennes n'ont peut-être pas la même unité.
        var rows = messages.Count == 0 || messages[0].Number <= sensor.QualifiedCount ? new MinuteRows() : await MinuteRows.LoadAsync(db, [id], times.Values, stop);
        var (measured, moved, statesAt) = Apply(db, device, rule, messages, rows, sensor.QualifiedCount, sensor.StatesAt);
        if (statesAt != sensor.StatesAt) await db.Sensors.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.StatesAt, statesAt), stop);
        var late = messages.Where(m => m.Number > sensor.QualifiedCount && m.At - times[m.Id] > LateReadings.Late).ToList();
        if (late.Count > 0)
        {
            await LateReadings.NoteAsync(db, device, late.Min(m => times[m.Id]), late.Max(m => times[m.Id]), late.Max(m => m.At), stop);
            await LateReadings.CountAsync(db, late.GroupBy(m => HourOf(times[m.Id])).Select(g => (device, g.Key, g.Count())), stop);
        }
        var done = waiting.Count > 0 && await ConfirmAsync(db, catalogs, device, rule, messages, waiting, stop);
        // Même au-delà de sa place d'une journée, il a parlé.
        var back = Heard(db, device, sensor);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);

        if (sensor.MessageCount <= RhythmOver || sensor.ReadCount / Upkeep != upTo / Upkeep) await UpkeepAsync(db, sensor, stop);
        if (measured) await notifier.NotifyAsync(device.AccountId, device.PlaceId, "measure", id);
        if (moved || back || !measured) await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", id);
        if (done) await notifier.NotifyAsync(device.AccountId, device.PlaceId, "command", id);
        if (moved) scenarios.Wake();
        return more;
    }

    /// <summary>L'heure de sa mesure : celle qu'il écrit, sinon celle que donne l'envoi, sinon celle de la réception.</summary>
    internal static DateTimeOffset TimeOf(SensorRule rule, SensorMessage message) =>
        SensorClock.Check(SensorReading.Read(rule, message.Topic, message.Payload).At, message.At) ?? SensorClock.Check(message.MeasuredAt, message.At) ?? message.At;

    private static DateTimeOffset HourOf(DateTimeOffset at) => new(at.UtcDateTime.Date.AddHours(at.UtcDateTime.Hour), TimeSpan.Zero);

    /// <summary>La prise annonce ce qu'on lui demandait : c'est fait.</summary>
    private static async Task<bool> ConfirmAsync(
        KiwibiDbContext db, CatalogCache catalogs, Device device, SensorRule rule, List<SensorMessage> messages, List<DeviceCommand> waiting, CancellationToken stop)
    {
        var done = false;
        var words = (await catalogs.GetAsync(stop)).For(device.Contract);
        foreach (var message in messages)
        {
            var states = SensorReading.Read(rule, message.Topic, message.Payload).States;
            foreach (var command in waiting.Where(c => c.CreatedAt <= message.At && c.ExpiresAt > message.At && c.Data.GetValueOrDefault(Elements.DataKey) is { } element
                         && states.TryGetValue(element, out var state) && state == c.Data.GetValueOrDefault("value")).ToList())
            {
                (command.Status, command.RepliedAt, done) = (CommandStatus.Done, message.At, true);
                waiting.Remove(command);
                db.Events.Add(DeviceEvent.Of(command, EventType.CommandDone, message.At, words.FindOrder(command.Type)));
            }
        }
        return done;
    }

    /// <summary>Un message relu après un changement de règle : ses anciennes mesures laissent la place.</summary>
    private static async Task ForgetAsync(KiwibiDbContext db, Sensor sensor, List<SensorMessage> messages, CancellationToken stop)
    {
        var again = messages.Where(m => m.Number <= sensor.QualifiedCount).ToList();
        if (again.Count == 0) return;
        var ids = again.Select(m => m.Id.ToString("N")).ToArray();
        // Avec la règle d'avant, leur heure a pu être une autre.
        var (from, to) = (again.Min(m => m.At) - SensorClock.MaxLate, again.Max(m => m.At));
        await db.Measurements.Where(m => m.DeviceId == sensor.Id && ids.Contains(m.MessageId) && m.At >= from && m.At <= to).ExecuteDeleteAsync(stop);
    }

    /// <param name="before">Jusqu'à ce numéro, ils sont relus pour la courbe seulement.</param>
    /// <param name="statesAt">L'heure du dernier état lu. Rendue à jour.</param>
    internal static (bool Measured, bool Moved, DateTimeOffset? StatesAt) Apply(
        KiwibiDbContext db, Device device, SensorRule rule, IEnumerable<SensorMessage> messages, MinuteRows rows, long before = -1, DateTimeOffset? statesAt = null)
    {
        var (measured, moved) = (false, false);
        foreach (var message in messages)
        {
            var (read, at) = (SensorReading.Read(rule, message.Topic, message.Payload), TimeOf(rule, message));
            foreach (var (metric, value) in read.Measures)
            {
                measured = true;
                var latest = device.Latest.FirstOrDefault(l => l.Metric == metric);
                rows.Add(db, device.Id, metric, value, message, at);
                if (latest is null) device.Latest.Add(new LatestValue { DeviceId = device.Id, Metric = metric, Value = value, At = at });
                else if (at >= latest.At) (latest.Value, latest.At) = (value, at);
            }
            if (read.States.Count == 0 || at < statesAt) continue;
            statesAt = at;
            List<Element> after = [.. device.Elements.Select(e => read.States.TryGetValue(e.Id, out var state)
                ? e with { State = new() { [SensorStates.All.First(s => s.Kind == e.Kind).State] = state } } : e)];
            if (Elements.Same(device.Elements, after)) continue;
            // Une porte ouverte hier, lue aujourd'hui parce qu'on vient de la nommer, n'est pas un signe de vie nouveau.
            if (message.Number > before)
                db.ElementChanges.AddRange(Signs.Changes(device.Contract?.Kinds ?? [], device.Elements, after).Select(c => new ElementChange
                {
                    AccountId = device.AccountId, DeviceId = device.Id, At = at, Element = c.Element, Signal = c.Signal, Value = c.Value,
                }));
            (device.Elements, moved) = (after, true);
        }
        return (measured, moved, statesAt);
    }

    /// <summary>Vrai s'il était silencieux.</summary>
    private bool Heard(KiwibiDbContext db, Device device, Sensor sensor)
    {
        if (sensor.LastMessageAt is not { } at) return false;
        if (device.LastSeenAt is null || device.LastSeenAt < at) device.LastSeenAt = at;
        device.FirstSeenAt ??= sensor.CreatedAt > at ? at : sensor.CreatedAt;
        if (device.Online || at <= clock.GetUtcNow() - TimeSpan.FromMinutes(sensor.SilentMinutes ?? sensor.UsualMinutes)) return false;
        (device.Online, device.OffExpected) = (true, false);
        db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = at, Type = EventType.Online });
        return true;
    }

    /// <summary>Son rythme, et ses messages les plus anciens : une fois lus, les derniers suffisent pour changer sa règle.</summary>
    private static async Task UpkeepAsync(KiwibiDbContext db, Sensor sensor, CancellationToken stop)
    {
        var times = await db.SensorMessages.Where(m => m.SensorId == sensor.Id && !m.Pasted).OrderByDescending(m => m.Number).Take(RhythmOver).Select(m => m.At).ToListAsync(stop);
        var usual = SensorRhythm.Limit(times);
        if (usual != sensor.UsualMinutes) await db.Sensors.Where(s => s.Id == sensor.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.UsualMinutes, usual), stop);
        await db.SensorMessages.Where(m => m.SensorId == sensor.Id && !m.Pasted && m.Number <= sensor.MessageCount - SensorMessage.KeptOnceRead && m.Number <= sensor.ReadCount)
            .ExecuteDeleteAsync(stop);
    }

    /// <summary>Ceux qui envoient trop depuis aujourd'hui, sans que personne ait été prévenu.</summary>
    private static IQueryable<Sensor> Chatty(IQueryable<Sensor> sensors, DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        return sensors.Where(s => s.ThinnedAt >= today && (s.ChattyToldAt == null || s.ChattyToldAt < today));
    }

    /// <summary>Un message par jour au plus, à ceux qui gèrent ce lieu.</summary>
    private async Task ChattyAsync(KiwibiDbContext db, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        foreach (var sensor in await Chatty(db.Sensors, now).ToListAsync(stop))
        {
            sensor.ChattyToldAt = now;
            var name = await db.Devices.Where(d => d.Id == sensor.Id).Select(d => d.Name).SingleAsync(stop);
            foreach (var manager in await db.PlaceManagersAsync(sensor.AccountId, sensor.PlaceId, stop))
                await db.AddNoticeAsync(manager, T($"{name} envoie trop de messages"),
                    [T($"Jusqu'à demain, Kiwibi en garde un par minute : la courbe continue, mais un pic très court peut manquer."),
                     T($"Dans les réglages du capteur, choisissez un envoi toutes les 10 secondes ou plus.")], $"devices/{sensor.Id}", now, stop);
            await db.SaveChangesAsync(stop);
            await notifier.NotifyAsync(sensor.AccountId, sensor.PlaceId, "device", sensor.Id);
        }
    }

    /// <summary>Ceux que l'on croit là, et qui se taisent depuis trop longtemps.</summary>
    private static IQueryable<Device> Silent(KiwibiDbContext db, IQueryable<Device> devices, DateTimeOffset now) =>
        devices.Where(d => d.Bought && d.Online && db.Sensors.IgnoreQueryFilters()
            .Any(s => s.Id == d.Id && (s.LastMessageAt ?? s.CreatedAt).AddMinutes(s.SilentMinutes ?? s.UsualMinutes) < now));

    private async Task SilenceAsync(KiwibiDbContext db, Guid account, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        // Le compte est nommé : IgnoreQueryFilters, dans Silent, vaut pour toute la requête.
        var devices = await Silent(db, db.Devices.Where(d => d.AccountId == account && d.DeletedAt == null), now).ToListAsync(stop);
        foreach (var device in devices)
        {
            device.Online = false;
            db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = now, Type = EventType.Offline });
        }
        await db.SaveChangesAsync(stop);
        foreach (var device in devices) await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
    }
}
