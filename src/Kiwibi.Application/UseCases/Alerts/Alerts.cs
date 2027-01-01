using Kiwibi.Application.Trash;
using System.Globalization;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <param name="Target">Le nom du lieu ou de l'appareil surveillé, ou « Garage, Maison » ; vide si la pièce a été supprimée.</param>
public sealed record AlertRuleView(
    Guid Id, string Name, Guid? PlaceId, string? DeviceId, string Target, AlertKind Kind, string? Signal,
    Comparison? Comparison, double? Threshold, int Minutes, bool Enabled, string? State = null, string? Element = null, string? ElementName = null, Guid? RoomId = null, bool Urgent = false,
    SilenceView? Silence = null, DateTimeOffset? AwayUntil = null, HouseMode[]? Modes = null);

/// <param name="DeviceId">Seulement les règles qui surveillent cet appareil : les siennes, celles de son lieu, et celles d'une pièce où il est, lui ou un objet derrière lui.</param>
public sealed record ListAlertRules(string? DeviceId = null);

public sealed class ListAlertRulesHandler(KiwibiDbContext db) : IQueryHandler<ListAlertRules, List<AlertRuleView>>
{
    public async Task<List<AlertRuleView>> HandleAsync(ListAlertRules query, CancellationToken stop)
    {
        var rules = await db.AlertRules
            .Where(r => query.DeviceId == null || r.DeviceId == query.DeviceId
                        || db.Devices.Any(d => d.Id == query.DeviceId && d.PlaceId == r.PlaceId
                            && (r.RoomId == null || d.RoomId == r.RoomId || d.ElementRooms.Any(e => e.RoomId == r.RoomId))))
            .OrderBy(r => r.Name).ThenBy(r => r.Id).Select(r => new AlertRuleView(
            r.Id, r.Name, r.PlaceId, r.DeviceId,
            r.RoomId != null
                ? db.Rooms.Where(o => o.Id == r.RoomId).Select(o => o.Name + ", " + db.Places.Where(p => p.Id == o.PlaceId).Select(p => p.Name).First()).FirstOrDefault() ?? ""
            : r.PlaceId != null
                ? db.Places.Where(p => p.Id == r.PlaceId).Select(p => p.Name).First()
                : db.Devices.Where(d => d.Id == r.DeviceId).Select(d => d.Name).First(),
            r.Kind, r.Signal, r.Comparison, r.Threshold, r.Minutes, r.Enabled, r.State, r.Element, null, r.RoomId, r.Urgent, SilenceView.Of(r.Silence), r.AwayUntil, r.Modes)).ToListAsync(stop);
        var ids = rules.Where(r => r.Element is not null).Select(r => r.DeviceId).Distinct().ToList();
        if (ids.Count == 0) return rules;
        // Le nom d'aujourd'hui : une porte se renomme. Retirée, il ne reste que la fin de son identifiant.
        var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        return [.. rules.Select(r => r.Element is not { } id ? r : r with
        {
            ElementName = DeviceOrders.ElementName(devices.GetValueOrDefault(r.DeviceId!), r.Signal, id),
        })];
    }
}

/// <summary>Crée une règle, ou modifie celle dont l'identifiant est donné.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SaveAlertRule(
    Guid? Id, string? Name, Guid? PlaceId, string? DeviceId, AlertKind Kind, string? Signal,
    Comparison? Comparison, double? Threshold, int Minutes, bool Enabled, string? State = null, string? Element = null, Guid? RoomId = null, bool Urgent = false,
    SilenceRequest? Silence = null, HouseMode[]? Modes = null);

/// <summary>Ce qui rend une règle possible ou non, pour celle que l'on enregistre comme pour celle que l'assistant propose.</summary>
public sealed class AlertRuleCheck(KiwibiDbContext db, CatalogCache catalogs, SilenceCheck silences)
{
    public const int MaxMinutes = 24 * 60;

    /// <summary>La raison du refus, ou null.</summary>
    public async Task<Error?> RefuseAsync(SaveAlertRule command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is null) return Names.Bad;
        // Les filtres de la base ne montrent que les lieux et les appareils de celui qui demande.
        var deviceId = string.IsNullOrWhiteSpace(command.DeviceId) ? null : command.DeviceId;
        // Les cartes surveillées peuvent avoir décrit elles-mêmes leurs mesures et leurs événements.
        var described = await db.Devices.AsNoTracking()
            .Where(d => d.Contract != null && (deviceId == null ? d.PlaceId == command.PlaceId : d.Id == deviceId))
            .Select(d => d.Contract).ToListAsync(stop);
        var catalog = described.Aggregate(await catalogs.GetAsync(stop), (all, contract) => all.For(contract));
        if ((command.Kind == AlertKind.State ? CheckState(command, described) : Check(command, catalog)) is { } refusal) return Error.Invalid(refusal);

