using System.ComponentModel;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using static Kiwibi.Application.Ai.Counting;

namespace Kiwibi.Admin.UseCases;

public enum DeviceGroup { Model, Maker, Version, Sdk, Category, Online, Linked, Account }

public enum AccountGroup { Month, Suspended }

public enum AiCallScope { Clients, Administration }

public enum AiCallGroup { Account, Day, Month, Provider, Model, Outcome, Person }

/// <summary>Les comptages de l'assistant de l'administration : la base regroupe et compte, le modèle ne reçoit que les nombres.</summary>
public sealed partial class AdminReadings
{
    private const string PeriodHelp =
        "« aujourd'hui » : today ; « hier » : yesterday ; « cette semaine » : this_week ; « la semaine dernière » : last_week ; « ce mois-ci » : this_month ; « le mois dernier » : last_month ; « ces 7 / 30 derniers jours » : last_7_days, last_30_days ; une autre période : custom, avec from et to (366 jours au plus).";

    private const string Unknown = "non annoncé";

    [Description("Compte les appareils de tous les clients et les regroupe, pour « combien de cartes en SDK 0.7.0 ? », « quelles versions de tel modèle sont en service ? », « quels modèles sont hors ligne ? ». Groupes du plus grand au plus petit ; « most » est le plus grand.")]
    private async Task<object> CountDevicesAsync(
        [Description("model : par modèle ; maker : par fabricant ; version : par version de l'application ; sdk : par version du SDK ; category : par catégorie ; online : en ligne ou non ; linked : reliés ou non ; account : par compte.")] DeviceGroup by,
        [Description("Vrai : seulement ceux en ligne ; faux : seulement ceux hors ligne. Absent : tous.")] bool? online = null,
        [Description("Seulement ce modèle (code annoncé par la carte, lu dans list_account_devices ou par model). Absent : tous.")] string? model = null,
        [Description("Seulement cette version du SDK. Absent : toutes.")] string? sdk = null,
        CancellationToken stop = default)
    {
        var devices = db.Devices;
        if (online is { } state) devices = devices.Where(d => d.Online == state);
        if (model is { Length: > 0 }) devices = devices.Where(d => d.Model == model);
        if (sdk is { Length: > 0 }) devices = devices.Where(d => d.Sdk == sdk);
        List<(string Key, int Count)> groups = by switch
        {
            DeviceGroup.Model => Named(await GroupAsync(devices, d => d.Model, stop), k => k ?? Unknown),
            DeviceGroup.Maker => Named(await GroupAsync(devices, d => d.Maker, stop), k => k ?? Unknown),
            DeviceGroup.Version => Named(await GroupAsync(devices, d => d.Version, stop), k => k ?? Unknown),
            DeviceGroup.Sdk => Named(await GroupAsync(devices, d => d.Sdk, stop), k => k ?? Unknown),
            DeviceGroup.Category => Named(await GroupAsync(devices, d => d.Category, stop), k => Categories.Find(k)?.Name.In(Language.French) ?? k ?? "aucune"),
            DeviceGroup.Online => Named(await GroupAsync(devices, d => d.Online, stop), k => k ? "en ligne" : "hors ligne"),
            DeviceGroup.Linked => Named(await GroupAsync(devices, d => d.Linked, stop), k => k ? "reliés" : "non reliés"),
            _ => await AccountNamesAsync(await GroupAsync(devices, d => d.AccountId, stop), stop),
        };
        return Grouped(null, by.ToString().ToLowerInvariant(), groups, false);
    }

