using System.Globalization;
using System.Runtime.CompilerServices;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Files;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Readings;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Faults;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Faults;

/// <param name="Element">L'objet derrière la carte, par son nom.</param>
/// <param name="What">« Hors ligne », « Batterie presque vide : 7 % ».</param>
public sealed record FaultDeviceView(
    string DeviceId, string Name, string? Element, Guid PlaceId, string PlaceName, Text What, DateTimeOffset Since, DateTimeOffset? EndedAt);

/// <summary>Une ligne du journal : une panne, ou celles d'un même lieu commencées ensemble.</summary>
/// <param name="EndedAt">Vide : elle dure.</param>
/// <param name="Instant">Elle n'a pas de durée : un redémarrage, une commande.</param>
/// <param name="Steps">Quoi faire, pour une panne qui dure.</param>
/// <param name="Times">La combientième fois en 7 jours, pour cet appareil et cette sorte.</param>
/// <param name="Devices">Un seul, sauf pour une panne commune.</param>
public sealed record FaultView(
    Guid Id, FaultKind Kind, FaultCause Cause, Text? Why, DateTimeOffset Since, DateTimeOffset? EndedAt, bool Instant, Text[] Steps, int Times,
    List<FaultDeviceView> Devices);

/// <param name="Open">Les pannes en cours, sans tenir compte de la période.</param>
public sealed record FaultsView(List<FaultView> Open, Page<FaultView> History);

/// <summary>Ce que montre « Matériel en défaut ».</summary>
public sealed record FaultSummary(int Count, List<FaultView> First);

/// <param name="ForAssistant">Sans les appareils ni les données fermés à l'assistant.</param>
/// <param name="Outside">Pour un tableur ou un programme : sans les données confidentielles.</param>
public sealed record FaultFilter(string? Device = null, Guid? Place = null, FaultKind? Kind = null, Period Period = default, bool ForAssistant = false, bool Outside = false);

/// <summary>Lit le journal des pannes : la base ne rend que celles des appareils visibles par la personne.</summary>
public sealed class FaultReader(KiwibiDbContext db, CatalogCache catalogs, OfflineDiagnoser diagnoser, TimeProvider clock)
{
    public const int MaxOpen = 200;
    public const int InSummary = 3;
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    /// <param name="discreet">Sans le nom des objets dits confidentiels : un écran mural se lit par tous ceux qui passent, et Kiwa n'a pas à les connaître.</param>
    public async Task<List<FaultView>> OpenAsync(FaultFilter filter, CancellationToken stop, bool discreet = false)
    {
        var open = await Chosen(db.OpenFaults.AsNoTracking(), filter).OrderByDescending(f => f.Since).ThenBy(f => f.Id).Take(MaxOpen).ToListAsync(stop);
        // Sa batterie vide explique déjà son silence : une ligne suffit.
        var silent = open.Where(f => f is { Kind: FaultKind.Offline, Cause: FaultCause.BatteryEmpty }).Select(f => f.DeviceId).ToHashSet();
        open.RemoveAll(f => f is { Kind: FaultKind.Battery, Element: null } && silent.Contains(f.DeviceId));
        return await ViewsAsync([.. open], stop, discreet);
    }

    public async Task<Page<FaultView>> HistoryAsync(FaultFilter filter, int page, int size, CancellationToken stop, bool discreet = false)
    {
        var chosen = Ended(filter);
        // Une panne commune est une seule ligne.
        var lines = chosen.GroupBy(f => f.GroupId ?? f.Id).Select(g => new { g.Key, Since = g.Min(f => f.Since) });
        var keys = await lines.OrderByDescending(l => l.Since).ThenByDescending(l => l.Key).ToPageAsync(await lines.CountAsync(stop), page, stop, size);
        var ids = keys.Items.ConvertAll(k => k.Key);
        var rows = await chosen.Where(f => ids.Contains(f.GroupId ?? f.Id)).ToListAsync(stop);
        var views = (await ViewsAsync([.. rows], stop, discreet)).ToDictionary(v => v.Id);
        return new Page<FaultView>([.. ids.Select(id => views[id])], keys.Total, keys.Number, keys.Size);
    }

    public async Task<FaultSummary> SummaryAsync(Guid? place, CancellationToken stop, bool discreet = false)
    {
        var open = await OpenAsync(new FaultFilter(Place: place), stop, discreet);
        return new FaultSummary(open.Count, [.. open.Take(InSummary)]);
    }

