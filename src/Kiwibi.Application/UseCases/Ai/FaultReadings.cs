using System.ComponentModel;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Faults;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Faults;
using Microsoft.EntityFrameworkCore;
using static Kiwibi.Application.Ai.Counting;

namespace Kiwibi.Application.Ai;

/// <summary>Le journal des pannes, lu et compté avec les mêmes filtres que sa page.</summary>
public sealed partial class ReadingTools
{
    private const int MaxFaults = 50;
    private const string FaultKindHelp =
        "offline : ne répondait plus ; missing : mesures manquantes ; chatty : trop de messages ; restart : redémarrage imprévu ; command : commande sans succès ; battery : batterie presque vide. Absent : toutes.";

    public enum FaultGroup { Device, Place, Kind, Cause, Day }

    [Description("Les pannes du matériel, du début à la fin : appareil, sorte, cause si elle est connue, durée, et quoi faire pour celles qui durent. « ongoing » : en ce moment ; « ended » : terminées pendant la période. Une température trop haute n'en est pas une : voir list_alerts.")]
    private async Task<object> ListFaultsAsync(
        NamedPeriod period,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description(FaultKindHelp)] FaultKind? kind = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = Blank(device);
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var filter = new FaultFilter(device, null, kind, new Period(dates.From, dates.To), true);
        var open = await faults.OpenAsync(filter, stop, discreet: true);
        var ended = await faults.HistoryAsync(filter, 1, Cap(MaxFaults), stop, discreet: true);
        Sources.Add(new AiSource(AiSourceKind.Faults, "Journal des pannes"));
        return new { period = Words(dates), ongoing = open.Select(Said), ended = new { ended.Total, shown = ended.Items.Select(Said) } };

        object Said(FaultView fault) => new
        {
            fault.Kind, devices = fault.Devices.Select(d => new { id = d.DeviceId, d.Name, d.Element, place = d.PlaceName, what = d.What.ToString() }),
            cause = fault.Why?.ToString(), since = Local(fault.Since), endedAt = Local(fault.EndedAt),
            duration = fault.Instant ? null : Length(((fault.EndedAt ?? clock.GetUtcNow()) - fault.Since).TotalMinutes),
            timesIn7Days = fault.Times > 1 ? fault.Times : (int?)null,
            whatToDo = fault.Steps.Length == 0 ? null : fault.Steps.Select(s => s.ToString()),
        };
    }

    [Description("Compte les pannes terminées pendant la période et les regroupe, pour « quel capteur tombe le plus souvent en panne ? » (by device) ou « pourquoi ? » (by cause). Groupes du plus grand au plus petit (dans l'ordre du temps pour day) ; « most » est le plus grand. Plusieurs appareils tombés ensemble comptent chacun pour une.")]
    private async Task<object> CountFaultsAsync(
        [Description(PeriodHelp)] NamedPeriod period,
        FaultGroup by,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description(FaultKindHelp)] FaultKind? kind = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = Blank(device);
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var found = faults.Ended(new FaultFilter(device, null, kind, new Period(dates.From, dates.To), true));
        var zone = ZoneId;
        List<(string Key, int Count)> groups = by switch
        {
            FaultGroup.Device => await DevicesAsync(await GroupAsync(found, f => f.DeviceId, stop), stop),
            FaultGroup.Place => Named(await GroupAsync(found, f => db.Devices.Where(d => d.Id == f.DeviceId).Select(d => db.Places.Where(p => p.Id == d.PlaceId).Select(p => p.Name).First()).First(), stop)),
            FaultGroup.Kind => Named(await GroupAsync(found, f => f.Kind, stop), k => FaultReader.KindName(k).ToString()),
            FaultGroup.Cause => Named(await GroupAsync(found, f => f.Cause, stop), c => FaultRules.Name(c).ToString()),
            _ => Counting.Days(await GroupAsync(found, f => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(f.Since.UtcDateTime, zone).Date, stop)),
        };
        Sources.Add(new AiSource(AiSourceKind.Faults, "Journal des pannes"));
        return Grouped(dates, by.ToString(), groups, by == FaultGroup.Day);
    }
}
