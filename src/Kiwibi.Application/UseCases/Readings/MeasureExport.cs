using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Files;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Reports;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Readings;

/// <summary>Toutes les mesures gardées, ou une ligne par heure ou par jour.</summary>
public enum ExportDetail { All, Hourly, Daily }

/// <summary>À qui vont les mesures : à la personne, à l'assistant, ou hors de Kiwibi. Les deux derniers ne voient rien de confidentiel.</summary>
internal enum MeasureReader { Person, Assistant, Outside }

public enum ExportFormat { Excel, Csv, Pdf, Json }

internal sealed record MeasureSource(string Device, string Name, string Place, string Metric, string Measure, string? Unit, int Decimals);

/// <summary>Une mesure en JSON. Les noms des champs ne changent jamais : un programme les lit.</summary>
/// <param name="Measure">Le code de la grandeur, « temperature » ; <paramref name="Name"/> est son nom dans la langue demandée.</param>
/// <param name="Average">La moyenne de la durée demandée ; pour toutes les mesures, la valeur gardée.</param>
public sealed record MeasureRow(
    string DeviceId, string Device, string Place, string Measure, string Name, string? Unit, DateTimeOffset At, double Average, double Min, double Max);

/// <param name="Cause">Le code ; <paramref name="Explanation"/> le dit en clair.</param>
public sealed record MissingRow(
    string DeviceId, string Device, string Place, string Measure, string Name, DateTimeOffset From, DateTimeOffset To, GapCause Cause, string Explanation);

/// <param name="Metrics">Les mesures choisies ; null : toutes celles de l'appareil.</param>
public sealed record ExportedDevice(string Id, List<string>? Metrics = null);

/// <param name="Rows">Le nombre de lignes de mesures ; pour « une ligne par heure », le plus qu'il puisse y en avoir.</param>
public sealed record MeasureFile(string Name, string ContentType, long Rows, Func<Stream, CancellationToken, Task> WriteAsync);

/// <summary>
/// Prépare un fichier de mesures : une feuille « Mesures », et une feuille « Ce qui manque », sans laquelle on croirait que tout y est.
/// La base ne rend que ce que la personne a le droit de voir.
/// </summary>
public sealed class MeasureExporter(KiwibiDbContext db, CurrentAccount account, GapFinder gaps, MeasureReporter reporter, CatalogCache catalogs, TimeProvider clock)
{
    public const int MaxDevices = 10;
    private const int MaxGaps = 2000;