        if (deviceId is null == command.PlaceId is null) return Error.Invalid(T("Choisissez un lieu ou un appareil."));
        if (command.RoomId is { } room && (deviceId is not null || !await db.Rooms.AnyAsync(r => r.Id == room && r.PlaceId == command.PlaceId, stop)))
            return Error.Invalid(T("Cette pièce n'existe plus : choisissez-en une autre."));
        if (deviceId is not null ? !await db.Devices.AnyAsync(d => d.Id == deviceId, stop)
                : !await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)) return Error.NotFound;
        if (command.Modes is { Length: > 0 } modes)
        {
            if (command.Kind == AlertKind.Silence) return Error.Invalid(T("« Aucun signe » se met déjà en attente quand la maison est vide."));
            if (modes.Any(m => !Enum.IsDefined(m))) return Error.Invalid(T("Ce mode n'existe pas."));
            var place = command.PlaceId ?? await db.Devices.Where(d => d.Id == deviceId).Select(d => (Guid?)d.PlaceId).SingleOrDefaultAsync(stop);
            if (!await db.PlaceModes.AnyAsync(m => m.PlaceId == place && m.Enabled, stop)) return Error.Invalid(T("Ce lieu ne se sert pas des modes de la maison."));
        }
        if (command is { Kind: AlertKind.State, Element: { } element })
        {
            var one = await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == deviceId, stop);
            if (one?.Elements.Any(e => e.Id == element && e.Kind == Elements.Split(command.Signal)?.Kind) != true)
                return Error.Invalid(T("Cet élément n'existe plus : la carte ne l'annonce pas."));
        }
        return command.Kind == AlertKind.Silence ? (await SilenceAsync(command, stop)).Error : null;
    }

    /// <summary>Les réglages d'une règle « aucun signe ». L'accord déjà noté vaut pour le même endroit seulement.</summary>
    public async Task<Result<SilenceWatch>> SilenceAsync(SaveAlertRule command, CancellationToken stop)
    {
        var before = command.Id is { } id ? await db.AlertRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, stop) : null;
        var same = before is not null && before.PlaceId == command.PlaceId && before.RoomId == command.RoomId
            && (before.DeviceId ?? "") == (command.DeviceId ?? "");
        return await silences.ReadAsync(command, same ? before!.Silence : null, stop);
    }

    private static Text? CheckState(SaveAlertRule rule, List<DeviceContract?> described) =>
        Elements.FindLasting(described.SelectMany(c => c?.Kinds ?? []), rule.Signal) is not { } state ? T("Cet état n'existe pas.")
        : !Elements.Takes(state, rule.State) ? T("Choisissez l'état à surveiller.")
        : rule.Minutes is >= 0 and <= MaxMinutes ? null : T("Le délai va de 0 à 24 heures.");

    private static Text? Check(SaveAlertRule rule, Catalog catalog)
    {
        var delay = rule.Minutes is >= 0 and <= MaxMinutes;
        return rule.Kind switch
        {
            AlertKind.Offline => rule.Minutes >= 1 && delay ? null : T("Le délai va de 1 minute à 24 heures."),
            AlertKind.Measure or AlertKind.Change when rule.Signal is null || catalog.Find(rule.Signal, SignalKind.Measure) is null => T("Cette mesure n'existe pas."),
            AlertKind.Measure when rule.Comparison is null || rule.Threshold is not { } limit || !double.IsFinite(limit) => T("Donnez un seuil."),
            AlertKind.Measure => delay ? null : T("Le délai va de 0 à 24 heures."),
            AlertKind.Change when rule.Comparison is null || rule.Threshold is not > 0 || !double.IsFinite(rule.Threshold.Value) => T("Dites de combien la mesure doit changer."),
            AlertKind.Change => rule.Minutes is >= Variations.Shortest and <= Variations.Longest ? null : T("Une variation se mesure sur 15 minutes à 24 heures."),
            AlertKind.Event => rule.Signal is not null && catalog.Find(rule.Signal, SignalKind.Event) is not null ? null : T("Cet événement n'existe pas."),
            AlertKind.Battery => rule.Minutes is >= BatteryNotice.Shortest and <= BatteryNotice.Longest ? null : T("Kiwibi prévient de 1 à 24 heures avant la fin de la batterie."),
            // Le reste est vérifié à part : SilenceCheck.
            AlertKind.Silence => null,
            AlertKind.Online => delay ? null : T("La durée d'absence va de 0 à 24 heures."),
            _ => T("Cette sorte de règle n'existe pas."),
        };
    }
}