    /// <summary>Celles en cours, et celles finies depuis 24 heures.</summary>
    public async Task<int> RecentAsync(int open, CancellationToken stop)
    {
        var since = clock.GetUtcNow() - Day;
        return open + await db.Faults.Where(f => f.EndedAt >= since).Select(f => f.GroupId ?? f.Id).Distinct().CountAsync(stop);
    }

    public IQueryable<Fault> Ended(FaultFilter filter)
    {
        var faults = Chosen(db.Faults.AsNoTracking(), filter);
        // Tout ce qui a duré pendant la période, même commencé avant.
        if (filter.Period.From is { } from) faults = faults.Where(f => f.EndedAt >= from);
        if (filter.Period.To is { } to) faults = faults.Where(f => f.Since < to);
        return faults;
    }

    private IQueryable<T> Chosen<T>(IQueryable<T> faults, FaultFilter filter) where T : FaultBase
    {
        if (filter.Device is { } device) faults = faults.Where(f => f.DeviceId == device);
        if (filter.Place is { } place) faults = faults.Where(f => db.Devices.Any(d => d.Id == f.DeviceId && d.PlaceId == place));
        if (filter.Kind is { } kind) faults = faults.Where(f => f.Kind == kind);
        // Un niveau de batterie peut être confidentiel, ou l'état des objets.
        if (filter.ForAssistant) faults = faults.Where(f => db.Devices.Any(d => d.Id == f.DeviceId && d.ForAssistant));
        if (filter.ForAssistant || filter.Outside) faults = faults.Where(f => db.Devices.Any(d => d.Id == f.DeviceId
            && (f.Kind != FaultKind.Battery || !d.Closed.Contains(f.Element == null ? "battery" : AiView.ElementStates))));
        return faults;
    }

    private async Task<List<FaultView>> ViewsAsync(List<FaultBase> faults, CancellationToken stop, bool discreet = false)
    {
        if (faults.Count == 0) return [];
        var ids = faults.Select(f => f.DeviceId).Distinct().ToArray();
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Name, d.PlaceId, Place = db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).First(), d.Contract, d.Elements, d.Closed })
            .ToDictionaryAsync(d => d.Id, stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var first = faults.Min(f => f.Since) - FaultRules.Again;
        var last = faults.Max(f => f.Since);
        // Assez pour compter les fois : les débuts seulement, appareil par appareil.
        var before = (await db.Faults.Where(f => ids.Contains(f.DeviceId) && f.Since >= first && f.Since <= last && f.EndedAt >= first)
            .Select(f => new { f.DeviceId, f.Kind, f.Element, f.Since }).ToListAsync(stop)).ToLookup(f => (f.DeviceId, f.Kind, f.Element), f => f.Since);
        var muted = faults.Where(f => f is OpenFault { Kind: FaultKind.Offline }).Select(f => f.DeviceId).Distinct().ToArray();
        var advice = muted.Length == 0 ? [] : await diagnoser.ForAsync(muted, stop);

        return faults.GroupBy(f => f.GroupId ?? f.Id).Select(g =>
            {
                var members = g.OrderBy(f => f.Since).ToList();
                var head = members[0];
                // La cause la plus partagée, parmi celles que l'on connaît.
                var cause = members.Where(f => f.Cause != FaultCause.Unknown).GroupBy(f => f.Cause).OrderByDescending(c => c.Count()).FirstOrDefault()?.Key ?? FaultCause.Unknown;
                DateTimeOffset? ended = head is Fault ? members.OfType<Fault>().Max(f => f.EndedAt) : null;
                Text[] steps = ended is not null ? []
                    : members.Count == 1 && head.Kind == FaultKind.Offline && cause != FaultCause.Box && advice.GetValueOrDefault(head.DeviceId) is { } known ? known.Steps
                    : members.Count > 1 ? [T("Vérifiez le courant et la box de ce lieu.")]
                    : FaultRules.Advice(head.Kind, cause) is { } step ? [step] : [];
                var times = members.Count > 1 || head.Kind == FaultKind.Command ? 1
                    : before[(head.DeviceId, head.Kind, head.Element)].Count(s => s < head.Since && s > head.Since - FaultRules.Again) + 1;
                return new FaultView(g.Key, head.Kind, cause, head.Kind == FaultKind.Battery ? null : FaultRules.Name(cause), head.Since, ended, head.Kind is FaultKind.Restart or FaultKind.Command, steps, times,
                    members.ConvertAll(f =>
                    {
                        var device = devices[f.DeviceId];
                        var own = catalog.For(device.Contract);
                        var element = f.Element is null || (discreet && device.Closed.Contains(AiView.ElementNames)) ? null : device.Elements.Find(e => e.Id == f.Element) is { } thing
                            ? Elements.Label(thing, device.Contract?.In(catalog.Language).Kinds?.FirstOrDefault(k => k.Kind == thing.Kind)?.Name ?? "").Trim() : f.Element;
                        return new FaultDeviceView(f.DeviceId, device.Name, element, device.PlaceId, device.Place, What(f, own), f.Since, (f as Fault)?.EndedAt);
                    }));
            })
            .OrderByDescending(v => v.Since).ThenByDescending(v => v.Id).ToList();
    }

    public static Text KindName(FaultKind kind) => kind switch
    {
        FaultKind.Offline => T("Hors ligne"),
        FaultKind.Missing => T("Mesures manquantes"),
        FaultKind.Chatty => T("Trop de messages"),
        FaultKind.Restart => T("Redémarrage imprévu"),
        FaultKind.Command => T("Commande sans succès"),
        _ => T("Batterie presque vide"),
    };

    private static Text What(FaultBase fault, Catalog catalog)
    {
        var name = KindName(fault.Kind);
        return fault.Kind switch
        {
            FaultKind.Missing when fault.Data.GetValueOrDefault(FaultBase.Metrics) is { Length: > 0 } metrics =>
                T($"{name} : {string.Join(", ", metrics.Split(',').Select(m => catalog.Find(m, SignalKind.Measure)?.Name ?? m))}"),
            FaultKind.Command when fault.Data.GetValueOrDefault(FaultBase.Command) is { } command =>
                T($"{name} : {catalog.FindOrder(command)?.Name ?? command}"),
            FaultKind.Battery when fault.Data.GetValueOrDefault(FaultBase.Percent) is { } percent =>
                T($"{name} : {new Quantity(double.Parse(percent, CultureInfo.InvariantCulture), 0, "%")}"),
            _ => name,
        };
    }
}