    /// <param name="forAssistant">Seulement ce qui est ouvert aux IA : rien de confidentiel.</param>
    public async Task<Result<MeasureFile>> PrepareAsync(
        IReadOnlyList<ExportedDevice> devices, Span period, TimeZoneInfo zone, ExportDetail detail, ExportFormat format, string language, bool forAssistant, CancellationToken stop,
        int most = MaxDevices)
    {
        if (devices.Count == 0 || devices.Count > most) return Error.Invalid(T($"Choisissez de 1 à {most} appareils."));
        if (await SourcesAsync(devices, language, forAssistant ? MeasureReader.Assistant : MeasureReader.Person, stop) is not { } sources) return Error.NotFound;
        if (sources.Count == 0) return Error.Invalid(T("Choisissez au moins une mesure."));

        var now = clock.GetUtcNow();
        if (period.To > now) period = period with { To = now };
        if (period.From >= period.To) return Error.Invalid(T("Cette période n'a pas encore commencé."));
        var ids = sources.Select(s => s.Device).Distinct().ToArray();
        var rows = await CountAsync(sources, period, detail, stop);
        // Plus qu'Excel n'accepte : d'autres logiciels le liront.
        if (format == ExportFormat.Excel && rows > ExcelFile.MaxRows - 100) format = ExportFormat.Csv;

        var title = ids.Length == 1 ? sources[0].Name : T($"Mesures de {ids.Length} appareils").In(language);
        var (first, last) = (Local(period.From, zone), Local(period.To.AddSeconds(-1), zone));
        var name = FileNames.Clean($"Kiwibi - {title} - {first:yyyy-MM-dd} - {last:yyyy-MM-dd}", 110) + format switch { ExportFormat.Excel => ".xlsx", ExportFormat.Pdf => ".pdf", _ => ".zip" };
        if (format == ExportFormat.Pdf)
            return new MeasureFile(name, ReportPdf.ContentType, rows, (output, cancel) => reporter.WriteAsync(output, sources, period, zone, language, cancel));
        if (format == ExportFormat.Json)
            return new MeasureFile(name, JsonRows.ContentType, rows, (output, cancel) => JsonRows.ZipAsync(output, "measures",
                new { From = TimeZoneInfo.ConvertTime(period.From, zone), To = TimeZoneInfo.ConvertTime(period.To, zone), TimeZone = zone.Id, detail, PreparedAt = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone) },
                [new("measures", RowsAsync(sources, period, zone, detail, cancel)), new("missing", MissingAsync(sources, period, zone, language, cancel))], cancel));
        return new MeasureFile(name, format == ExportFormat.Excel ? ExcelFile.ContentType : CsvFile.ContentType, rows,
            (output, cancel) => WriteAsync(output, sources, period, zone, detail, format, language, cancel));
    }

    /// <summary>Pour un tableur ou un programme : les mesures de ses appareils, rien de confidentiel.</summary>
    /// <param name="devices">Vide : tous ceux qu'il voit.</param>
    /// <param name="codes">« temperature » prend aussi « temperature.outside » ; vide : toutes.</param>
    public async Task<Result<IAsyncEnumerable<MeasureRow>>> OpenAsync(
        string[] devices, string[] codes, Span period, TimeZoneInfo zone, ExportDetail detail, string language, int most, CancellationToken stop)
    {
        if (await SourcesAsync(devices.Length == 0 ? null : [.. devices.Select(d => new ExportedDevice(d))], language, MeasureReader.Outside, stop) is not { } sources)
            return Error.NotFound;
        if (codes.Length > 0) sources.RemoveAll(s => !codes.Any(c => s.Metric == c || s.Metric.StartsWith(c + ".", StringComparison.Ordinal)));
        return await CountAsync(sources, period, detail, stop) > most
            ? Error.Invalid(T($"Trop de lignes pour une seule lecture ({most} au plus). Demandez moins de jours, moins d'appareils, ou « detail=day »."))
            : new Result<IAsyncEnumerable<MeasureRow>>(RowsAsync(sources, period, zone, detail, stop), null);
    }

    /// <summary>Le nombre de lignes, ou le plus qu'il puisse y en avoir : deux appareils peuvent ne pas avoir les mêmes mesures choisies.</summary>
    private async Task<long> CountAsync(List<MeasureSource> sources, Span period, ExportDetail detail, CancellationToken stop)
    {
        var length = period.To - period.From;
        if (detail != ExportDetail.All) return sources.Count * (long)Math.Ceiling((detail == ExportDetail.Daily ? length.TotalDays : length.TotalHours) + 1);
        var (ids, metrics, from, to) = (sources.Select(s => s.Device).Distinct().ToArray(), sources.Select(s => s.Metric).Distinct().ToArray(),
            period.From.ToUniversalTime(), period.To.ToUniversalTime());
        return await db.Measurements.LongCountAsync(m => ids.Contains(m.DeviceId) && metrics.Contains(m.Metric) && m.At >= from && m.At < to, stop);
    }

    /// <summary>Les mesures choisies, par nom d'appareil. Null si l'un d'eux n'est pas visible par la personne.</summary>
    /// <param name="devices">Null : tous ceux qu'elle voit.</param>
    private async Task<List<MeasureSource>?> SourcesAsync(IReadOnlyList<ExportedDevice>? devices, string language, MeasureReader reader, CancellationToken stop)
    {
        var ids = devices?.Select(d => d.Id).Distinct().ToArray();
        var found = await db.Devices.AsNoTracking().Where(d => (ids == null || ids.Contains(d.Id)) && (reader != MeasureReader.Assistant || d.ForAssistant))
            .Select(d => new
            {
                d.Id, d.Name, Place = db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).First(), d.Contract, d.AboutAccepted, d.Closed, d.Abouts,
                Metrics = d.Latest.Select(l => l.Metric).ToList(),
            }).ToListAsync(stop);
        if (ids is not null && found.Count != ids.Length) return null;

        var catalog = await catalogs.GetAsync(language, stop);
        var sources = new List<MeasureSource>();
        foreach (var device in found.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id))
        {
            var (words, ai) = (catalog.For(device.Contract), new AiView(device.Contract, device.AboutAccepted, device.Closed, device.Abouts));
            var chosen = devices?.First(d => d.Id == device.Id).Metrics;
            sources.AddRange(device.Metrics.Where(m => (chosen is null || chosen.Contains(m)) && !(reader != MeasureReader.Person && ai.Hides(m)))
                .Select(m => (Code: m, Signal: words.Find(m, SignalKind.Measure)))
                .Select(m => new MeasureSource(device.Id, device.Name, device.Place, m.Code, NameOf(m.Code, m.Signal), m.Signal?.Unit, m.Signal?.Decimals ?? 2))
                .OrderBy(s => s.Measure, StringComparer.CurrentCultureIgnoreCase));
        }
        return sources;
    }

    /// <param name="Missing">Les minutes sans mesure ; null : trop peu de mesures pour le savoir.</param>
    public sealed record Line(string Device, string Measure, string? Unit, int Decimals, double Min, double Max, double Average, int? Missing);

    /// <param name="More">Le nombre de lignes laissées de côté.</param>
    public sealed record Summary(List<Line> Rows, int More);

    private sealed record Total(string DeviceId, string Metric, double Min, double Max, double Average);

    /// <summary>Une ligne par mesure reçue pendant la période : l'essentiel, sans ouvrir le fichier.</summary>
    public async Task<Summary> SummarizeAsync(IReadOnlyList<ExportedDevice> devices, Span period, string language, int most, CancellationToken stop)
    {
        var sources = await SourcesAsync(devices, language, MeasureReader.Person, stop) ?? [];
        var (from, to, ids) = (period.From.ToUniversalTime(), period.To.ToUniversalTime(), sources.Select(s => s.Device).Distinct().ToArray());
        var totals = (await db.Measurements.Where(m => ids.Contains(m.DeviceId) && m.At >= from && m.At < to).GroupBy(m => new { m.DeviceId, m.Metric })
                .Select(g => new Total(g.Key.DeviceId, g.Key.Metric, g.Min(m => m.Low ?? m.Value), g.Max(m => m.High ?? m.Value), g.Average(m => m.Value))).ToListAsync(stop))
            .ToDictionary(t => (t.DeviceId, t.Metric));
        var received = sources.Where(s => totals.ContainsKey((s.Device, s.Metric))).ToList();
        var rows = new List<Line>();
        foreach (var source in received.Take(most))
        {
            var total = totals[(source.Device, source.Metric)];
            var missing = await gaps.FindAsync(source.Device, source.Metric, from, to, stop, 1);
            rows.Add(new Line(source.Name, source.Measure, source.Unit, source.Decimals, total.Min, total.Max, total.Average, missing is { Judged: true } ? missing.Missing : null));
        }
        return new Summary(rows, received.Count - rows.Count);
    }

    /// <summary>« temperature.outside », que la carte n'a pas nommée : « Température (outside) ».</summary>
    private static string NameOf(string code, Signal? signal) =>
        signal is null ? code : code.Split('.', 2) is [_, var which] && signal.Code != code ? $"{signal.Name} ({which})" : signal.Name;

    /// <summary>L'heure de la personne, sans fuseau : c'est ce qu'un tableur sait montrer.</summary>
    private static DateTime Local(DateTimeOffset at, TimeZoneInfo zone) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(at, zone).DateTime, DateTimeKind.Unspecified);

    private async Task WriteAsync(
        Stream output, List<MeasureSource> sources, Span period, TimeZoneInfo zone, ExportDetail detail, ExportFormat format, string language, CancellationToken stop)
    {
        string Say(Text text) => text.In(language);
        string[] names = [Say(T("Mesures")), Say(T("Ce qui manque"))];
        await using ITableFile file = format == ExportFormat.Excel ? await ExcelFile.OpenAsync(output, names, stop) : await CsvFile.OpenAsync(output, names, stop);
        var culture = Language.Culture(language);
        string Moment(DateTimeOffset at) => Local(at, zone).ToString("g", culture);
        var (place, device) = (new TableColumn(Say(T("Lieu")), 20), new TableColumn(Say(T("Appareil")), 26));
        var (measure, utc) = (new TableColumn(Say(T("Mesure")), 24), new TableColumn(Say(T("Temps universel (UTC)")), 21));

        await file.StartAsync(
            [
                (Say(T("Du")), Moment(period.From)), (Say(T("Au")), Moment(period.To)), (Say(T("Heures de")), zone.Id),
                (Say(T("Détail")), Say(detail switch
                {
                    ExportDetail.Hourly => T("Une ligne par heure : la moyenne, la plus basse et la plus haute."),
                    ExportDetail.Daily => T("Une ligne par jour : la moyenne, la plus basse et la plus haute."),
                    _ => T("Toutes les mesures gardées : une par minute au plus, avec la plus basse et la plus haute de la minute."),
                })),
                (Say(T("Fichier préparé le")), Moment(clock.GetUtcNow())),
            ],
            [
                device, place, measure, new(Say(T("Unité")), 9), new(Say(T("Date et heure")), 21), utc,
                new(Say(detail == ExportDetail.All ? T("Valeur") : T("Moyenne")), 12), new(Say(T("Plus basse")), 12), new(Say(T("Plus haute")), 12),
            ]);
        foreach (var source in sources)
            await foreach (var point in Points(source, period, zone, detail).WithCancellation(stop))
                await file.RowAsync(source.Name, source.Place, source.Measure, source.Unit, Local(point.At, zone), point.At.UtcDateTime,
                    Average(source, point, detail), point.Min, point.Max);

        await file.StartAsync([],
            [
                device, place, measure, new(Say(T("Début")), 21), new(Say(T("Fin")), 21), new(Say(T("Durée (minutes)")), 17), new(Say(T("Explication")), 60),
                new(Say(T("Secondes entre deux mesures, d'habitude")), 40),
            ]);
        foreach (var source in sources)
        {
            if (await gaps.FindAsync(source.Device, source.Metric, period.From, period.To, stop, MaxGaps) is not { } missing) continue;
            if (missing.Gaps.Count == 0)
                await file.RowAsync(source.Name, source.Place, source.Measure, null, null, 0,
                    Say(missing.Judged ? T("Aucune mesure ne manque.") : T("Trop peu de mesures pour savoir s'il en manque.")), missing.EverySeconds);
            foreach (var gap in missing.Gaps)
                await file.RowAsync(source.Name, source.Place, source.Measure, Local(gap.Since, zone), Local(gap.Until, zone),
                    (int)Math.Round((gap.Until - gap.Since).TotalMinutes), Say(Why(gap.Cause)), missing.EverySeconds);
        }
    }

    /// <summary>La moyenne d'une heure a des décimales sans fin : une de plus que la mesure suffit.</summary>
    private static double Average(MeasureSource source, Devices.MeasurePoint point, ExportDetail detail) =>
        detail == ExportDetail.All ? point.Average : Math.Round(point.Average, Math.Clamp(source.Decimals + 1, 0, 10));

    private async IAsyncEnumerable<MeasureRow> RowsAsync(
        List<MeasureSource> sources, Span period, TimeZoneInfo zone, ExportDetail detail, [EnumeratorCancellation] CancellationToken stop)
    {
        foreach (var source in sources)
            await foreach (var point in Points(source, period, zone, detail).WithCancellation(stop))
                yield return new MeasureRow(source.Device, source.Name, source.Place, source.Metric, source.Measure, source.Unit,
                    TimeZoneInfo.ConvertTime(point.At, zone), Average(source, point, detail), point.Min, point.Max);
    }

    private async IAsyncEnumerable<MissingRow> MissingAsync(
        List<MeasureSource> sources, Span period, TimeZoneInfo zone, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        foreach (var source in sources)
            foreach (var gap in (await gaps.FindAsync(source.Device, source.Metric, period.From, period.To, stop, MaxGaps))?.Gaps ?? [])
                yield return new MissingRow(source.Device, source.Name, source.Place, source.Metric, source.Measure,
                    TimeZoneInfo.ConvertTime(gap.Since, zone), TimeZoneInfo.ConvertTime(gap.Until, zone), gap.Cause, Why(gap.Cause).In(language));
    }

    private static Text Why(GapCause cause) => cause switch
    {
        GapCause.Offline => T("L'appareil était hors ligne."),
        GapCause.Power => T("Sans doute une coupure de courant dans ce lieu."),
        GapCause.Network => T("Sans doute une coupure d'Internet dans ce lieu."),
        GapCause.Place => T("Plusieurs appareils de ce lieu se sont tus en même temps."),
        GapCause.Kiwibi => T("La panne venait peut-être de Kiwibi."),
        GapCause.TooMany => T("L'appareil envoyait trop de messages."),
        GapCause.BoxFull => T("La mémoire du boîtier était pleine : la coupure a duré trop longtemps."),
        _ => T("Kiwibi ne sait pas pourquoi."),
    };

    /// <summary>Dans l'ordre du temps, lus à mesure. Le filtre automatique ne s'applique pas au SQL écrit à la main : le compte y est.</summary>
    private IAsyncEnumerable<Devices.MeasurePoint> Points(MeasureSource source, Span period, TimeZoneInfo zone, ExportDetail detail)
    {
        var (from, to) = (period.From.ToUniversalTime(), period.To.ToUniversalTime());
        if (detail == ExportDetail.All)
            return db.Measurements.AsNoTracking().Where(m => m.DeviceId == source.Device && m.Metric == source.Metric && m.At >= from && m.At < to).OrderBy(m => m.At)
                .Select(m => new Devices.MeasurePoint(m.At, m.Value, m.Low ?? m.Value, m.High ?? m.Value)).AsAsyncEnumerable();
        return db.Database.SqlQuery<Devices.MeasurePoint>($"""
            SELECT date_trunc({(detail == ExportDetail.Daily ? "day" : "hour")}, "At", {zone.Id}) AS "At", avg("Value") AS "Average", min(coalesce("Low", "Value")) AS "Min", max(coalesce("High", "Value")) AS "Max"
            FROM "Measurements"
            WHERE "AccountId" = {account.Id} AND "DeviceId" = {source.Device} AND "Metric" = {source.Metric} AND "At" >= {from} AND "At" < {to}
            GROUP BY 1 ORDER BY 1
            """).AsAsyncEnumerable();
    }
}