public sealed class SaveAlertRuleHandler(KiwibiDbContext db, AlertRuleCheck check, TimeProvider clock)
    : ICommandHandler<SaveAlertRule, Done>
{
    public async Task<Result<Done>> HandleAsync(SaveAlertRule command, CancellationToken stop)
    {
        if (await check.RefuseAsync(command, stop) is { } refusal) return refusal;
        var silence = command.Kind == AlertKind.Silence ? (await check.SilenceAsync(command, stop)).Value : null;
        var name = Names.Clean(command.Name)!;
        var deviceId = string.IsNullOrWhiteSpace(command.DeviceId) ? null : command.DeviceId;
        var now = clock.GetUtcNow();
        AlertRule rule;
        if (command.Id is { } id)
        {
            if (await db.AlertRules.SingleOrDefaultAsync(r => r.Id == id, stop) is not { } existing) return Error.NotFound;
            rule = existing;
            // La règle n'est plus la même : ses alertes en cours se ferment, et elle repart de maintenant.
            await db.Alerts.Where(a => a.RuleId == id && a.OpenedAt == null).ExecuteDeleteAsync(stop);
            await db.Alerts.Where(a => a.RuleId == id && a.ClosedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.ClosedAt, now), stop);
            rule.EventCursor = Guid.CreateVersion7();
        }
        else db.AlertRules.Add(rule = new AlertRule { Name = name, CreatedAt = now });

        var measured = command.Kind.IsMeasured();
        (rule.Name, rule.PlaceId, rule.DeviceId, rule.Kind, rule.Enabled) = (name, deviceId is null ? command.PlaceId : null, deviceId, command.Kind, command.Enabled);
        (rule.RoomId, rule.Urgent) = (command.RoomId, command.Urgent);
        HouseMode[] modes = [.. (command.Modes ?? []).Distinct().Order()];
        if (!modes.SequenceEqual(rule.Modes)) rule.Modes = modes;
        rule.Signal = command.Kind is AlertKind.Offline or AlertKind.Online or AlertKind.Silence ? null
            : command.Kind == AlertKind.Battery ? BatteryReader.Metric : command.Signal;
        (rule.Comparison, rule.Threshold) = measured ? (command.Comparison, command.Threshold) : (null, null);
        (rule.State, rule.Element) = command.Kind == AlertKind.State ? (command.State, command.Element) : (null, null);
        rule.Minutes = command.Kind == AlertKind.Event ? 0 : command.Minutes;
        // Comparés avant d'être remplacés : l'historique ne note que ce qui change.
        if (silence?.ToString() != rule.Silence?.ToString()) rule.Silence = silence;
        rule.WatchedFrom = silence is null ? null : now;
        if (silence is null) rule.AwayUntil = null;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteAlertRule(Guid Id);

public sealed class DeleteAlertRuleHandler(KiwibiDbContext db, TrashBin bin) : ICommandHandler<DeleteAlertRule, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteAlertRule command, CancellationToken stop) =>
        await bin.PutAsync(db.AlertRules.Where(r => r.Id == command.Id), stop) ? new Done() : Error.NotFound;
}

/// <summary>Une coupure de plusieurs appareils, montrée à la place de leurs alertes.</summary>
/// <param name="Total">Combien répondaient dans ce lieu juste avant.</param>
/// <param name="Whole">Plus rien n'y répondait.</param>
public sealed record OutageView(
    Guid Id, DateTimeOffset Since, DateTimeOffset? EndedAt, List<OutageDeviceView> Devices, int Total, bool Whole, OutageCause Cause)
{
    /// <param name="names">Un appareil mis à la corbeille depuis n'y est plus, mais reste compté dans « Total ».</param>
    internal static OutageView Of(Outage o, IEnumerable<OutageDeviceView> names) => new(
        o.Id, o.Since, o.EndedAt, [.. names.Where(n => o.Devices.Contains(n.Id)).OrderBy(n => n.Name)], o.Total, o.Whole, o.Cause);
}

public sealed record OutageDeviceView(string Id, string Name);