    [Description("Compte les comptes clients et les regroupe : par mois de création (dans l'ordre du temps), ou suspendus ou non.")]
    private async Task<object> CountAccountsAsync(
        AccountGroup by,
        [Description("Seulement les comptes créés dans cette période. " + PeriodHelp + " Absent : tous.")] NamedPeriod? period = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-01.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var found = db.Customers;
        string? words = null;
        if (period is { } named)
        {
            var (span, error) = Periods.Resolve(named, from, to, clock.GetUtcNow(), Zone);
            if (span is not { } dates) return new { error };
            found = found.Where(a => a.CreatedAt >= dates.From && a.CreatedAt < dates.To);
            words = $"{Local(dates.From)} - {Local(dates.To)}";
        }
        var zone = ZoneIdOf(Zone);
        List<(string Key, int Count)> groups = by == AccountGroup.Month
            ? Months(await GroupAsync(found, a => new ValueTuple<int, int>(
                TimeZoneInfo.ConvertTimeBySystemTimeZoneId(a.CreatedAt.UtcDateTime, zone).Year,
                TimeZoneInfo.ConvertTimeBySystemTimeZoneId(a.CreatedAt.UtcDateTime, zone).Month), stop))
            : Named(await GroupAsync(found, a => a.SuspendedAt != null, stop), k => k ? "suspendus" : "actifs");
        return Grouped(words, by.ToString().ToLowerInvariant(), groups, by == AccountGroup.Month);
    }

    [Description("Compte les appels à un service d'IA. clients : ceux des comptes clients ce mois-ci, par compte seulement. administration : ceux de l'assistant de l'administration sur une période, par jour, mois, service, modèle, résultat ou collaborateur.")]
    private async Task<object> CountAiCallsAsync(
        AiCallScope scope, AiCallGroup by,
        [Description("Pour administration : " + PeriodHelp + " Absent : ce mois-ci.")] NamedPeriod period = NamedPeriod.ThisMonth,
        string? from = null, string? to = null, CancellationToken stop = default)
    {
        if (scope == AiCallScope.Clients)
        {
            var month = await db.AiThisMonth.Select(c => new { c.AccountId, c.Calls }).ToListAsync(stop);
            return Grouped("ce mois-ci", "account", await AccountNamesAsync([.. month.Select(m => (m.AccountId, m.Calls))], stop), false);
        }
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        var calls = db.AiCalls.Where(c => c.At >= dates.From && c.At < dates.To);
        var zone = ZoneIdOf(Zone);
        List<(string Key, int Count)> groups = by switch
        {
            AiCallGroup.Day => Counting.Days(await GroupAsync(calls, c => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(c.At.UtcDateTime, zone).Date, stop)),
            AiCallGroup.Month => Months(await GroupAsync(calls, c => new ValueTuple<int, int>(
                TimeZoneInfo.ConvertTimeBySystemTimeZoneId(c.At.UtcDateTime, zone).Year, TimeZoneInfo.ConvertTimeBySystemTimeZoneId(c.At.UtcDateTime, zone).Month), stop)),
            AiCallGroup.Provider => Named(await GroupAsync(calls, c => c.Provider, stop)),
            AiCallGroup.Model => Named(await GroupAsync(calls, c => c.Model, stop)),
            AiCallGroup.Outcome => Named(await GroupAsync(calls, c => c.Outcome, stop)),
            _ => Named(await GroupAsync(calls, c => db.Users.Where(o => o.Id == c.OperatorId).Select(o => o.Pseudonym).FirstOrDefault(), stop), k => k ?? "collaborateur retiré"),
        };
        return Grouped($"{Local(dates.From)} - {Local(dates.To)}", by.ToString().ToLowerInvariant(), groups, by is AiCallGroup.Day or AiCallGroup.Month);
    }

    /// <summary>« Famille Durand (id) » : deux comptes peuvent porter le même nom, son numéro les sépare.</summary>
    private async Task<List<(string, int)>> AccountNamesAsync(List<(Guid Key, int Count)> groups, CancellationToken stop)
    {
        var ids = groups.Select(g => g.Key).ToList();
        var names = await db.Accounts.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => $"{a.Name} ({a.Id})", stop);
        return Named(groups, id => names.GetValueOrDefault(id) ?? "compte effacé");
    }
}
