using System.Globalization;
using System.Linq.Expressions;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Readings;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Diagnosis;
using Kiwibi.Core.Faults;
using Kiwibi.Core.Fleet;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Faults;

/// <summary>
/// Tient le journal des pannes. Les coupures, redémarrages et commandes viennent du journal des événements, lu depuis le
/// dernier passage ; batteries, capteurs bavards et mesures manquantes sont regardés de temps en temps. Tout est relu dans
/// la base : un redémarrage de Kiwibi ne fait rien oublier.
/// </summary>
public sealed class FaultWatcher(IServiceScopeFactory scopes, IAccountNotifier notifier, TimeProvider clock, ILogger<FaultWatcher> logger)
    : PeriodicService(TimeSpan.FromSeconds(10), "Journal des pannes remis à plus tard", logger)
{
    private const int MaxEvents = 1000;
    /// <summary>Un événement encore en cours d'enregistrement peut porter un identifiant plus ancien qu'un autre déjà visible.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(1);
    /// <summary>La relecture de tous les comptes avance par morceaux : une panne qui commence n'attend pas qu'elle finisse.</summary>
    private static readonly TimeSpan LookFor = TimeSpan.FromSeconds(5);
    private const int LookAtOnce = 25;
    private static readonly TimeSpan SweepEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan SweepReach = TimeSpan.FromHours(24);
    /// <summary>La cause d'une coupure de tout un lieu n'est connue qu'un moment après le retour des cartes.</summary>
    private static readonly TimeSpan LateCause = TimeSpan.FromMinutes(20);

    /// <summary>Ce qui commence ou finit une panne, dans le journal des événements.</summary>
    private static readonly Expression<Func<DeviceEvent, bool>> Counts = e =>
        e.Type == EventType.Offline || e.Type == EventType.Online || e.Type == EventType.CommandFailed || e.Type == EventType.CommandExpired
        || (e.Type == EventType.Reported && e.Signal == Restarts.Event);

    private readonly SemaphoreSlim _running = new(1);
    /// <summary>Les comptes qu'il reste à relire en entier.</summary>
    private readonly Queue<Guid> _left = new();
    private DateTimeOffset _lookedAt = DateTimeOffset.MinValue;

    /// <summary>Un compte, et s'il faut le regarder.</summary>
    private sealed class Candidate
    {
        public Guid Id { get; init; }
        public bool Equipped { get; init; }
        /// <summary>Il s'y est passé quelque chose depuis la dernière lecture.</summary>
        public bool Changed { get; init; }
    }

    private sealed record Watched(
        string Id, Guid PlaceId, bool Online, bool Linked, bool Bought, bool OffExpected, CardSwap? Swap, DateTimeOffset? LastSeenAt,
        List<LatestValue> Latest, List<Element> Elements);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    /// <param name="only">Pour les essais : ce compte seulement.</param>
    /// <param name="look">Pour les essais : avec tous les contrôles, ou seulement s'il vient de s'y passer quelque chose.</param>
    public async Task RunAsync(DateTimeOffset now, CancellationToken stop, Guid? only = null, bool look = true)
    {
        await _running.WaitAsync(stop);
        try
        {
            var upTo = Guid.CreateVersion7(now - Settle);
            if (only is { } one)
            {
                await EachAsync(look ? [one] : await AccountsAsync(a => a.Changed && a.Id == one), look);
                return;
            }
            // D'abord les comptes où il vient de se passer quelque chose ; puis, pendant quelques secondes, ceux à relire en entier.
            await EachAsync(await AccountsAsync(a => a.Changed), false);
            if (_left.Count == 0 && now - _lookedAt >= LookEvery)
            {
                foreach (var account in await AccountsAsync(a => a.Equipped)) _left.Enqueue(account);
                _lookedAt = now;
            }
            var started = clock.GetTimestamp();
            while (_left.Count > 0 && clock.GetElapsedTime(started) < LookFor)
                await EachAsync([.. Enumerable.Range(0, Math.Min(LookAtOnce, _left.Count)).Select(_ => _left.Dequeue())], true);

            Task EachAsync(IEnumerable<Guid> accounts, bool look) => EachAccountAsync(scopes, accounts, async (account, own) =>
            {
                foreach (var (place, device) in await FollowAsync(own, look, upTo, now, stop)) await notifier.NotifyAsync(account, place, "fault", device);
            });

            async Task<List<Guid>> AccountsAsync(Expression<Func<Candidate, bool>> which)
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
                return await db.Accounts.Where(a => a.SuspendedAt == null).Select(a => new Candidate
                {
                    Id = a.Id,
                    Equipped = db.Devices.IgnoreQueryFilters().Any(d => d.AccountId == a.Id),
                    // La date ne sert qu'à ne pas ouvrir tous les mois du journal ; avec une marge, car un événement trop récent pour la
                    // relecture horaire lui est antérieur, et reste à lire.
                    Changed = db.FaultCursors.IgnoreQueryFilters().Any(c => c.AccountId == a.Id
                            && db.Events.IgnoreQueryFilters().Where(Counts).Any(e => e.AccountId == a.Id && e.At >= c.SweptAt.AddHours(-1) && e.Id.CompareTo(c.EventId) > 0))
                        // Jamais suivi : un compte neuf, à son premier appareil.
                        || (!db.FaultCursors.IgnoreQueryFilters().Any(c => c.AccountId == a.Id) && db.Devices.IgnoreQueryFilters().Any(d => d.AccountId == a.Id)),
                }).Where(which).Select(c => c.Id).ToListAsync(stop);
            }
        }
        finally { _running.Release(); }
    }

    private static async Task<HashSet<(Guid Place, string Device)>> FollowAsync(IServiceProvider services, bool look, Guid upTo, DateTimeOffset now, CancellationToken stop)
    {
        var db = services.GetRequiredService<KiwibiDbContext>();
        var account = services.GetRequiredService<CurrentAccount>().Id!.Value;
        var cursor = await db.FaultCursors.SingleOrDefaultAsync(stop);
        if (cursor is null) db.FaultCursors.Add(cursor = new FaultCursor { AccountId = account });
        var devices = (await db.Devices.AsNoTracking().Select(d => new Watched(
                d.Id, d.PlaceId, d.Online, d.ProtectedSecret != null || d.Bought, d.Bought, d.OffExpected, d.Swap, d.LastSeenAt,
                d.Latest, d.Elements)).ToListAsync(stop)).ToDictionary(d => d.Id);
        // Sans filtre : celles d'un appareil mis à la corbeille doivent se fermer.
        var open = await db.OpenFaults.IgnoreQueryFilters().Where(f => f.AccountId == account).ToListAsync(stop);
        var changed = new HashSet<(Guid, string)>();
        var book = new Book(db, open, devices, changed);

        await ReadEventsAsync(db, cursor, book, upTo, stop);
        if (look)
        {
            await CheckOfflineAsync(db, services, book, now, stop);
            var limits = await services.GetRequiredService<FleetCache>().GetAsync(stop);
            Batteries(book, limits.BatteryPercent, now);
            await ChattyAsync(db, book, now, stop);
            if (now - cursor.SweptAt >= SweepEvery)
            {
                await MissingAsync(db, services.GetRequiredService<GapFinder>(), book, now, stop);
                cursor.SweptAt = now;
            }
        }
        Group(book);
        await db.SaveChangesAsync(stop);
        if (look) await NameCutsAsync(db, now, stop);
        return changed;
    }

    /// <summary>Les pannes en cours d'un compte, et ce qui leur arrive pendant ce passage.</summary>
    private sealed class Book(KiwibiDbContext db, List<OpenFault> open, Dictionary<string, Watched> devices, HashSet<(Guid, string)> changed)
    {
        public Dictionary<string, Watched> Devices => devices;
        public IReadOnlyList<OpenFault> Open => open;

        public OpenFault? Find(string device, FaultKind kind, string? element = null) =>
            open.Find(f => f.DeviceId == device && f.Kind == kind && f.Element == element);

        public void Start(OpenFault fault)
        {
            open.Add(fault);
            db.OpenFaults.Add(fault);
            Touch(fault.DeviceId);
        }

        public void End(OpenFault fault, DateTimeOffset at)
        {
            Forget(fault);
            db.Faults.Add(fault.End(at));
        }

        /// <summary>Ce n'était pas une panne : rien n'en reste.</summary>
        public void Forget(OpenFault fault)
        {
            open.Remove(fault);
            db.OpenFaults.Remove(fault);
            Touch(fault.DeviceId);
        }

        public void Note(Fault fault)
        {
            db.Faults.Add(fault);
            Touch(fault.DeviceId);
        }

        public void Touch(string device)
        {
            if (devices.TryGetValue(device, out var where)) changed.Add((where.PlaceId, device));
        }
    }

    private static async Task ReadEventsAsync(KiwibiDbContext db, FaultCursor cursor, Book book, Guid upTo, CancellationToken stop)
    {
        while (true)
        {
            var events = await db.Events.AsNoTracking()
                .Where(e => e.Id.CompareTo(cursor.EventId) > 0 && e.Id.CompareTo(upTo) < 0).Where(Counts)
                .OrderBy(e => e.Id).Take(MaxEvents).ToListAsync(stop);
            foreach (var e in events)
            {
                if (!book.Devices.TryGetValue(e.DeviceId, out var device)) continue;
                switch (e.Type)
                {
                    // Déliée, ou en cours de remplacement : quelqu'un l'a voulu.
                    case EventType.Offline when device is { Linked: true, Swap: null or { Answered: true } } && book.Find(device.Id, FaultKind.Offline) is null:
                        book.Start(new OpenFault { DeviceId = device.Id, Kind = FaultKind.Offline, Since = e.At });
                        break;
                    case EventType.Online when book.Find(device.Id, FaultKind.Offline) is { } cut:
                        await BackAsync(db, book, cut, e.At, e.Data.GetValueOrDefault("last_error"), stop);
                        break;
                    case EventType.CommandFailed or EventType.CommandExpired when e.Data.GetValueOrDefault("command") is { } command && command != Order.Unlink:
                        var data = new Dictionary<string, string> { [FaultBase.Command] = command };
                        if (e.Data.GetValueOrDefault("error") is { } error) data[FaultBase.Error] = error;
                        book.Note(new Fault
                        {
                            DeviceId = device.Id, Kind = FaultKind.Command, Element = e.Data.GetValueOrDefault(Elements.DataKey), Since = e.At, EndedAt = e.At, Data = data,
                            Cause = e.Type == EventType.CommandFailed ? FaultCause.Refused : FaultCause.NoAnswer,
                        });
                        break;
                    case EventType.Reported when Restarts.IsCrash(e.Data.GetValueOrDefault(Restarts.Reason)):
                        book.Note(new Fault
                        {
                            DeviceId = device.Id, Kind = FaultKind.Restart, Since = e.At, EndedAt = e.At, Cause = FaultRules.OfRestart(e.Data[Restarts.Reason]),
                        });
                        break;
                }
            }
            if (events.Count > 0) cursor.EventId = events[^1].Id;
            if (events.Count < MaxEvents) return;
        }
    }

    /// <summary>De retour : la cause vue par la carte elle-même vaut mieux que ce que Kiwibi en devinait.</summary>
    private static async Task BackAsync(KiwibiDbContext db, Book book, OpenFault cut, DateTimeOffset at, string? seen, CancellationToken stop)
    {
        if (await AskedAsync(db, cut, at, stop))
        {
            book.Forget(cut);
            return;
        }
        if (seen is not null && CardErrors.Causes.TryGetValue(seen, out var cause)) cut.Cause = FaultRules.Of(cause) ?? cut.Cause;
        book.End(cut, at);
    }

    /// <summary>Un redémarrage demandé, et revenu à temps ; ou une extinction demandée : pas une panne.</summary>
    private static async Task<bool> AskedAsync(KiwibiDbContext db, OpenFault cut, DateTimeOffset until, CancellationToken stop)
    {
        var (from, to) = (cut.Since.AddMinutes(-2), cut.Since.AddSeconds(30));
        var quick = until - cut.Since <= FaultRules.RestartTime;
        return await db.Commands.AnyAsync(c => c.DeviceId == cut.DeviceId && c.CreatedAt >= from && c.CreatedAt <= to
            && (c.Type == Order.Shutdown || (quick && c.Type == Order.Reboot)), stop);
    }

    /// <summary>Les coupures en cours : leur cause se précise, et certaines finissent sans qu'aucun retour n'ait été noté.</summary>
    private static async Task CheckOfflineAsync(KiwibiDbContext db, IServiceProvider services, Book book, DateTimeOffset now, CancellationToken stop)
    {
        foreach (var fault in book.Open.Where(f => !book.Devices.TryGetValue(f.DeviceId, out var d) || !d.Linked).ToList()) book.End(fault, now);
        foreach (var cut in book.Open.Where(f => f.Kind == FaultKind.Offline).ToList())
        {
            var device = book.Devices[cut.DeviceId];
            if (device.OffExpected && !device.Online) book.Forget(cut);
            // Son retour n'est pas au journal (Kiwibi redémarrait), ou pas encore lu : au passage suivant.
            else if (device.Online && now - cut.Since > LookEvery
                     && !await db.Events.AnyAsync(e => e.DeviceId == device.Id && e.Type == EventType.Online && e.At >= cut.Since, stop)) await BackAsync(db, book, cut, now, null, stop);
        }

        var cuts = book.Open.Where(f => f.Kind == FaultKind.Offline && !book.Devices[f.DeviceId].Online).ToList();
        if (cuts.Count == 0) return;
        var ids = cuts.Select(c => c.DeviceId).ToArray();
        var facts = await db.OfflineFacts.AsNoTracking().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, stop);
        var boxes = await db.Machines.AsNoTracking().Where(m => ids.Contains(m.DeviceId) && m.BoxId != null).ToDictionaryAsync(m => m.DeviceId, m => m.BoxId!, stop);
        var limits = await services.GetRequiredService<FleetCache>().GetAsync(stop);
        foreach (var cut in cuts)
        {
            var cause = boxes.TryGetValue(cut.DeviceId, out var box) ? book.Devices.GetValueOrDefault(box) is { Online: false } ? FaultCause.Box : FaultCause.Unknown
                : !book.Devices[cut.DeviceId].Bought && facts.TryGetValue(cut.DeviceId, out var fact) ? FaultRules.Of(Offline.Diagnose(fact.ToFacts(), limits, now).Cause)
                : FaultCause.Unknown;
            // Éteinte depuis Kiwibi.
            if (cause is null) book.Forget(cut);
            if (cause is not { } found || found == cut.Cause) continue;
            cut.Cause = found;
            book.Touch(cut.DeviceId);
        }
    }

    private static void Batteries(Book book, double limit, DateTimeOffset now)
    {
        // L'objet n'est plus là, ou ne donne plus son niveau.
        foreach (var gone in book.Open.Where(f => f is { Kind: FaultKind.Battery, Element: not null } && !book.Devices[f.DeviceId].Elements.Exists(e => e.Id == f.Element)).ToList())
            book.End(gone, now);
        foreach (var device in book.Devices.Values.Where(d => d.Linked))
        {
            var levels = device.Elements.Select(e => (Element: (string?)e.Id, Level: Level(e), At: device.LastSeenAt ?? now))
                .Concat(device.Latest.Where(l => l.Metric == BatteryReader.Metric).Select(l => (Element: (string?)null, Level: (double?)l.Value, l.At)));
            foreach (var (element, level, at) in levels)
            {
                if (level is not { } percent) continue;
                var fault = book.Find(device.Id, FaultKind.Battery, element);
                var text = Math.Round(percent).ToString(CultureInfo.InvariantCulture);
                if (fault is null && percent < limit)
                    book.Start(new OpenFault { DeviceId = device.Id, Kind = FaultKind.Battery, Element = element, Since = at, Data = { [FaultBase.Percent] = text } });
                else if (fault is not null && percent >= limit + FaultRules.BatteryMargin) book.End(fault, at);
                else if (fault is not null && fault.Data.GetValueOrDefault(FaultBase.Percent) != text) fault.Data = new() { [FaultBase.Percent] = text };
            }
        }
    }

    private static double? Level(Element element) =>
        element.State?.TryGetValue(BatteryReader.Metric, out var text) == true
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>La place d'une journée repart de zéro à minuit, temps universel : la panne finit avec elle.</summary>
    private static async Task ChattyAsync(KiwibiDbContext db, Book book, DateTimeOffset now, CancellationToken stop)
    {
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var thinned = await db.Sensors.AsNoTracking().Where(s => s.ThinnedAt >= today).ToDictionaryAsync(s => s.Id, s => s.ThinnedAt!.Value, stop);
        foreach (var fault in book.Open.Where(f => f.Kind == FaultKind.Chatty && !thinned.ContainsKey(f.DeviceId)).ToList())
            book.End(fault, new DateTimeOffset(fault.Since.UtcDateTime.Date.AddDays(1), TimeSpan.Zero));
        foreach (var (sensor, at) in thinned)
            if (book.Devices.ContainsKey(sensor) && book.Find(sensor, FaultKind.Chatty) is null)
                book.Start(new OpenFault { DeviceId = sensor, Kind = FaultKind.Chatty, Cause = FaultCause.TooMany, Since = at });
    }

    /// <summary>
    /// Les mesures qui manquent sur la dernière journée, sans que l'appareil ait été hors ligne. Tout est recalculé : des
    /// mesures arrivées en retard peuvent avoir rempli un trou déjà noté.
    /// </summary>
    private static async Task MissingAsync(KiwibiDbContext db, GapFinder gaps, Book book, DateTimeOffset now, CancellationToken stop)
    {
        var from = now - SweepReach;
        var known = await db.Faults.Where(f => f.EndedAt >= from && (f.Kind == FaultKind.Missing || f.Kind == FaultKind.Offline)).ToListAsync(stop);
        foreach (var device in book.Devices.Values)
        {
            if (!device.Linked) continue;
            var cuts = known.Where(f => f.DeviceId == device.Id && f.Kind == FaultKind.Offline).Select(f => (f.Since, Until: f.EndedAt))
                .Concat(book.Open.Where(f => f.DeviceId == device.Id && f.Kind == FaultKind.Offline).Select(f => (f.Since, Until: now))).ToList();
            var holes = new List<(string Metric, GapView Gap)>();
            var (arriving, judged) = (false, false);
            foreach (var latest in device.Latest)
            {
                if (await gaps.FindAsync(device.Id, latest.Metric, from, now, stop) is not { } found) continue;
                (arriving, judged) = (arriving || found.Arriving, judged || found.Judged);
                holes.AddRange(found.Gaps.Where(g => FaultRules.IsOwnFault(g.Cause) && !cuts.Exists(c => c.Since < g.Until && c.Until > g.Since)).Select(g => (latest.Metric, g)));
            }
            // D'autres mesures arrivent encore : au prochain passage.
            if (arriving) continue;

            var before = known.Where(f => f.DeviceId == device.Id && f.Kind == FaultKind.Missing).ToList();
            var lasting = book.Find(device.Id, FaultKind.Missing);
            var ongoing = false;
            foreach (var (since, until) in FaultRules.Merge(holes.Select(h => (h.Gap.Since, h.Gap.Until))))
            {
                var inside = holes.Where(h => h.Gap.Since < until && h.Gap.Until > since).ToList();
                var metrics = string.Join(',', inside.Select(h => h.Metric).Distinct().Order(StringComparer.Ordinal));
                var cause = inside.Exists(h => h.Gap.Cause == GapCause.TooMany) ? FaultCause.TooMany : FaultCause.Unknown;
                if (inside.Exists(h => h.Gap.Ongoing))
                {
                    ongoing = true;
                    if (lasting is null) book.Start(lasting = new OpenFault { DeviceId = device.Id, Kind = FaultKind.Missing, Cause = cause, Since = since, Data = { [FaultBase.Metrics] = metrics } });
                    else if (lasting.Data.GetValueOrDefault(FaultBase.Metrics) != metrics) lasting.Data = new() { [FaultBase.Metrics] = metrics };
                    continue;
                }
                if (lasting is not null && lasting.Since < until)
                {
                    book.End(lasting, until);
                    lasting = null;
                    continue;
                }
                var same = before.Find(f => f.Since < until && f.EndedAt > since);
                if (same is not null) before.Remove(same);
                else book.Note(new Fault { DeviceId = device.Id, Kind = FaultKind.Missing, Cause = cause, Since = since, EndedAt = until, Data = { [FaultBase.Metrics] = metrics } });
            }
            // Le trou en cours a été rempli, ou l'appareil est tombé : ce n'est plus cette panne-là.
            if (lasting is not null && !ongoing) book.Forget(lasting);
            if (!judged) continue;
            foreach (var filled in before.Where(f => f.Since >= from))
            {
                db.Faults.Remove(filled);
                book.Touch(device.Id);
            }
        }
    }

    /// <summary>Tombés ensemble dans un même lieu : une seule ligne. Même règle que pour les alertes.</summary>
    private static void Group(Book book)
    {
        var cuts = book.Open.Where(f => f.Kind == FaultKind.Offline && book.Devices.ContainsKey(f.DeviceId)).ToList();
        foreach (var together in Outages.Find(cuts.Select(c => new Fallen(c.DeviceId, book.Devices[c.DeviceId].PlaceId, c.Since))))
        {
            var members = together.ConvertAll(t => cuts.Find(c => c.DeviceId == t.DeviceId)!);
            if (members.TrueForAll(m => m.GroupId is not null)) continue;
            var group = members.Find(m => m.GroupId is not null)?.GroupId ?? Guid.CreateVersion7();
            foreach (var member in members) member.GroupId ??= group;
        }
    }

    /// <summary>Courant ou Internet : Kiwibi ne le sait qu'après le retour des cartes, la panne est déjà au journal.</summary>
    private static async Task NameCutsAsync(KiwibiDbContext db, DateTimeOffset now, CancellationToken stop)
    {
        var since = now - LateCause;
        foreach (var outage in await db.Outages.AsNoTracking().Where(o => o.EndedAt >= since && (o.Shared || o.Cause != OutageCause.Unknown)).ToListAsync(stop))
        {
            var cause = outage.Shared ? FaultCause.Kiwibi : outage.Cause == OutageCause.Power ? FaultCause.PowerCut : FaultCause.NetworkCut;
            var (from, to) = (outage.Since - Outages.Spread, outage.EndedAt);
            await db.Faults.Where(f => f.Kind == FaultKind.Offline && outage.Devices.Contains(f.DeviceId) && f.EndedAt >= from && f.Since >= from && f.Since <= to && f.Cause != cause)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Cause, cause), stop);
        }
    }
}