/// <param name="Before">Pour une variation : la valeur d'où la mesure est partie.</param>
/// <param name="Blind">« Aucun signe » : plus aucun détecteur ne répond, on ne sait rien.</param>
/// <param name="Outage">Seulement dans une liste regroupée : l'alerte parle pour toute la coupure.</param>
public sealed record AlertView(
    Guid Id, string RuleName, AlertKind Kind, string? Signal, Comparison? Comparison, double? Threshold,
    string DeviceId, string DeviceName, string PlaceName, DateTimeOffset Since, DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt, double? Value, int Count, string? State = null, string? ElementName = null,
    double? Before = null, int Minutes = 0, bool Urgent = false, OutageView? Outage = null, bool Blind = false);

/// <summary>Les alertes, celles en cours d'abord, puis de la plus récente à la plus ancienne.</summary>
/// <param name="ForAssistant">Sans les appareils, les mesures ni les événements fermés à l'assistant.</param>
/// <param name="Grouped">Une coupure de plusieurs appareils ne fait qu'une ligne.</param>
/// <param name="Period">Celles qui ont été ouvertes à un moment de cette période.</param>
public sealed record ListAlerts(
    bool OnlyOpen, int Page, bool ForAssistant = false, int Size = Paging.Size, string? DeviceId = null, Period Period = default, bool OnlyClosed = false, bool Grouped = false);

public sealed class ListAlertsHandler(KiwibiDbContext db) : IQueryHandler<ListAlerts, Page<AlertView>>
{
    public async Task<Page<AlertView>> HandleAsync(ListAlerts query, CancellationToken stop)
    {
        var alerts = Filtered(db, query);
        var page = await View(db, alerts.OrderBy(a => a.ClosedAt != null).ThenByDescending(a => a.OpenedAt).ThenBy(a => a.Id))
            .ToPageAsync(await alerts.CountAsync(stop), query.Page, stop, query.Size);
        return query.Grouped ? page with { Items = await WithOutagesAsync(page.Items, stop) } : page;
    }

    /// <summary>Ce que l'écran montre d'alertes déjà ouvertes.</summary>
    internal static IQueryable<AlertView> View(KiwibiDbContext db, IQueryable<Alert> alerts) => alerts.Select(a => new AlertView(
        a.Id, a.Rule!.Name, a.Rule.Kind, a.Rule.Signal, a.Rule.Comparison, a.Rule.Threshold,
        a.DeviceId, a.Device!.Name, db.Places.Where(p => p.Id == a.Device.PlaceId).Select(p => p.Name).First(),
        a.Since, a.OpenedAt!.Value, a.ClosedAt, a.Value, a.Count, a.Rule.State, a.ElementName, a.Before, a.Rule.Minutes, a.Rule.Urgent, null, a.Rule.Kind == AlertKind.Silence && a.Unsure));

    private async Task<List<AlertView>> WithOutagesAsync(List<AlertView> rows, CancellationToken stop)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var outages = await db.Alerts.Where(a => ids.Contains(a.Id) && a.Outage != null && (a.Outage.AlertId == a.Id || a.Outage.BackAlertId == a.Id))
            .Select(a => new { a.Id, Outage = a.Outage! }).AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Outage, stop);
        if (outages.Count == 0) return rows;
        var fallen = outages.Values.SelectMany(o => o.Devices).Distinct().ToList();
        var names = await db.Devices.Where(d => fallen.Contains(d.Id)).Select(d => new OutageDeviceView(d.Id, d.Name)).ToListAsync(stop);
        return [.. rows.Select(r => outages.GetValueOrDefault(r.Id) is not { } o ? r : r with
        {
            Outage = OutageView.Of(o, names),
        })];
    }

    /// <summary>Une coupure se lit par la seule alerte qui parle pour toutes. Une alerte urgente garde sa ligne ; et sans l'alerte qui parle, chacune la sienne.</summary>
    public static IQueryable<Alert> Group(KiwibiDbContext db, IQueryable<Alert> alerts) => alerts.Where(a =>
        a.OutageId == null || a.Rule!.Urgent || a.Id == (a.Outage!.AlertId ?? a.Outage.BackAlertId)
        || !db.Alerts.Any(x => x.Id == (a.Outage!.AlertId ?? a.Outage.BackAlertId)));

    /// <summary>Les alertes que la demande désigne : la même règle pour les lister et les compter.</summary>
    public static IQueryable<Alert> Filtered(KiwibiDbContext db, ListAlerts query)
    {
        // Sans date d'ouverture, le problème n'a pas encore duré assez : ce n'est pas une alerte.
        var alerts = db.Alerts.Where(a => a.OpenedAt != null && (!query.OnlyOpen || a.ClosedAt == null || (query.Grouped && a.OutageId != null && a.Outage!.EndedAt == null))
            && (!query.ForAssistant || (a.Device!.ForAssistant && (a.Rule!.Signal == null
                || !a.Device.Closed.Any(c => a.Rule.Signal == c || a.Rule.Signal.StartsWith(c + ".")
                    || (a.Rule.Kind == AlertKind.State && c == AiView.ElementStates))))));
        if (query.Grouped) alerts = Group(db, alerts);
        if (query.OnlyClosed) alerts = alerts.Where(a => a.ClosedAt != null);
        if (query.DeviceId is { } device) alerts = alerts.Where(a => a.DeviceId == device);
        if (query.Period.From is { } from) alerts = alerts.Where(a => a.ClosedAt == null || a.ClosedAt >= from);
        if (query.Period.To is { } to) alerts = alerts.Where(a => a.OpenedAt < to);
        return alerts;
    }
}

