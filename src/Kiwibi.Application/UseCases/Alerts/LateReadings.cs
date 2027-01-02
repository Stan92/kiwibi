using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>Les mesures gardées par une carte pendant une coupure, et envoyées à son retour.</summary>
internal static class LateReadings
{
    /// <summary>Plus vieille que cela à son arrivée, une mesure est en retard.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(2);
    /// <summary>Plus aucune depuis ce temps : elles sont toutes arrivées.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(1);

    /// <summary>Note ces mesures en retard, pour les relire une fois toutes arrivées.</summary>
    public static Task NoteAsync(KiwibiDbContext db, Device device, DateTimeOffset from, DateTimeOffset to, DateTimeOffset receivedAt, CancellationToken stop)
    {
        var (first, last, now) = (from.ToUniversalTime(), to.ToUniversalTime(), receivedAt.ToUniversalTime());
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO "LateReadings" ("DeviceId", "AccountId", "From", "To", "FirstAt", "LastAt")
            VALUES ({device.Id}, {device.AccountId}, {first}, {last}, {now}, {now})
            ON CONFLICT ("DeviceId") DO UPDATE SET "From" = least("LateReadings"."From", excluded."From"),
                "To" = greatest("LateReadings"."To", excluded."To"), "LastAt" = greatest("LateReadings"."LastAt", excluded."LastAt")
            """, stop);
    }

    /// <summary>Compte ces mesures, à l'heure où elles ont été faites.</summary>
    public static async Task CountAsync(KiwibiDbContext db, IEnumerable<(Device Device, DateTimeOffset Hour, int Count)> late, CancellationToken stop)
    {
        foreach (var (device, hour, count) in late.OrderBy(l => l.Device.Id, StringComparer.Ordinal).ThenBy(l => l.Hour))
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "ReadingHours" ("DeviceId", "Hour", "AccountId", "Late", "Skipped") VALUES ({device.Id}, {hour}, {device.AccountId}, {count}, 0)
                ON CONFLICT ("DeviceId", "Hour") DO UPDATE SET "Late" = "ReadingHours"."Late" + excluded."Late"
                """, stop);
    }

    /// <summary>Note ce qu'un boîtier a dû jeter. Il redonne les mêmes totaux à chaque état : seul un total plus grand s'écrit.</summary>
    public static Task CountLostAsync(KiwibiDbContext db, Device device, IReadOnlyDictionary<DateTimeOffset, int> lost, CancellationToken stop)
    {
        var (hours, counts) = (lost.Keys.Select(h => h.ToUniversalTime()).Order().ToArray(), lost.OrderBy(l => l.Key).Select(l => l.Value).ToArray());
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ReadingHours" ("DeviceId", "Hour", "AccountId", "Late", "Skipped", "Lost")
            SELECT {device.Id}, l.hour, {device.AccountId}, 0, 0, l.count FROM unnest({hours}, {counts}) AS l(hour, count)
            ON CONFLICT ("DeviceId", "Hour") DO UPDATE SET "Lost" = excluded."Lost" WHERE "ReadingHours"."Lost" < excluded."Lost"
            """, stop);
    }

    /// <summary>
    /// Une carte vide ce qu'elle avait gardé : sa « dernière valeur » raconte hier. Une carte dont l'horloge retarde
    /// toujours d'autant ne rattrape rien, et reste surveillée comme les autres.
    /// </summary>
    public static bool IsPast(this LateReading? late, DateTimeOffset at) =>
        late is not null && at <= late.To && late.To - late.From > 2 * (late.LastAt - late.FirstAt) + TimeSpan.FromMinutes(1);
}

/// <summary>Ce qu'une règle de seuil n'a pas pu voir au passage : une pointe entre deux passages, ou une coupure.</summary>
internal sealed class PastMeasures(KiwibiDbContext db, DateTimeOffset now)
{
    /// <summary>La ligne d'une minute porte l'heure de son début, et un capteur est lu quelques secondes après.</summary>
    private static readonly TimeSpan SpikeReach = TimeSpan.FromMinutes(3);

    /// <summary>Un dépassement déjà fini : l'alerte naît fermée, avec ses vraies heures. Ce qui est rendu reste à annoncer.</summary>
    /// <param name="online">Ceux qui répondent encore.</param>
    public async Task<List<Alert>> SpikesAsync(AlertRule rule, string[] devices, Func<string, bool> online, CancellationToken stop)
    {
        var told = new List<Alert>();
        if (devices.Length == 0) return told;
        var from = now - SpikeReach;
        foreach (var group in (await ReadAsync(rule, devices, from, stop)).GroupBy(r => r.DeviceId))
        {
            // La dernière valeur dépasse toujours : elle vient d'arriver, et le prochain passage ouvrira une alerte ordinaire.
            if (online(group.Key) && group.GroupBy(r => r.Metric).Any(m => rule.Comparison!.Value.Passed(m.Last().Sample.Value, rule.Threshold!.Value))) continue;
            var passed = group.Where(r => rule.Comparison!.Value.Passed(Worst(rule, r.Sample), rule.Threshold!.Value)).ToList();
            if (passed.Count == 0) continue;
            var known = await KnownAsync(rule, group.Key, from - Excesses.Merge, stop);
            if (known.Any(a => a.ClosedAt is null)) continue;
            foreach (var spike in passed)
            {
                var peak = Worst(rule, spike.Sample);
                // Peu après une alerte, ce n'est pas un nouveau problème : elle retient seulement la pointe.
                if (known.Find(a => a.ClosedAt + Excesses.Merge > spike.Sample.At) is { } near)
                {
                    near.Value = Farthest(rule, near.Value ?? peak, peak);
                    if (near.ClosedAt < spike.Sample.At) near.ClosedAt = now;
                    continue;
                }
                var alert = Past(rule, group.Key, new Excess(spike.Sample.At, now, peak, false));
                known.Add(alert);
                told.Add(alert);
            }
        }
        return told;
    }

    /// <summary>Relit ce qui est arrivé en retard. Un seul message par règle et par appareil, même pour plusieurs dépassements.</summary>
    /// <param name="current">Son alerte en cours ou en attente. Si le problème dure encore, elle prend son vrai début, et s'ouvre comme d'habitude.</param>
    /// <returns>Le dépassement à annoncer, et l'alerte en attente quand il dure encore.</returns>
    public async Task<(Alert? Told, Alert? Ongoing)> ReplayAsync(AlertRule rule, string device, bool online, LateReading late, Alert? current, CancellationToken stop)
    {
        var from = late.From.AddMinutes(-rule.Minutes) - Excesses.Merge;
        if (from < rule.CreatedAt) from = rule.CreatedAt;
        // Une horloge qui retarde un peu : l'alerte déjà donnée porte l'heure de Kiwibi, pas celle de la carte.
        var lag = late.LastAt - late.To < Excesses.Merge ? late.LastAt - late.To : TimeSpan.Zero;
        var found = (await ReadAsync(rule, [device], from, stop)).GroupBy(r => r.Metric)
            .SelectMany(g => Excesses.Find([.. g.Select(r => r.Sample)], rule.Comparison!.Value, rule.Threshold!.Value, rule.Minutes))
            .Where(e => e.Until >= late.From && e.Since <= late.To).OrderByDescending(e => e.Until - e.Since).ToList();
        if (found.Count == 0) return default;

        var known = await KnownAsync(rule, device, from - lag, stop);
        if (current is not null && !known.Contains(current)) known.Add(current);
        var (fresh, ongoing) = (new List<Alert>(), (Alert?)null);
        foreach (var excess in found)
        {
            if (excess.Ongoing && online)
            {
                ongoing ??= current;
                if (ongoing is null)
                {
                    ongoing = new Alert { RuleId = rule.Id, DeviceId = device, Since = excess.Since, LastAt = now };
                    db.Alerts.Add(ongoing);
                    known.Add(ongoing);
                }
                if (excess.Since < ongoing.Since) ongoing.Since = excess.Since;
                continue;
            }
            // Déjà dit avant la coupure : ses heures deviennent les vraies, sans second message.
            if (known.Find(a => a.Since - lag <= excess.Until && (a.ClosedAt ?? now) + lag >= excess.Since) is { } same)
            {
                if (excess.Since < same.Since) same.Since = excess.Since;
                if (same.ClosedAt < excess.Until) same.ClosedAt = excess.Until;
                if (same.OpenedAt is not null) same.Value = Farthest(rule, same.Value ?? excess.Peak, excess.Peak);
                continue;
            }
            var alert = Past(rule, device, excess);
            known.Add(alert);
            fresh.Add(alert);
        }
        if (fresh.Count > 1) fresh[0].Count = fresh.Count;
        return (fresh.FirstOrDefault(), ongoing);
    }

    private Alert Past(AlertRule rule, string device, Excess excess)
    {
        var alert = new Alert { RuleId = rule.Id, DeviceId = device, Since = excess.Since, LastAt = now, OpenedAt = now, ClosedAt = excess.Until, Value = excess.Peak };
        db.Alerts.Add(alert);
        return alert;
    }

    private Task<List<Alert>> KnownAsync(AlertRule rule, string device, DateTimeOffset from, CancellationToken stop) =>
        db.Alerts.Where(a => a.RuleId == rule.Id && a.DeviceId == device && a.OpenedAt != null && (a.ClosedAt == null || a.ClosedAt >= from)).ToListAsync(stop);

    private sealed record Row(string DeviceId, string Metric, Sample Sample);

    private async Task<List<Row>> ReadAsync(AlertRule rule, string[] devices, DateTimeOffset from, CancellationToken stop)
    {
        var inner = rule.Signal + ".";
        return (await db.Measurements.AsNoTracking()
                .Where(m => devices.Contains(m.DeviceId) && m.At >= from && m.At >= rule.CreatedAt && (m.Metric == rule.Signal || m.Metric.StartsWith(inner)))
                .OrderBy(m => m.At).Select(m => new { m.DeviceId, m.Metric, m.At, m.Value, m.Low, m.High }).ToListAsync(stop))
            .ConvertAll(m => new Row(m.DeviceId, m.Metric, new Sample(m.At, m.Value, m.Low ?? m.Value, m.High ?? m.Value)));
    }

    private static double Worst(AlertRule rule, Sample s) => rule.Comparison == Comparison.Above ? s.High : s.Low;
    private static double Farthest(AlertRule rule, double a, double b) => rule.Comparison == Comparison.Above ? Math.Max(a, b) : Math.Min(a, b);
}
