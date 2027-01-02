using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Push;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Fleet;
using Kiwibi.Core.Modes;
using Kiwibi.Application.Notifications;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>
/// Applique les règles : ouvre une alerte quand un problème a duré assez, la ferme quand il a cessé, et prévient
/// par e-mail. Tout est relu dans la base à chaque passage : un redémarrage ne fait rien oublier.
/// </summary>
public sealed class AlertWatcher(
    IServiceScopeFactory scopes, IAccountNotifier notifier, CatalogCache catalogs, TimeProvider clock,
    QuietDigestSender digests, ILogger<AlertWatcher> logger, AccountMails? mails = null)
    : PeriodicService(TimeSpan.FromSeconds(10), "Surveillance des alertes remise à plus tard", logger)
{
    /// <summary>Sans nouvel événement pendant cette durée, son alerte se ferme. D'ici là, les suivants s'y ajoutent.</summary>
    public static readonly TimeSpan EventHold = TimeSpan.FromMinutes(15);
    /// <summary>Une carte de retour redit ses états un instant après s'être annoncée : d'ici là, les derniers connus datent d'avant.</summary>
    public static readonly TimeSpan StateHold = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MailLifetime = TimeSpan.FromDays(1);

    private readonly SemaphoreSlim _running = new(1);

    private sealed record Watched(string Id, Guid AccountId, Guid PlaceId, Guid? RoomId, bool Online, DateTimeOffset? LastSeenAt);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            // Une règle suspendue ne surveille plus rien.
            await db.Alerts.IgnoreQueryFilters().Where(a => a.OpenedAt == null && !a.Rule!.Enabled).ExecuteDeleteAsync(stop);
            await db.Alerts.IgnoreQueryFilters().Where(a => a.ClosedAt == null && !a.Rule!.Enabled)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.ClosedAt, now), stop);

            var accounts = await db.AlertRules.IgnoreQueryFilters().Where(r => r.Enabled)
                .Select(r => r.AccountId).Distinct().ToListAsync(stop);
            var shared = await OutageFollower.IsSharedAsync(db, now, stop);
            await EachAccountAsync(scopes, accounts, async (account, own) =>
            {
                foreach (var (place, device) in await ApplyRulesAsync(own.GetRequiredService<KiwibiDbContext>(), own.GetRequiredService<BatteryReader>(), shared, now, stop))
                    await notifier.NotifyAsync(account, place, "alert", device);
            });
            var pushes = scope.ServiceProvider.GetRequiredService<IPushSender>();
            await digests.SendAsync(db, pushes, now, stop);
            await SendAsync(db, pushes, now, stop);
        }
        finally { _running.Release(); }
    }

    /// <summary>Les règles d'un compte : la base ne montre ici que ses données.</summary>
    private async Task<List<(Guid Place, string Device)>> ApplyRulesAsync(
        KiwibiDbContext db, BatteryReader batteries, bool shared, DateTimeOffset now, CancellationToken stop)
    {
        var changed = new List<(Guid, string)>();
        var rules = await db.AlertRules.Where(r => r.Enabled).ToListAsync(stop);
        var devices = await db.Devices
            .Select(d => new Watched(d.Id, d.AccountId, d.PlaceId, d.RoomId, d.Online, d.LastSeenAt)).ToListAsync(stop);
        var latest = rules.Any(r => r.Kind.IsMeasured() || r.Kind == AlertKind.Battery)
            ? (await db.LatestValues.AsNoTracking().ToListAsync(stop)).ToLookup(l => l.DeviceId)
            : null;
        var current = (await db.Alerts.Where(a => a.ClosedAt == null).ToListAsync(stop))
            .ToDictionary(a => (a.RuleId, a.DeviceId, a.Element));
        var holders = await HoldersAsync(db, rules, stop);
        var modes = await db.PlaceModes.AsNoTracking().Where(m => m.Enabled).ToDictionaryAsync(m => m.PlaceId, m => m.Mode, stop);
        // Limitée à certains modes, une règle ne regarde plus rien dans les autres : ses alertes en cours se ferment.
        bool Covers(AlertRule rule, Watched device) => InScope(rule, device)
            && (rule.Modes.Length == 0 || !modes.TryGetValue(device.PlaceId, out var mode) || rule.Modes.Contains(mode));
        var events = await db.NewEventsAsync(rules, stop);
        var moves = await MovesAsync(db, rules, devices, Covers, latest, now, stop);
        // Seulement celles qu'une règle surveille, et qui parlent encore.
        string[] powered = [.. devices.Where(d => d.Online && rules.Any(r => r.Kind == AlertKind.Battery && Covers(r, d))
            && latest![d.Id].Any(l => l.Metric == BatteryReader.Metric)).Select(d => d.Id)];
        var ends = powered.Length == 0 ? [] : await batteries.ReadAsync(powered, now, stop);
        var opened = new List<(Alert Alert, Watched Device)>();
        var past = new PastMeasures(db, now);
        var late = await db.LateReadings.AsNoTracking().ToDictionaryAsync(l => l.DeviceId, stop);
        // Toutes arrivées : elles sont relues une fois, puis oubliées.
        var settledNow = late.Values.Where(l => now - l.LastAt >= LateReadings.Settle).ToList();
        foreach (var settled in settledNow)
        {
            late.Remove(settled.DeviceId);
            if (devices.Find(d => d.Id == settled.DeviceId) is not { } back) continue;
            foreach (var rule in rules.Where(r => r.Kind == AlertKind.Measure && Covers(r, back)))
            {
                var (told, ongoing) = await past.ReplayAsync(rule, back.Id, back.Online, settled, current.GetValueOrDefault((rule.Id, back.Id, null)), stop);
                if (told is not null)
                {
                    opened.Add((told, back));
                    changed.Add((back.PlaceId, back.Id));
                }
                if (ongoing is not null) current[(rule.Id, back.Id, null)] = ongoing;
            }
        }

        foreach (var rule in rules)
        {
            if (rule.Kind == AlertKind.Silence)
            {
                var witness = devices.Find(d => Covers(rule, d));
                var empty = witness is not null && modes.TryGetValue(witness.PlaceId, out var mode) && mode.IsEmpty();
                var step = await SilenceWatcher.FollowAsync(db, rule, current.Values.FirstOrDefault(a => a.RuleId == rule.Id), witness?.Id, empty, now, stop);
                if (step is null || devices.Find(d => d.Id == step.Alert.DeviceId) is not { } where) continue;
                // Son retour se dit aussi : quelqu'un attend de savoir.
                if (step.Told) opened.Add((step.Alert, where));
                changed.Add((where.PlaceId, where.Id));
                continue;
            }
            foreach (var device in devices.Where(d => Covers(rule, d)))
            {
                if (rule.Kind == AlertKind.State)
                {
                    var known = current.Values.Where(a => a.RuleId == rule.Id && a.DeviceId == device.Id).ToList();
                    var fresh = Follow(db, rule, device, holders.GetValueOrDefault(device.Id), known, now, out var moved);
                    opened.AddRange(fresh.Select(a => (a, device)));
                    if (moved) changed.Add((device.PlaceId, device.Id));
                    continue;
                }
                current.TryGetValue((rule.Id, device.Id, null), out var alert);
                var wasOpen = alert?.OpenedAt is not null;
                var seen = rule.IsMomentary() ? rule.Seen(device.Id, events).Count() : 0;
                var (active, since, value) = rule.Kind switch
                {
                    // Un appareil jamais vu n'est pas encore installé : ce n'est pas une panne.
                    AlertKind.Offline => (!device.Online && device.LastSeenAt is not null, device.LastSeenAt ?? now, null),
                    AlertKind.Measure => Measure(rule, device, latest!, late.GetValueOrDefault(device.Id), alert, now),
                    AlertKind.Change => Change(rule, device, moves, wasOpen, now),
                    AlertKind.Battery => Battery(rule, ends.GetValueOrDefault(device.Id), latest![device.Id], alert, now),
                    _ => (seen > 0 || (alert is not null && now - alert.LastAt < EventHold), now, null),
                };

                if (active)
                {
                    if (alert is null)
                    {
                        alert = new Alert { RuleId = rule.Id, DeviceId = device.Id, Since = since, LastAt = now };
                        db.Alerts.Add(alert);
                    }
                    if (rule.Kind != AlertKind.Event) alert.Value = value ?? alert.Value;
                    if (rule.Kind == AlertKind.Change) alert.Before ??= moves[(rule.Id, device.Id)].From;
                    if (seen > 0) (alert.Count, alert.LastAt) = (alert.Count + seen, now);
                    // Pour un retour en ligne, le délai porte sur l'absence, déjà vérifiée : on prévient tout de suite.
                    if (alert.OpenedAt is null && (rule.Kind is AlertKind.Online or AlertKind.Change or AlertKind.Battery || now - alert.Since >= TimeSpan.FromMinutes(rule.Minutes)))
                        alert.OpenedAt = now;
                    if (alert.OpenedAt is not null && !wasOpen) opened.Add((alert, device));
                }
                else if (alert is not null)
                {
                    End(db, alert, now);
                    if (rule.Kind == AlertKind.Change) alert.Value = moves[(rule.Id, device.Id)].Latest;
                }
                if (wasOpen != (alert?.OpenedAt is not null && alert.ClosedAt is null))
                    changed.Add((device.PlaceId, device.Id));
            }
            // « Même un instant » : ce qui a dépassé et est revenu entre deux passages.
            if (rule is { Kind: AlertKind.Measure, Minutes: 0 })
                foreach (var spike in await past.SpikesAsync(rule,
                    [.. devices.Where(d => Covers(rule, d) && !late.ContainsKey(d.Id) && !current.ContainsKey((rule.Id, d.Id, null))
                        && opened.All(o => o.Alert.RuleId != rule.Id || o.Device.Id != d.Id)).Select(d => d.Id)],
                    id => devices.Exists(d => d.Id == id && d.Online), stop))
                {
                    var where = devices.Find(d => d.Id == spike.DeviceId)!;
                    opened.Add((spike, where));
                    changed.Add((where.PlaceId, where.Id));
                }
            // Sorti de la pièce ou du lieu : la règle ne le regarde plus.
            foreach (var left in current.Values.Where(a => a.RuleId == rule.Id && devices.Find(d => d.Id == a.DeviceId) is { } d && !Covers(rule, d)))
                if (End(db, left, now)) changed.Add((devices.Find(d => d.Id == left.DeviceId)!.PlaceId, left.DeviceId));
            if (rule.IsMomentary() && events.Count > 0) rule.EventCursor = events[^1].Id;
        }

        var fallenAt = await GroupAsync(db, current.Values, opened, devices, shared, now, changed, stop);
        if (mails is not null) await PlanMailsAsync(db, opened, fallenAt, now, stop);
        await db.SaveChangesAsync(stop);
        // Après seulement : relues deux fois, elles ne préviennent qu'une. D'autres arrivées entre-temps le seront au prochain passage.
        foreach (var settled in settledNow)
            await db.LateReadings.Where(l => l.DeviceId == settled.DeviceId && l.LastAt == settled.LastAt).ExecuteDeleteAsync(stop);
        return changed;
    }

    /// <summary>
    /// Range les alertes d'une même coupure ensemble : la première parle pour toutes, les autres se taisent (elles
    /// quittent <paramref name="opened"/>, et ce qui était prévu pour elles est retiré).
    /// </summary>
    private static async Task<Dictionary<string, DateTimeOffset>> GroupAsync(
        KiwibiDbContext db, IEnumerable<Alert> current, List<(Alert Alert, Watched Device)> opened, List<Watched> devices, bool shared,
        DateTimeOffset now, List<(Guid, string)> changed, CancellationToken stop)
    {
        var places = devices.ToDictionary(d => d.Id, d => (d.PlaceId, d.Online));
        var followed = await OutageFollower.FollowAsync(db, places, shared, now, stop);
        var kinds = await db.AlertRules.Where(r => r.Enabled && (r.Kind == AlertKind.Offline || r.Kind == AlertKind.Online))
            .Select(r => new { r.Id, r.Kind, r.Urgent }).ToDictionaryAsync(r => r.Id, stop);
        var alerts = current.Concat(opened.Select(o => o.Alert)).DistinctBy(a => a.Id)
            .Where(a => a.OpenedAt is not null && kinds.ContainsKey(a.RuleId)).OrderBy(a => a.OpenedAt).ThenBy(a => a.Id).ToList();
        foreach (var outage in followed.Active)
        {
            foreach (var alert in alerts.Where(a => a.OutageId is null && a.ClosedAt is null && outage.Devices.Contains(a.DeviceId)
                         // Un retour d'avant la coupure n'en est pas la fin.
                         && (kinds[a.RuleId].Kind == AlertKind.Offline || a.Since >= outage.Since)))
            {
                alert.OutageId = outage.Id;
                if (kinds[alert.RuleId].Urgent) continue;
                var online = kinds[alert.RuleId].Kind == AlertKind.Online;
                if ((online ? outage.BackAlertId : outage.AlertId) is null)
                {
                    if (online) outage.BackAlertId = alert.Id;
                    else outage.AlertId = alert.Id;
                    continue;
                }
                opened.RemoveAll(o => o.Alert == alert);
                db.AlertDeliveries.RemoveRange(await db.AlertDeliveries.Where(d => d.AlertId == alert.Id).ToListAsync(stop));
            }
            if (outage.EndedAt is null) continue;

            // Ceux qui ne sont pas revenus : annoncés seuls, une fois.
            foreach (var alert in alerts.Where(a => a.OutageId == outage.Id && a.ClosedAt is null && !outage.Devices.Contains(a.DeviceId)
                         && kinds[a.RuleId].Kind == AlertKind.Offline))
            {
                alert.OutageId = null;
                if (outage.AlertId == alert.Id)
                {
                    outage.AlertId = await db.Alerts.Where(a => a.OutageId == outage.Id && a.Id != alert.Id && a.Rule!.Kind == AlertKind.Offline && !a.Rule.Urgent)
                        .OrderBy(a => a.OpenedAt).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(stop);
                    // Ce qui attendait la fin des heures calmes de quelqu'un dira aussi la coupure, par une autre de ses alertes.
                    if (outage.AlertId is { } spokesman)
                        foreach (var held in await db.AlertDeliveries.Where(d => d.AlertId == alert.Id).ToListAsync(stop))
                            db.AlertDeliveries.Add(new AlertDelivery { AlertId = spokesman, UserId = held.UserId, DueAt = held.DueAt, Held = held.Held });
                }
                if (!kinds[alert.RuleId].Urgent && opened.All(o => o.Alert != alert) && devices.Find(d => d.Id == alert.DeviceId) is { } late)
                    opened.Add((alert, late));
            }
            changed.Add((outage.PlaceId, outage.Devices.FirstOrDefault() ?? ""));
        }
        return followed.FallenAt;
    }

    /// <summary>D'où est partie chaque mesure surveillée pour sa vitesse, et de combien elle a bougé.</summary>
    private readonly record struct Move(double From, double Size, double Latest);

    private static async Task<Dictionary<(Guid Rule, string Device), Move>> MovesAsync(
        KiwibiDbContext db, List<AlertRule> rules, List<Watched> devices, Func<AlertRule, Watched, bool> covers, ILookup<string, LatestValue>? latest, DateTimeOffset now, CancellationToken stop)
    {
        var moves = new Dictionary<(Guid, string), Move>();
        foreach (var rule in rules.Where(r => r.Kind == AlertKind.Change))
        {
            // Des mesures d'avant une coupure plus longue que la durée surveillée ne comptent pas.
            var from = now.AddMinutes(-rule.Minutes);
            var ids = devices.Where(d => d.Online && covers(rule, d)).Select(d => d.Id).ToArray();
            if (ids.Length == 0) continue;
            var inner = rule.Signal + ".";
            var ranges = await db.Measurements.Where(m => ids.Contains(m.DeviceId) && m.At >= from && (m.Metric == rule.Signal || m.Metric.StartsWith(inner)))
                .GroupBy(m => new { m.DeviceId, m.Metric }).Select(g => new { g.Key.DeviceId, g.Key.Metric, Low = g.Min(m => m.Value), High = g.Max(m => m.Value) }).ToListAsync(stop);
            foreach (var range in ranges)
            {
                if (latest![range.DeviceId].FirstOrDefault(l => l.Metric == range.Metric && l.At >= from) is not { } last) continue;
                var (start, size) = Variations.Of(rule.Comparison!.Value, range.Low, range.High, last.Value);
                // De plusieurs sondes d'une même carte, celle qui bouge le plus.
                if (!moves.TryGetValue((rule.Id, range.DeviceId), out var before) || size > before.Size) moves[(rule.Id, range.DeviceId)] = new Move(start, size, last.Value);
            }
        }
        return moves;
    }

    private static (bool Active, DateTimeOffset Since, double? Value) Change(
        AlertRule rule, Watched device, Dictionary<(Guid Rule, string Device), Move> moves, bool open, DateTimeOffset now)
    {
        // Muet, ou sans mesure récente, on ne sait pas si elle bouge encore : une alerte ouverte le reste.
        if (!moves.TryGetValue((rule.Id, device.Id), out var move)) return (open, now, null);
        return Variations.Holds(move.Size, rule.Threshold!.Value, open) ? (true, now, move.Latest) : (false, now, null);
    }

    /// <summary>Ouverte, elle dure jusqu'à la recharge : éteinte ou posée, la carte n'a pas plus de batterie.</summary>
    private static (bool Active, DateTimeOffset Since, double? Value) Battery(
        AlertRule rule, BatteryForecast? forecast, IEnumerable<LatestValue> latest, Alert? alert, DateTimeOffset now)
    {
        var level = latest.FirstOrDefault(l => l.Metric == BatteryReader.Metric)?.Value;
        var near = forecast?.Left <= TimeSpan.FromMinutes(rule.Minutes);
        if (alert is null) return (near, now, level);
        // La prévision suit la recharge avec un peu de retard : fermer avant elle rouvrirait aussitôt la même alerte.
        if (!near && level is { } charged && BatteryForecast.IsCharged(alert.Value ?? charged, charged)) return (false, now, null);
        return (true, now, level < alert.Value ? level : null);
    }

    /// <remarks>Pour un état, une carte est regardée où qu'elle soit dans le lieu : ce qu'elle porte peut être rangé ailleurs qu'elle.</remarks>
    private static bool InScope(AlertRule rule, Watched device) => rule.DeviceId is { } id ? device.Id == id
        : device.PlaceId == rule.PlaceId && (rule.RoomId is null || rule.Kind == AlertKind.State || device.RoomId == rule.RoomId);

    /// <summary>Ce que portent les cartes dont un état est surveillé, et la pièce de ceux qui en ont une.</summary>
    private sealed record Holder(List<Element> Elements, DeviceContract? Contract, Dictionary<string, Guid> Rooms);

    private static async Task<Dictionary<string, Holder>> HoldersAsync(KiwibiDbContext db, List<AlertRule> rules, CancellationToken stop)
    {
        var watching = rules.Where(r => r.Kind == AlertKind.State).ToList();
        if (watching.Count == 0) return [];
        var (places, ids) = (watching.Select(r => r.PlaceId).ToList(), watching.Select(r => r.DeviceId).ToList());
        return (await db.Devices.AsNoTracking().Where(d => places.Contains(d.PlaceId) || ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Elements, d.Contract, Rooms = d.ElementRooms.Select(r => new { r.Element, r.RoomId }).ToList() }).ToListAsync(stop))
            .ToDictionary(d => d.Id, d => new Holder(d.Elements, d.Contract, d.Rooms.ToDictionary(r => r.Element, r => r.RoomId)));
    }

    /// <summary>
    /// Une règle d'état sur une carte : chaque élément a son décompte. Quand la carte ne dit plus l'état (hors ligne, ou à
    /// peine redémarrée), rien ne change ; à son retour, le décompte reprend, sans repartir de zéro si l'état est le même.
    /// </summary>
    /// <returns>Les alertes qui viennent de s'ouvrir.</returns>
    private static List<Alert> Follow(
        KiwibiDbContext db, AlertRule rule, Watched device, Holder? holder, List<Alert> known, DateTimeOffset now, out bool moved)
    {
        moved = false;
        var fresh = new List<Alert>();
        if (Elements.Split(rule.Signal) is not var (kind, code)) return fresh;
        var elements = (holder?.Elements ?? []).Where(e => e.Kind == kind && (rule.Element is null || e.Id == rule.Element)
            && (rule.RoomId is null || (holder!.Rooms.TryGetValue(e.Id, out var room) && room == rule.RoomId))).ToList();
        foreach (var element in elements)
        {
            var alert = known.Find(a => a.Element == element.Id);
            var there = device.Online ? Elements.IsIn(element, code, rule.State!) : null;
            if (there is null)
            {
                if (alert is not null) alert.Unsure = true;
                continue;
            }
            if (there == false)
            {
                if (alert is not null) moved |= End(db, alert, now);
                continue;
            }
            if (alert is null)
            {
                alert = new Alert { RuleId = rule.Id, DeviceId = device.Id, Element = element.Id, Since = now, LastAt = now - StateHold };
                db.Alerts.Add(alert);
            }
            else if (alert.Unsure) (alert.Unsure, alert.LastAt) = (false, now);
            alert.ElementName = Elements.Label(element, holder!.Contract?.Kinds?.FirstOrDefault(k => k.Kind == kind)?.Name ?? "").Trim();
            if (alert.OpenedAt is not null || now - alert.Since < TimeSpan.FromMinutes(rule.Minutes) || now - alert.LastAt < StateHold) continue;
            alert.OpenedAt = now;
            fresh.Add(alert);
            moved = true;
        }
        // Un élément retiré de sa carte n'a plus d'état ; rangé dans une autre pièce, il n'est plus surveillé.
        foreach (var gone in known.Where(a => elements.All(e => e.Id != a.Element))) moved |= End(db, gone, now);
        return fresh;
    }

    /// <summary>Vrai si l'alerte se voyait : sinon, le problème n'a pas duré assez et personne n'a été prévenu.</summary>
    private static bool End(KiwibiDbContext db, Alert alert, DateTimeOffset now)
    {
        if (alert.OpenedAt is null)
        {
            db.Alerts.Remove(alert);
            return false;
        }
        alert.ClosedAt = now;
        return true;
    }

    private static (bool Active, DateTimeOffset Since, double? Value) Measure(
        AlertRule rule, Watched device, ILookup<string, LatestValue> latest, LateReading? late, Alert? alert, DateTimeOffset now)
    {
        // Hors ligne, la dernière valeur est ancienne : elle ne prouve plus rien.
        if (!device.Online) return (false, now, null);
        // Elle envoie ce qu'elle avait gardé : on ne conclut rien avant d'avoir tout reçu.
        if (latest[device.Id].Any(l => Thresholds.Covers(rule.Signal!, l.Metric) && late.IsPast(l.At))) return (alert is not null, now, null);
        var passed = rule.Passed(latest[device.Id]);
        return passed.Count == 0 ? (false, now, null) : (true, now, rule.Comparison == Comparison.Above ? passed.Max() : passed.Min());
    }

    /// <summary>
    /// Un envoi par personne qui a accès au lieu et veut être prévenue, par e-mail ou sur un de ses appareils : tout
    /// de suite, ou après ses heures calmes.
    /// </summary>
    private static async Task PlanMailsAsync(
        KiwibiDbContext db, List<(Alert Alert, Watched Device)> opened, Dictionary<string, DateTimeOffset> fallenAt, DateTimeOffset now, CancellationToken stop)
    {
        var rules = opened.Select(o => o.Alert.RuleId).Distinct().ToArray();
        var known = rules.Length == 0 ? [] : await db.AlertRules.Where(r => rules.Contains(r.Id)).Select(r => new { r.Id, r.Kind, r.Urgent }).ToDictionaryAsync(r => r.Id, stop);
        var ids = opened.Select(o => o.Alert.Id).ToArray();
        var planned = ids.Length == 0 ? [] : (await db.AlertDeliveries.Where(d => ids.Contains(d.AlertId)).Select(d => new { d.AlertId, d.UserId }).ToListAsync(stop)).ToHashSet();
        foreach (var (alert, device) in opened)
        {
            var rule = known[alert.RuleId];
            // Muet depuis un instant : d'autres vont peut-être suivre, et il ne partirait alors qu'un message.
            var ready = rule is { Kind: AlertKind.Offline, Urgent: false } && fallenAt.TryGetValue(device.Id, out var fell) && Outages.KnownAt(fell) > now
                ? Outages.KnownAt(fell) : now;
            var people = await db.Memberships
                .Where(m => m.AccountId == device.AccountId && m.Account!.SuspendedAt == null && m.User!.Email != null
                            && (m.Role == MemberRole.SuperAdministrator
                                || db.PlaceAccess.Any(a => a.UserId == m.UserId && a.PlaceId == device.PlaceId)))
                .Select(m => new { m.UserId, Preference = db.AlertPreferences.FirstOrDefault(p => p.UserId == m.UserId) })
                .ToListAsync(stop);
            foreach (var person in people)
            {
                if (planned.Contains(new { AlertId = alert.Id, person.UserId }) || !await db.ReachableAsync(person.UserId, Topic.Alerts, stop)) continue;
                var wish = person.Preference ?? new AlertPreference();
                var due = rule.Urgent && wish.UrgentAnytime ? now
                    : QuietHours.NextAllowed(ready, wish.QuietFrom, wish.QuietTo, Zone(wish.TimeZone));
                db.AlertDeliveries.Add(new AlertDelivery { AlertId = alert.Id, UserId = person.UserId, DueAt = due.ToUniversalTime(), Held = due > ready });
            }
        }
    }

    private async Task SendAsync(KiwibiDbContext db, IPushSender pushes, DateTimeOffset now, CancellationToken stop)
    {
        // Ce qui part dans un résumé n'est pas envoyé ici (QuietDigestSender).
        var grouped = QuietDigestSender.Grouped(db, now);
        var due = await db.AlertDeliveries.IgnoreQueryFilters()
            .Include(d => d.User).Include(d => d.Alert!.Rule).Include(d => d.Alert!.Device).Include(d => d.Alert!.Outage)
            // Un retour fait partie d'une coupure : on attend de savoir si tout est revenu.
            .Where(d => d.DueAt <= now && !(d.Held && grouped.Contains(d.UserId))
                && !(d.Alert!.Outage != null && d.Alert.Outage.EndedAt == null && d.Alert.Rule!.Kind == AlertKind.Online && !d.Alert.Rule.Urgent))
            .OrderBy(d => d.DueAt).Take(50).ToListAsync(stop);
        if (due.Count == 0) return;
        var places = due.Select(d => d.Alert!.Device!.PlaceId).Distinct().ToArray();
        var names = await db.Places.IgnoreQueryFilters().Where(p => places.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var wishes = (await db.AlertPreferences.AsNoTracking().Where(p => due.Select(d => d.UserId).Contains(p.UserId)).ToListAsync(stop))
            .ToDictionary(p => p.UserId);

        var fallen = await AlertTexts.NamesAsync(db, due.Select(d => d.Alert!), stop);
        foreach (var delivery in due)
        {
            var wish = wishes.GetValueOrDefault(delivery.UserId) ?? new AlertPreference();
            var (alert, zone) = (delivery.Alert!, Zone(wish.TimeZone));
            // Les noms des mesures dans la langue de la personne.
            var catalog = await catalogs.GetAsync(delivery.User!.Language, stop);
            var (title, lines) = AlertTexts.Say(alert, names.GetValueOrDefault(alert.Device!.PlaceId), fallen, catalog, zone);
            var urgent = alert.Rule!.Urgent;
            var choice = await db.ChoiceAsync(delivery.UserId, Topic.Alerts, stop);
            if (!delivery.Pushed && Topics.Wants(choice, Topic.Alerts, Channel.Push))
            {
                var language = delivery.User!.Language;
                await pushes.SendAsync(delivery.UserId,
                    new PushNote((urgent ? T($"Urgent : {title}") : title).In(language), string.Join("\n", lines.Select(l => l.In(language))), "/alerts", alert.Id.ToString()), stop);
                delivery.Pushed = true;
            }
            // Envoyé, pas voulu, ou trop vieux pour être utile : dans tous ces cas, on ne le garde pas.
            var mailed = mails is null || !Topics.Wants(choice, Topic.Alerts, Channel.Email) || await mails.AlertAsync(delivery.User!, title, lines, urgent, stop);
            if (mailed || now - delivery.DueAt > MailLifetime) db.AlertDeliveries.Remove(delivery);
        }
        await db.SaveChangesAsync(stop);
    }

    private static TimeZoneInfo Zone(string id) => LocalTimes.Zone(id);
}