public sealed record GetFaults(FaultFilter Filter, int Page = 1, int Size = Paging.Size);

public sealed class GetFaultsHandler(FaultReader reader) : IQueryHandler<GetFaults, FaultsView>
{
    private const int MaxSize = 50;

    public async Task<FaultsView> HandleAsync(GetFaults query, CancellationToken stop) =>
        new(await reader.OpenAsync(query.Filter, stop), await reader.HistoryAsync(query.Filter, query.Page, Math.Clamp(query.Size, 1, MaxSize), stop));
}

/// <summary>Une panne en JSON, pour un appareil. Les noms des champs ne changent jamais.</summary>
/// <param name="To">Vide : elle dure, ou elle n'a pas de durée.</param>
/// <param name="Text">Ce qui s'est passé, en clair ; <paramref name="Explanation"/> dit la cause, si Kiwibi la connaît.</param>
public sealed record FaultRow(
    string DeviceId, string Device, string? Element, string Place, FaultKind Kind, string Text, FaultCause Cause, string? Explanation, DateTimeOffset From, DateTimeOffset? To, bool Ongoing);

/// <summary>Le journal d'un bout à l'autre, pour un fichier, un tableur ou un programme.</summary>
public sealed class FaultLister(FaultReader reader)
{
    private const int Batch = 500, MaxRows = 100_000;

    /// <summary>Une ligne par appareil.</summary>
    public async IAsyncEnumerable<FaultRow> RowsAsync(FaultFilter filter, TimeZoneInfo zone, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        await foreach (var fault in FaultsAsync(filter, stop))
            foreach (var d in fault.Devices)
                yield return new FaultRow(d.DeviceId, d.Name, d.Element, d.PlaceName, fault.Kind, d.What.In(language), fault.Cause, fault.Why?.In(language),
                    TimeZoneInfo.ConvertTime(d.Since, zone), d.EndedAt is { } end && !fault.Instant ? TimeZoneInfo.ConvertTime(end, zone) : null, d.EndedAt is null);
    }

