using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Reports;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Readings;

/// <summary>Rassemble ce que raconte le rapport PDF. Les mesures sont lues l'une après l'autre : un an n'en tient qu'une à la fois en mémoire.</summary>
public sealed class MeasureReporter(KiwibiDbContext db, CurrentAccount account, GapFinder gaps, PhotoSafe safe, TimeProvider clock)
{
    /// <summary>Une page chacune : au-delà, personne ne lirait. Le rapport dit combien sont laissées de côté.</summary>
    public const int MaxSections = 40;
    private const int MaxGaps = 2000;

    // Dessiné d'un bloc en mémoire : la bibliothèque n'écrit pas au fil de l'eau vers un navigateur.
    internal async Task WriteAsync(Stream output, List<MeasureSource> sources, Span period, TimeZoneInfo zone, string language, CancellationToken stop) =>
        await output.WriteAsync(ReportPdf.Draw(await GatherAsync(sources, period, zone, language, stop)), stop);

    internal async Task<ReportContent> GatherAsync(List<MeasureSource> sources, Span period, TimeZoneInfo zone, string language, CancellationToken stop)
    {
        var (from, to, ids) = (period.From.ToUniversalTime(), period.To.ToUniversalTime(), sources.Select(s => s.Device).Distinct().ToArray());
        var received = (await db.Measurements.Where(m => ids.Contains(m.DeviceId) && m.At >= from && m.At < to)
            .Select(m => new { m.DeviceId, m.Metric }).Distinct().ToListAsync(stop)).Select(m => (m.DeviceId, m.Metric)).ToHashSet();
        // Une mesure que l'appareil n'envoie plus n'a pas sa page ; un appareil resté muet en a une, sinon on le croirait oublié.
        var told = sources.GroupBy(s => s.Device)
            .SelectMany(g => g.Where(s => received.Contains((s.Device, s.Metric))).DefaultIfEmpty(g.First())).ToList();

        var limits = await LimitsAsync(ids, stop);
        var sections = new List<ReportSection>();
        foreach (var source in told.Take(MaxSections))
        {
            var samples = (await db.Measurements.AsNoTracking().Where(m => m.DeviceId == source.Device && m.Metric == source.Metric && m.At >= from && m.At < to)
                .OrderBy(m => m.At).Select(m => new { m.At, m.Value, m.Low, m.High }).ToListAsync(stop)).ConvertAll(m => new Sample(m.At, m.Value, m.Low ?? m.Value, m.High ?? m.Value));
            var missing = samples.Count == 0 ? null : await gaps.FindAsync(source.Device, source.Metric, from, to, stop, MaxGaps);
            var holes = (missing?.Gaps ?? []).Select(g => (g.Since > from ? g.Since : from, g.Until < to ? g.Until : to)).OrderBy(h => h.Item1).ToList();
            var (min, max) = limits(source);
            sections.Add(new ReportSection(source.Name, source.Place, source.Measure, source.Unit, source.Decimals, min, max,
                Report.Build(samples, min, max, holes, period, zone), missing is { Judged: true } ? missing.Missing : null, holes));
        }
        var name = await db.Accounts.Where(a => a.Id == account.Id).Select(a => a.Name).SingleAsync(stop);
        var logo = await db.AccountLogos.AsNoTracking().Select(l => l.Content).SingleOrDefaultAsync(stop) is { } closed ? safe.Open(closed) : null;
        return new ReportContent(name, period, zone, language, clock.GetUtcNow(), logo, sections, told.Count - sections.Count);
    }

    /// <summary>
    /// Les limites sont celles des règles d'alerte en service que la personne voit. La plus proche l'emporte (l'appareil, puis sa
    /// pièce, puis son lieu), et à distance égale la plus sévère. Une règle limitée à un mode de la maison ne vaut pas tout le temps.
    /// </summary>
    private async Task<Func<MeasureSource, (Limit? Min, Limit? Max)>> LimitsAsync(string[] ids, CancellationToken stop)
    {
        var where = await db.Devices.Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.PlaceId, d.RoomId }).ToDictionaryAsync(d => d.Id, stop);
        var rules = (await db.AlertRules.AsNoTracking().Where(r => r.Kind == AlertKind.Measure && r.Enabled && r.Threshold != null).ToListAsync(stop)).Where(r => r.Modes.Length == 0).ToList();
        return source =>
        {
            var device = where[source.Device];
            var own = rules.Where(r => (r.Signal == source.Metric || source.Metric.StartsWith(r.Signal + ".", StringComparison.Ordinal))
                && (r.DeviceId is { } id ? id == device.Id : r.PlaceId == device.PlaceId && (r.RoomId is null || r.RoomId == device.RoomId))).ToList();
            Limit? Nearest(Comparison way) => own.Where(r => r.Comparison == way)
                .OrderBy(r => r.DeviceId is not null ? 0 : r.RoomId is not null ? 1 : 2).ThenBy(r => way == Comparison.Above ? r.Threshold : -r.Threshold)
                .Select(r => (Limit?)new Limit(r.Threshold!.Value, r.Minutes)).FirstOrDefault();
            var (min, max) = (Nearest(Comparison.Below), Nearest(Comparison.Above));
            // « Prévenir sous 18 » et « prévenir au-dessus de 10 » ne dessinent pas de zone permise.
            return min is { } low && max is { } high && low.Threshold >= high.Threshold ? (null, null) : (min, max);
        };
    }
}
