using System.Collections.Concurrent;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Files;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Readings;

/// <summary>Toutes les mesures gardées, ou une ligne par heure.</summary>
public enum ExportDetail { All, Hourly }

public enum ExportFormat { Excel, Csv }

/// <param name="Metrics">Les mesures choisies ; null : toutes celles de l'appareil.</param>
public sealed record ExportedDevice(string Id, List<string>? Metrics = null);

/// <param name="Rows">Le nombre de lignes de mesures ; pour « une ligne par heure », le plus qu'il puisse y en avoir.</param>
public sealed record MeasureFile(string Name, string ContentType, long Rows, Func<Stream, CancellationToken, Task> WriteAsync);

/// <summary>
/// Prépare un fichier de mesures : une feuille « Mesures », et une feuille « Ce qui manque », sans laquelle on croirait que tout y est.
/// La base ne rend que ce que la personne a le droit de voir.
/// </summary>
public sealed class MeasureExporter(KiwibiDbContext db, CurrentAccount account, GapFinder gaps, CatalogCache catalogs, TimeProvider clock)
{
    public const int MaxDevices = 10;
    private const int MaxGaps = 2000;

    private sealed record Source(string Device, string Name, string Place, string Metric, string Measure, string? Unit, int Decimals);

    /// <param name="forAssistant">Seulement ce qui est ouvert aux IA : rien de confidentiel.</param>
    public async Task<Result<MeasureFile>> PrepareAsync(
        IReadOnlyList<ExportedDevice> devices, Span period, TimeZoneInfo zone, ExportDetail detail, ExportFormat format, string language, bool forAssistant, CancellationToken stop)
    {
        if (devices.Count is 0 or > MaxDevices) return Error.Invalid(T($"Choisissez de 1 à {MaxDevices} appareils."));
        var ids = devices.Select(d => d.Id).Distinct().ToArray();
        var found = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id) && (!forAssistant || d.ForAssistant))
            .Select(d => new
            {
                d.Id, d.Name, Place = db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).First(), d.Contract, d.AboutAccepted, d.Closed, d.Abouts,
                Metrics = d.Latest.Select(l => l.Metric).ToList(),
            }).ToListAsync(stop);
        if (found.Count != ids.Length) return Error.NotFound;

        var catalog = await catalogs.GetAsync(language, stop);
        var sources = new List<Source>();
        foreach (var device in found.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id))
        {
            var (words, ai) = (catalog.For(device.Contract), new AiView(device.Contract, device.AboutAccepted, device.Closed, device.Abouts));
            var chosen = devices.First(d => d.Id == device.Id).Metrics;
            sources.AddRange(device.Metrics.Where(m => (chosen is null || chosen.Contains(m)) && !(forAssistant && ai.Hides(m)))
                .Select(m => (Code: m, Signal: words.Find(m, SignalKind.Measure)))
                .Select(m => new Source(device.Id, device.Name, device.Place, m.Code, NameOf(m.Code, m.Signal), m.Signal?.Unit, m.Signal?.Decimals ?? 2))
                .OrderBy(s => s.Measure, StringComparer.CurrentCultureIgnoreCase));
        }
        if (sources.Count == 0) return Error.Invalid(T("Choisissez au moins une mesure."));

        var now = clock.GetUtcNow();
        if (period.To > now) period = period with { To = now };
        if (period.From >= period.To) return Error.Invalid(T("Cette période n'a pas encore commencé."));
        var metrics = sources.Select(s => s.Metric).Distinct().ToArray();
        // Au plus : deux appareils peuvent ne pas avoir les mêmes mesures cochées.
        var rows = detail == ExportDetail.Hourly
            ? sources.Count * (long)Math.Ceiling((period.To - period.From).TotalHours + 1)
            : await db.Measurements.LongCountAsync(m => ids.Contains(m.DeviceId) && metrics.Contains(m.Metric) && m.At >= period.From && m.At < period.To, stop);
        // Plus qu'Excel n'accepte : d'autres logiciels le liront.
        if (rows > ExcelFile.MaxRows - 100) format = ExportFormat.Csv;

        var title = found.Count == 1 ? found[0].Name : T($"Mesures de {found.Count} appareils").In(language);
        var (first, last) = (Local(period.From, zone), Local(period.To.AddSeconds(-1), zone));
        var name = FileNames.Clean($"Kiwibi - {title} - {first:yyyy-MM-dd} - {last:yyyy-MM-dd}", 110) + (format == ExportFormat.Excel ? ".xlsx" : ".zip");
        return new MeasureFile(name, format == ExportFormat.Excel ? ExcelFile.ContentType : CsvFile.ContentType, rows,
            (output, cancel) => WriteAsync(output, sources, period, zone, detail, format, language, cancel));
    }

    /// <summary>« temperature.outside », que la carte n'a pas nommée : « Température (outside) ».</summary>
    private static string NameOf(string code, Signal? signal) =>
        signal is null ? code : code.Split('.', 2) is [_, var which] && signal.Code != code ? $"{signal.Name} ({which})" : signal.Name;

    /// <summary>L'heure de la personne, sans fuseau : c'est ce qu'un tableur sait montrer.</summary>
    private static DateTime Local(DateTimeOffset at, TimeZoneInfo zone) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(at, zone).DateTime, DateTimeKind.Unspecified);

    private async Task WriteAsync(
        Stream output, List<Source> sources, Span period, TimeZoneInfo zone, ExportDetail detail, ExportFormat format, string language, CancellationToken stop)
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
                (Say(T("Détail")), Say(detail == ExportDetail.Hourly ? T("Une ligne par heure : la moyenne, la plus basse et la plus haute.") : T("Toutes les mesures gardées : une par minute au plus, avec la plus basse et la plus haute de la minute."))),
                (Say(T("Fichier préparé le")), Moment(clock.GetUtcNow())),
            ],
            [
                device, place, measure, new(Say(T("Unité")), 9), new(Say(T("Date et heure")), 21), utc,
                new(Say(detail == ExportDetail.Hourly ? T("Moyenne") : T("Valeur")), 12), new(Say(T("Plus basse")), 12), new(Say(T("Plus haute")), 12),
            ]);
        foreach (var source in sources)
            await foreach (var point in Points(source, period, zone, detail).WithCancellation(stop))
                await file.RowAsync(source.Name, source.Place, source.Measure, source.Unit, Local(point.At, zone), point.At.UtcDateTime,
                    detail == ExportDetail.Hourly ? Math.Round(point.Average, Math.Clamp(source.Decimals + 1, 0, 10)) : point.Average, point.Min, point.Max);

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

    private static Text Why(GapCause cause) => cause switch
    {
        GapCause.Offline => T("L'appareil était hors ligne."),
        GapCause.Power => T("Sans doute une coupure de courant dans ce lieu."),
        GapCause.Network => T("Sans doute une coupure d'Internet dans ce lieu."),
        GapCause.Place => T("Plusieurs appareils de ce lieu se sont tus en même temps."),
        GapCause.Kiwibi => T("La panne venait peut-être de Kiwibi."),
        GapCause.TooMany => T("L'appareil envoyait trop de messages."),
        _ => T("Kiwibi ne sait pas pourquoi."),
    };

    /// <summary>Dans l'ordre du temps, lus à mesure. Le filtre automatique ne s'applique pas au SQL écrit à la main : le compte y est.</summary>
    private IAsyncEnumerable<Devices.MeasurePoint> Points(Source source, Span period, TimeZoneInfo zone, ExportDetail detail)
    {
        var (from, to) = (period.From.ToUniversalTime(), period.To.ToUniversalTime());
        if (detail == ExportDetail.All)
            return db.Measurements.AsNoTracking().Where(m => m.DeviceId == source.Device && m.Metric == source.Metric && m.At >= from && m.At < to).OrderBy(m => m.At)
                .Select(m => new Devices.MeasurePoint(m.At, m.Value, m.Low ?? m.Value, m.High ?? m.Value)).AsAsyncEnumerable();
        return db.Database.SqlQuery<Devices.MeasurePoint>($"""
            SELECT date_trunc('hour', "At", {zone.Id}) AS "At", avg("Value") AS "Average", min(coalesce("Low", "Value")) AS "Min", max(coalesce("High", "Value")) AS "Max"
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
        if (result.Value is not { } file) return result;
        if (!gate.TryEnter(current.UserId)) return new Error(ErrorKind.Conflict, T("Un export est déjà en cours. Attendez qu'il soit terminé."));
        return file with
        {
            WriteAsync = async (output, cancel) =>
            {
                try { await file.WriteAsync(output, cancel); }
                finally { gate.Leave(current.UserId); }
            },
        };
    }
}