    /// <summary>Celles en cours, puis les autres, lues par paquets.</summary>
    public async IAsyncEnumerable<FaultView> FaultsAsync(FaultFilter filter, [EnumeratorCancellation] CancellationToken stop)
    {
        foreach (var fault in await reader.OpenAsync(filter, stop, filter.Outside))
            if (filter.Period.To is not { } to || fault.Since < to) yield return fault;
        for (var page = 1; page <= MaxRows / Batch; page++)
        {
            var read = await reader.HistoryAsync(filter, page, Batch, stop, filter.Outside);
            foreach (var fault in read.Items) yield return fault;
            if (page * Batch >= read.Total) yield break;
        }
    }
}

/// <summary>Le journal en fichier : ce que montrent les filtres, une ligne par appareil.</summary>
/// <param name="From">Le premier jour, « 2026-12-01 », à l'heure de la personne ; vide : tout ce qui est gardé.</param>
[AllowedFor(MemberRole.User)]
public sealed record ExportFaults(string? Device, Guid? Place, FaultKind? Kind, string? From, string? To, string? TimeZone, ExportFormat Format);

public sealed class ExportFaultsHandler(FaultLister lister, ExportGate gate, CurrentAccount current, TimeProvider clock) : ICommandHandler<ExportFaults, MeasureFile>
{
    public async Task<Result<MeasureFile>> HandleAsync(ExportFaults command, CancellationToken stop)
    {
        if (command.Format == ExportFormat.Pdf) return Error.Invalid(T("Choisissez Excel, CSV ou JSON."));
        if (command.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(command.TimeZone, out var zone)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var period = default(Period);
        if (command.From is not null || command.To is not null)
        {
            if (Periods.Resolve(NamedPeriod.Custom, command.From, command.To, clock.GetUtcNow(), zone).Span is not { } span)
                return Error.Invalid(T("Choisissez une période d'un an au plus, du premier au dernier jour."));
            period = new Period(span.From.ToUniversalTime(), span.To.ToUniversalTime());
        }
        var filter = new FaultFilter(command.Device, command.Place, command.Kind, period);
        var language = Language.Current;
        var name = FileNames.Clean($"Kiwibi - {T("Journal des pannes").In(language)} - {TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone):yyyy-MM-dd}", 110);
        if (command.Format == ExportFormat.Json)
            return gate.Pass(current.UserId, new MeasureFile(name + ".zip", JsonRows.ContentType, 0, (output, cancel) => JsonRows.ZipAsync(output, "faults",
                new { TimeZone = zone.Id, PreparedAt = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone) }, [new("faults", lister.RowsAsync(filter, zone, language, cancel))], cancel)));
        var excel = command.Format == ExportFormat.Excel;
        return gate.Pass(current.UserId, new MeasureFile(name + (excel ? ".xlsx" : ".zip"), excel ? ExcelFile.ContentType : CsvFile.ContentType, 0,
            (output, cancel) => WriteAsync(output, filter, excel, zone, language, cancel)));
    }

    private async Task WriteAsync(Stream output, FaultFilter filter, bool excel, TimeZoneInfo zone, string language, CancellationToken stop)
    {
        string Say(Text text) => text.In(language);
        string[] names = [Say(T("Pannes"))];
        DateTime Local(DateTimeOffset at) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(at, zone).DateTime, DateTimeKind.Unspecified);
        await using ITableFile file = excel ? await ExcelFile.OpenAsync(output, names, stop) : await CsvFile.OpenAsync(output, names, stop);
        await file.StartAsync(
            [(Say(T("Heures de")), zone.Id), (Say(T("Fichier préparé le")), Local(clock.GetUtcNow()).ToString("g", Language.Culture(language)))],
            [
                new(Say(T("Début")), 21), new(Say(T("Fin")), 21), new(Say(T("Durée (minutes)")), 17), new(Say(T("Appareil")), 26), new(Say(T("Lieu")), 20),
                new(Say(T("Ce qui s'est passé")), 44), new(Say(T("Cause")), 40),
            ]);
        await foreach (var fault in lister.FaultsAsync(filter, stop))
            foreach (var d in fault.Devices)
                await file.RowAsync(Local(d.Since), d.EndedAt is { } end ? Local(end) : null,
                    fault.Instant || d.EndedAt is null ? null : (int)Math.Round((d.EndedAt.Value - d.Since).TotalMinutes),
                    d.Element is null ? d.Name : $"{d.Name} - {d.Element}", d.PlaceName, Say(d.What), fault.Why is null ? "" : Say(fault.Why));
    }
}
