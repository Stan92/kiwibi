using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Users;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using static Kiwibi.Application.Ai.Counting;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Les comptages : la base regroupe et compte, le modèle ne reçoit que les nombres. Mêmes filtres et mêmes droits que
/// les listes ; jours et heures à l'heure de la personne.
/// </summary>
public sealed partial class ReadingTools
{
    private const string PeriodHelp =
        "« aujourd'hui » : today ; « hier » : yesterday ; « cette semaine », « depuis le début de la semaine », « depuis lundi » : this_week ; « la semaine dernière » : last_week ; « ce mois-ci », « depuis le début du mois » : this_month ; « le mois dernier » : last_month ; « ces 7 / 30 derniers jours » : last_7_days, last_30_days ; « depuis 24 heures » : last_24_hours ; une autre date ou une autre durée : custom, avec from et to (366 jours au plus).";

    public enum EventGroup { Device, Kind, Day, Hour, Weekday }

    public enum AlertGroup { Rule, Device, Place, Day }

    public enum SignInGroup { Person, Day, Result, Country }

    public enum CommandGroup { Device, Person, Result, Command, Day }

    [Description("Compte des événements sur une période et les regroupe, pour « quel appareil s'est déconnecté le plus souvent hier ? » (kind offline, by device), « à quelle heure y a-t-il le plus de mouvements ? » (kind motion, by hour), « quel jour de la semaine… » (by weekday). Les groupes sont donnés du plus grand au plus petit, ou dans l'ordre du temps pour day, hour et weekday ; « most » est le plus grand. Ce qui est fermé à l'assistant n'est pas compté.")]
    private async Task<object> CountEventsAsync(
        [Description(PeriodHelp)] NamedPeriod period,
        [Description("device : par appareil ; kind : par sorte d'événement ; day : par jour ; hour : par heure de la journée ; weekday : par jour de la semaine.")] EventGroup by,
        [Description("« offline » : passages hors ligne (« s'est déconnecté », « a perdu la connexion ») ; « online » : retours en ligne ; « connection » : les deux ; « commands » : fins de commandes ; ou le code d'un événement (voir get_device). Absent : tous.")] string? kind = null,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        (device, kind) = (Blank(device), Blank(kind));
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var events = ListEventsHandler.Filtered(db, new ListEvents(device, false, 1, 1, kind, new Period(dates.From, dates.To), true));
        var zone = ZoneId;
        List<(string Key, int Count)> groups = by switch
        {
            EventGroup.Device => await DevicesAsync(await GroupAsync(events, e => e.DeviceId, stop), stop),
            EventGroup.Kind => await KindsAsync(events, stop),
            EventGroup.Day => Counting.Days(await GroupAsync(events, e => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.At.UtcDateTime, zone).Date, stop)),
            EventGroup.Hour => Hours(await GroupAsync(events, e => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.At.UtcDateTime, zone).Hour, stop)),
            _ => Weekdays(await GroupAsync(events, e => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.At.UtcDateTime, zone).DayOfWeek, stop)),
        };
        Sources.Add(new AiSource(AiSourceKind.Events, device is null ? "Tous les appareils" : (await FindAsync(device, stop))!.Name, device));
        return Grouped(dates, by.ToString(), groups, by is EventGroup.Day or EventGroup.Hour or EventGroup.Weekday);
    }

    [Description("Compte les alertes ouvertes à un moment de la période et les regroupe : par règle, appareil, lieu ou jour d'ouverture. Groupes du plus grand au plus petit (dans l'ordre du temps pour day) ; « most » est le plus grand.")]
    private async Task<object> CountAlertsAsync(
        [Description(PeriodHelp)] NamedPeriod period,
        AlertGroup by,
        [Description("open : encore en cours ; closed : terminées ; all : toutes.")] AlertState state = AlertState.All,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = Blank(device);
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var alerts = ListAlertsHandler.Filtered(db, new ListAlerts(
            state == AlertState.Open, 1, true, 1, device, new Period(dates.From, dates.To), state == AlertState.Closed));
        var zone = ZoneId;
        List<(string Key, int Count)> groups = by switch
        {
            AlertGroup.Rule => Named(await GroupAsync(alerts, a => a.Rule!.Name, stop)),
            AlertGroup.Device => await DevicesAsync(await GroupAsync(alerts, a => a.DeviceId, stop), stop),
            AlertGroup.Place => Named(await GroupAsync(alerts, a => db.Places.Where(p => p.Id == a.Device!.PlaceId).Select(p => p.Name).First(), stop)),
            _ => Counting.Days(await GroupAsync(alerts, a => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(a.OpenedAt!.Value.UtcDateTime, zone).Date, stop)),
        };
        Sources.Add(new AiSource(AiSourceKind.Alerts, "Alertes"));
        return Grouped(dates, by.ToString(), groups, by == AlertGroup.Day);
    }

    [Description("Compte les connexions à Kiwibi (réussies et refusées) et les regroupe : par personne, jour, résultat ou pays d'où elles venaient. Réservé aux administrateurs, comme la page « Connexions » ; jamais d'adresse IP.")]
    private async Task<object> CountSignInsAsync(
        [Description(PeriodHelp)] NamedPeriod period,
        SignInGroup by,
        [Description("Vrai : seulement les réussies ; faux : seulement les refusées. Absent : toutes.")] bool? success = null,
        [Description("Une partie du nom d'une personne. Absent : tout le monde.")] string? person = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        if (ListSignInsHandler.Filtered(db, current, new ListSignIns(Blank(person), success, new Period(dates.From, dates.To), 1)) is not { } found)
            return SignInsRefused;
        var zone = ZoneId;
        List<(string Key, int Count)> groups = by switch
        {
            SignInGroup.Person => Named(await GroupAsync(found, s => s.User!.DisplayName, stop)),
            SignInGroup.Day => Counting.Days(await GroupAsync(found, s => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(s.At.UtcDateTime, zone).Date, stop)),
            SignInGroup.Result => Named(await GroupAsync(found, s => s.Kind, stop), k => k == SignInKind.Success ? "réussie" : "refusée"),
            _ => Named(await GroupAsync(found, s => s.Place, stop), Country),
        };
        Sources.Add(new AiSource(AiSourceKind.SignIns, "Connexions"));
        return Grouped(dates, by.ToString(), groups, by == SignInGroup.Day);
    }

    [Description("Compte les commandes envoyées aux appareils et les regroupe : par appareil, personne qui l'a donnée, résultat (faite, échouée, sans réponse, en attente), commande ou jour. « Kiwibi » : partie d'elle-même, par un scénario ou une programmation.")]
    private async Task<object> CountCommandsAsync(
        [Description(PeriodHelp)] NamedPeriod period,
        CommandGroup by,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = Blank(device);
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var commands = db.Commands.AsNoTracking().Where(c => c.CreatedAt >= dates.From && c.CreatedAt < dates.To && c.Type != Order.Unlink
            && (device == null || c.DeviceId == device) && db.Devices.Any(d => d.Id == c.DeviceId && d.ForAssistant));
        var zone = ZoneId;
        List<(string Key, int Count)> groups = by switch
        {
            CommandGroup.Device => await DevicesAsync(await GroupAsync(commands, c => c.DeviceId, stop), stop),
            CommandGroup.Person => Named(await GroupAsync(commands, c => db.Users.Where(u => u.Id == c.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(), stop),
                name => name ?? "Kiwibi"),
            CommandGroup.Result => Named(await GroupAsync(commands, c => c.Status, stop), Result),
            CommandGroup.Command => await CommandNamesAsync(await GroupAsync(commands, c => c.Type, stop), stop),
            _ => Counting.Days(await GroupAsync(commands, c => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(c.CreatedAt.UtcDateTime, zone).Date, stop)),
        };
        Sources.Add(device is null ? new AiSource(AiSourceKind.Events, "Tous les appareils") : new AiSource(AiSourceKind.Device, (await FindAsync(device, stop))!.Name, device));
        return Grouped(dates, by.ToString(), groups, by == CommandGroup.Day);
    }

    // --- Ce que ces comptages ont en commun

    internal static readonly object SignInsRefused = new
    {
        error = "Les connexions sont réservées aux administrateurs du compte : cette personne n'y a pas accès.",
    };

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>Le fuseau tel que PostgreSQL le connaît (« Europe/Paris ») : sous Windows, .NET peut en donner un autre nom.</summary>
    private string ZoneId => Counting.ZoneIdOf(Zone);

    private async Task<List<(string, int)>> DevicesAsync(List<(string Key, int Count)> groups, CancellationToken stop)
    {
        var seen = await SeenAsync(groups.Select(g => g.Key), stop);
        return Named(groups, id => seen.TryGetValue(id, out var d) ? d.Device.Name : id);
    }

    /// <summary>« Hors ligne », « Mouvement »… : la sorte d'un événement, avec les mots de sa carte.</summary>
    private async Task<List<(string, int)>> KindsAsync(IQueryable<DeviceEvent> events, CancellationToken stop)
    {
        var groups = await GroupAsync(events, e => new { e.DeviceId, e.Type, e.Signal }, stop);
        var seen = await SeenAsync(groups.Select(g => g.Key.DeviceId), stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        return Named(groups, k => k.Type switch
        {
            EventType.Online => "En ligne",
            EventType.Offline => "Hors ligne",
            EventType.CardReplaced => "Carte remplacée",
            EventType.WatchPaused => "Surveillance en pause",
            EventType.WatchResumed => "Surveillance reprise",
            EventType.CommandDone => "Commande faite",
            EventType.CommandFailed => "Commande échouée",
            EventType.CommandExpired => "Commande sans réponse",
            _ => (seen.TryGetValue(k.DeviceId, out var d) ? d.Catalog : catalog).Find(k.Signal!, SignalKind.Event)?.Name ?? k.Signal!.Split('.')[0],
        });
    }

    private async Task<List<(string, int)>> CommandNamesAsync(List<(string Key, int Count)> groups, CancellationToken stop)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        return Named(groups, code => catalog.FindOrder(code)?.Name ?? code);
    }

    private static string Result(CommandStatus status) => status switch
    {
        CommandStatus.Done => "faite",
        CommandStatus.Failed => "échouée",
        CommandStatus.Expired => "sans réponse",
        _ => "en attente",
    };

    /// <summary>« Lyon, France » : le pays est la dernière partie.</summary>
    private static string Country(string? place) => place?.Split(',').Last().Trim() is { Length: > 0 } country ? country : "inconnu";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("fr-FR");

    private object Grouped(Span dates, string by, List<(string Key, int Count)> groups, bool inTimeOrder) =>
        Counting.Grouped(Words(dates), by, groups, inTimeOrder);
}