/// <summary>Un export à la fois par personne : chacun peut lire des millions de lignes.</summary>
public sealed class ExportGate(TimeProvider clock)
{
    /// <summary>Une place jamais rendue (un envoi coupé avant de commencer) se libère seule.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _busy = new();

    public bool TryEnter(Guid user)
    {
        var now = clock.GetUtcNow();
        return _busy.AddOrUpdate(user, now, (_, since) => now - since > Longest ? now : since) == now;
    }

    public void Leave(Guid user) => _busy.TryRemove(user, out _);

    /// <summary>Le même fichier, dont l'écriture rend la place ; ou un refus si la personne en prépare déjà un.</summary>
    public Result<MeasureFile> Pass(Guid user, Result<MeasureFile> result)
    {
        if (result.Value is not { } file) return result;
        if (!TryEnter(user)) return new Error(ErrorKind.Conflict, T("Un export est déjà en cours. Attendez qu'il soit terminé."));
        return file with
        {
            WriteAsync = async (output, cancel) =>
            {
                try { await file.WriteAsync(output, cancel); }
                finally { Leave(user); }
            },
        };
    }
}

/// <param name="From">Le premier jour, « 2026-12-01 », à l'heure de la personne.</param>
/// <param name="To">Le dernier jour, compris.</param>
[AllowedFor(MemberRole.User)]
public sealed record ExportMeasures(List<ExportedDevice>? Devices, string? From, string? To, string? TimeZone, ExportDetail Detail, ExportFormat Format);

public sealed class ExportMeasuresHandler(MeasureExporter exporter, ExportGate gate, CurrentAccount current, TimeProvider clock) : ICommandHandler<ExportMeasures, MeasureFile>
{
    public async Task<Result<MeasureFile>> HandleAsync(ExportMeasures command, CancellationToken stop)
    {
        if (command.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(command.TimeZone, out var zone)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        if (Periods.Resolve(NamedPeriod.Custom, command.From, command.To, clock.GetUtcNow(), zone).Span is not { } period)
            return Error.Invalid(T("Choisissez une période d'un an au plus, du premier au dernier jour."));
        var result = await exporter.PrepareAsync(command.Devices ?? [], period, zone, command.Detail, command.Format, Language.Current, false, stop);
        return gate.Pass(current.UserId, result);
    }
}
