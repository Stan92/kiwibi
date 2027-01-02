using System.Collections.Concurrent;
using System.Text.Json;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Webhooks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Webhooks;

/// <summary>
/// Branche les webhooks sur tout ce qui s'enregistre : événements des cartes, passages en ligne et hors ligne, fins de
/// commande, mesures, alertes. Une seule place, quel que soit le chemin qui écrit, et dans la même transaction.
/// Ce qu'une carte marque confidentiel ne part pas, sauf si un administrateur l'a ouvert (onglet « Description »).
/// </summary>
public sealed class WebhookTap(IConfiguration configuration, TimeProvider clock, CatalogCache catalogs) : SaveChangesInterceptor
{
    /// <summary>La dernière mesure envoyée, par webhook, appareil et mesure : gardé en mémoire, un redémarrage l'oublie.</summary>
    private readonly ConcurrentDictionary<(Guid Hook, string Device, string Metric), DateTimeOffset> _lastMeasure = new();

    private sealed record Happened(string Kind, Guid Account, string Device, string? Code, object Source);

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is KiwibiDbContext db) await TapAsync(db, cancellationToken);
        return result;
    }

    private async Task TapAsync(KiwibiDbContext db, CancellationToken stop)
    {
        var happened = Collect(db.ChangeTracker).ToList();
        if (happened.Count == 0) return;
        var accounts = happened.Select(h => h.Account).Distinct().ToList();
        var hooks = await db.Webhooks.IgnoreQueryFilters().AsNoTracking()
            .Where(w => accounts.Contains(w.AccountId) && w.State == WebhookState.Active).ToListAsync(stop);
        if (hooks.Count == 0) return;

        var ids = happened.Where(h => hooks.Any(w => w.AccountId == h.Account)).Select(h => h.Device).Distinct().ToList();
        var devices = await db.Devices.IgnoreQueryFilters().AsNoTracking().Include(d => d.Latest)
            .Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var places = await db.Places.IgnoreQueryFilters().AsNoTracking().Where(p => devices.Values.Select(d => d.PlaceId).Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new WebhookPlacePart(p.Id, p.Name), stop);
        var names = await db.Accounts.IgnoreQueryFilters().Where(a => accounts.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, stop);
        var rules = await RulesAsync(db, happened, stop);
        var outbox = new WebhookOutbox(db, configuration, clock);
        var now = clock.GetUtcNow();

        foreach (var account in accounts)
        {
            if (!hooks.Any(w => w.AccountId == account)) continue;
            // Les noms dans la langue du super administrateur : c'est la langue du compte.
            var language = (await AccountOwner.FindAsync(db, account, stop))?.User.Language;
            var catalog = await catalogs.GetAsync(language, stop);
            foreach (var h in happened.Where(h => h.Account == account))
            {
                if (!devices.TryGetValue(h.Device, out var device)) continue;
                var place = places.GetValueOrDefault(device.PlaceId);
                var subject = new WebhookSubject(account, device.PlaceId, device.Id, h.Code);
                var own = catalog.For(device.Contract);
                var data = Data(h, device, own, rules);
                if (data is null) continue;
                var parts = new WebhookParts(new WebhookAccountPart(account, names[account]), place, new WebhookDevicePart(device.Id, device.Name,
                    Categories.Of(device.Contract, device.Category, device.Latest.Select(l => l.Metric), device.Capabilities).Category));
                foreach (var hook in hooks.Where(w => w.AccountId == account && w.Kinds.Contains(h.Kind) && WebhookOutbox.Follows(w, h.Kind, subject)))
                {
                    if (h.Kind == WebhookKinds.MeasureUpdated && !MeasureDue(hook, device.Id, h.Code!, now)) continue;
                    outbox.Add(hook.Id, h.Kind, parts, data);
                }
            }
        }
    }

    private static IEnumerable<Happened> Collect(ChangeTracker tracker)
    {
        foreach (var entry in tracker.Entries<DeviceEvent>().Where(e => e.State == EntityState.Added && e.Entity.Type is not (EventType.LiveWatched or EventType.CardReplaced or EventType.WatchPaused or EventType.WatchResumed)))
        {
            var e = entry.Entity;
            var kind = e.Type switch
            {
                EventType.Online => WebhookKinds.DeviceOnline,
                EventType.Offline => WebhookKinds.DeviceOffline,
                EventType.Reported => WebhookKinds.DeviceEvent,
                _ => WebhookKinds.CommandDone,
            };
            yield return new Happened(kind, e.AccountId, e.DeviceId, e.Type == EventType.Reported ? e.Signal : e.Data.GetValueOrDefault("command"), e);
        }
        foreach (var entry in tracker.Entries<Measurement>().Where(e => e.State == EntityState.Added))
            yield return new Happened(WebhookKinds.MeasureUpdated, entry.Entity.AccountId, entry.Entity.DeviceId, entry.Entity.Metric, entry.Entity);
        foreach (var entry in tracker.Entries<Alert>())
        {
            var a = entry.Entity;
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var opened = entry.Property(x => x.OpenedAt);
            var closed = entry.Property(x => x.ClosedAt);
            var wasOpened = entry.State == EntityState.Modified && opened.OriginalValue is not null;
            var wasClosed = entry.State == EntityState.Modified && closed.OriginalValue is not null;
            if (a.OpenedAt is not null && !wasOpened) yield return new Happened(WebhookKinds.AlertOpened, a.AccountId, a.DeviceId, null, a);
            // Une alerte jamais ouverte (problème trop court) n'annonce pas sa fin.
            if (a.ClosedAt is not null && !wasClosed && a.OpenedAt is not null) yield return new Happened(WebhookKinds.AlertClosed, a.AccountId, a.DeviceId, null, a);
        }
    }

    private static async Task<Dictionary<Guid, AlertRule>> RulesAsync(KiwibiDbContext db, List<Happened> happened, CancellationToken stop)
    {
        var ids = happened.Select(h => h.Source).OfType<Alert>().Select(a => a.RuleId).Distinct().ToList();
        return ids.Count == 0 ? [] : await db.AlertRules.IgnoreQueryFilters().AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, stop);
    }

    /// <summary>Ce qui part, sans rien de confidentiel. Null : rien à envoyer (une mesure fermée).</summary>
    private static object? Data(Happened h, Device device, Catalog catalog, Dictionary<Guid, AlertRule> rules)
    {
        var view = device.Ai;
        switch (h.Source)
        {
            case Measurement m:
                if (view.Hides(m.Metric)) return null;
                var measure = catalog.Find(m.Metric, SignalKind.Measure);
                return new { code = m.Metric, name = measure?.Name, value = m.Value, unit = measure?.Unit, measuredAt = m.At };
            case Alert a:
                var rule = rules.GetValueOrDefault(a.RuleId);
                var hidden = rule?.Signal is { } signal && view.Hides(signal);
                return new
                {
                    rule = rule is null ? null : new { id = rule.Id, name = rule.Name, kind = JsonNamingPolicy.CamelCase.ConvertName(rule.Kind.ToString()), signal = rule.Signal },
                    // Le dernier signe de quelqu'un ne sort pas de Kiwibi.
                    since = rule?.Kind == AlertKind.Silence ? a.OpenedAt : a.Since, openedAt = a.OpenedAt, closedAt = a.ClosedAt, value = hidden ? null : a.Value, count = a.Count,
                };
            case DeviceEvent { Type: EventType.Reported } e:
                return new
                {
                    code = e.Signal, name = e.Signal is null ? null : catalog.Find(e.Signal, SignalKind.Event)?.Name,
                    data = view.Hides(e.Signal) ? null : e.Data, happenedAt = e.At,
                };
            case DeviceEvent { Type: EventType.Online or EventType.Offline } e:
                return new { online = e.Type == EventType.Online, changedAt = e.At };
            case DeviceEvent e:
                var order = catalog.FindOrder(e.Data.GetValueOrDefault("command"));
                var settings = e.Data.Where(p => p.Key is not ("command" or "error")
                    && !(order?.Parameters.FirstOrDefault(x => x.Code == p.Key) is { } parameter && view.Hides(order, parameter)))
                    .ToDictionary(p => p.Key, p => p.Value);
                return new
                {
                    command = order?.Code ?? e.Data.GetValueOrDefault("command"), name = order?.Name,
                    result = e.Type switch { EventType.CommandDone => "done", EventType.CommandFailed => "failed", _ => "expired" },
                    error = e.Data.GetValueOrDefault("error"), parameters = settings, finishedAt = e.At,
                };
            default:
                return null;
        }
    }

    /// <summary>Une mesure part au plus une fois par <see cref="Webhook.MeasureMinutes"/>, par appareil et par mesure.</summary>
    private bool MeasureDue(Webhook hook, string device, string metric, DateTimeOffset now)
    {
        var key = (hook.Id, device, metric);
        if (_lastMeasure.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(hook.MeasureMinutes)) return false;
        _lastMeasure[key] = now;
        return true;
    }
}