public sealed record CountOpenAlerts;

public sealed class CountOpenAlertsHandler(KiwibiDbContext db) : IQueryHandler<CountOpenAlerts, int>
{
    public Task<int> HandleAsync(CountOpenAlerts query, CancellationToken stop) =>
        ListAlertsHandler.Filtered(db, new ListAlerts(OnlyOpen: true, 1, Grouped: true)).CountAsync(stop);
}

// --- Comment chacun veut être prévenu

/// <param name="QuietFrom">« 22:00 ». Vide, comme <paramref name="QuietTo"/> : pas d'heures calmes.</param>
/// <param name="UrgentAnytime">Les alertes urgentes préviennent quand même.</param>
/// <param name="UrgentRules">Le nom de celles qui surveillent ses lieux.</param>
public sealed record AlertPreferenceView(string? QuietFrom, string? QuietTo, string TimeZone, bool UrgentAnytime, string[] UrgentRules);

public sealed record GetAlertPreference;

public sealed class GetAlertPreferenceHandler(KiwibiDbContext db, CurrentAccount current)
    : IQueryHandler<GetAlertPreference, AlertPreferenceView>
{
    public async Task<AlertPreferenceView> HandleAsync(GetAlertPreference query, CancellationToken stop)
    {
        var mine = await db.AlertPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == current.UserId, stop)
                   ?? new AlertPreference();
        return new AlertPreferenceView(Clock.Write(mine.QuietFrom), Clock.Write(mine.QuietTo), mine.TimeZone, mine.UrgentAnytime,
            await db.AlertRules.Where(r => r.Enabled && r.Urgent).OrderBy(r => r.Name).ThenBy(r => r.Id).Select(r => r.Name).ToArrayAsync(stop));
    }
}

[AllowedFor(MemberRole.User)]
public sealed record SetAlertPreference(string? QuietFrom, string? QuietTo, string? TimeZone, bool UrgentAnytime = true);

public sealed class SetAlertPreferenceHandler(KiwibiDbContext db, CurrentAccount current)
    : ICommandHandler<SetAlertPreference, Done>
{
    public async Task<Result<Done>> HandleAsync(SetAlertPreference command, CancellationToken stop)
    {
        var (from, to) = (Clock.Read(command.QuietFrom), Clock.Read(command.QuietTo));
        if (from.Bad || to.Bad || from.Time is null != to.Time is null)
            return Error.Invalid(T("Donnez le début et la fin des heures calmes, ou laissez les deux vides."));
        if (command.TimeZone is not { Length: > 0 and <= 64 } zone || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            return Error.Invalid(T("Ce fuseau horaire n'existe pas."));

        var mine = await db.AlertPreferences.SingleOrDefaultAsync(p => p.UserId == current.UserId, stop);
        if (mine is null) db.AlertPreferences.Add(mine = new AlertPreference { UserId = current.UserId });
        (mine.QuietFrom, mine.QuietTo, mine.TimeZone, mine.UrgentAnytime) = (from.Time, to.Time, zone, command.UrgentAnytime);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Les heures, écrites « 22:00 » quelle que soit la langue du serveur.</summary>
internal static class Clock
{
    private const string Format = "HH:mm";

    public static string? Write(TimeOnly? time) => time?.ToString(Format, CultureInfo.InvariantCulture);

    public static (TimeOnly? Time, bool Bad) Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, false);
        return TimeOnly.TryParseExact(text.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? (time, false) : (null, true);
    }
}
