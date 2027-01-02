using Kiwibi.Application.Domain;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Faults;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Les comptages : regroupés par la base, à l'heure de la personne, avec les droits des listes.</summary>
public partial class AssistantTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    /// <summary>Hier, à cette heure de Paris.</summary>
    private static DateTimeOffset ParisYesterday(int hour, int minute = 0)
    {
        var day = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Paris).Date.AddDays(-1);
        return TimeZoneInfo.ConvertTimeToUtc(day.AddHours(hour).AddMinutes(minute), Paris);
    }

    private Task EventsAsync(string device, params (EventType Type, string? Signal, DateTimeOffset At)[] events) => AsAccountOfAsync(device, db =>
    {
        db.Events.AddRange(events.Select(e => new DeviceEvent { DeviceId = device, Type = e.Type, Signal = e.Signal, At = e.At }));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Quel_appareil_s_est_deconnecte_le_plus_souvent_hier_est_compte_par_le_serveur()
    {
        var (boss, key, _) = await OpenAsync();
        var house = await PlaceAsync(boss, "Maison");
        var (often, once, closed) = (await NewDeviceAsync(boss, house, "Box"), await NewDeviceAsync(boss, house, "Prise"), await NewDeviceAsync(boss, house, "Coffre"));
        await EventsAsync(often, (EventType.Offline, null, ParisYesterday(10)), (EventType.Offline, null, ParisYesterday(23, 30)),
            (EventType.Online, null, ParisYesterday(23, 40)), (EventType.Offline, null, ParisYesterday(24, 30)));   // la dernière : aujourd'hui, 0 h 30
        await EventsAsync(once, (EventType.Offline, null, ParisYesterday(12)), (EventType.Reported, "motion", ParisYesterday(12, 10)),
            (EventType.Reported, "motion", ParisYesterday(12, 20)));
        await EventsAsync(closed, (EventType.Offline, null, ParisYesterday(9)), (EventType.Offline, null, ParisYesterday(9, 5)), (EventType.Offline, null, ParisYesterday(9, 10)));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == closed).ExecuteUpdateAsync(s => s.SetProperty(d => d.ForAssistant, false)));
        var member = await MemberAsync(boss, MemberRole.User, house);
        cloud.Brain.Reads(key,
            ("count_events", """{"period":"yesterday","by":"device","kind":"offline"}"""),
            ("count_events", """{"period":"yesterday","by":"hour","kind":"offline"}"""),
            ("count_events", """{"period":"yesterday","by":"kind"}"""),
            ("count_events", """{"period":"this_week","by":"weekday","kind":"motion"}"""),
            ("count_sign_ins", """{"period":"today","by":"person"}"""));
        cloud.Brain.Says(key, "La box.");

        await AskAsync(member, "Quel appareil s'est déconnecté le plus souvent hier ?");

        var results = ResultsOf(key);
        Assert.Contains("\"total\":3", results[0]);   // ni celui d'aujourd'hui, ni ceux du coffre, fermé à l'assistant
        Assert.Contains("\"most\":{\"key\":\"Box\",\"count\":2}", results[0]);
        Assert.Contains("{\"key\":\"Prise\",\"count\":1}", results[0]);
        Assert.DoesNotContain("Coffre", results[0]);
        Assert.Contains("{\"key\":\"23:00-23:59\",\"count\":1}", results[1]);
        Assert.Contains("{\"key\":\"Hors ligne\",\"count\":3}", results[2]);
        Assert.Contains("{\"key\":\"En ligne\",\"count\":1}", results[2]);
        var weekday = System.Globalization.CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(TimeZoneInfo.ConvertTime(ParisYesterday(12), Paris).DayOfWeek);
        // Hier peut tomber la semaine dernière (un lundi) : seulement s'il est de cette semaine.
        if (TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Paris).DayOfWeek != DayOfWeek.Monday)
            Assert.Contains($"{{\"key\":\"{weekday}\",\"count\":2}}", results[3]);
        Assert.Contains("réservées aux administrateurs", results[4]);
    }

    [Fact]
    public async Task Les_pannes_se_lisent_et_se_comptent_sans_ce_qui_est_ferme()
    {
        var (boss, key, _) = await OpenAsync();
        var house = await PlaceAsync(boss, "Maison");
        var (often, closed) = (await NewDeviceAsync(boss, house, "Cave"), await NewDeviceAsync(boss, house, "Coffre"));
        Task FaultAsync(string device, int hour, FaultKind kind, FaultCause cause, string? element = null) => AsAccountOfAsync(device, db =>
        {
            db.Faults.Add(new Fault { DeviceId = device, Kind = kind, Cause = cause, Element = element, Since = ParisYesterday(hour), EndedAt = ParisYesterday(hour).AddMinutes(40) });
            return Task.CompletedTask;
        });
        await FaultAsync(often, 9, FaultKind.Offline, FaultCause.WeakWifi);
        await FaultAsync(often, 15, FaultKind.Offline, FaultCause.WeakWifi);
        await FaultAsync(often, 18, FaultKind.Battery, FaultCause.Unknown, "secret");
        await FaultAsync(closed, 9, FaultKind.Offline, FaultCause.Unknown);
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == closed).ExecuteUpdateAsync(s => s.SetProperty(d => d.ForAssistant, false)));
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == often).ExecuteUpdateAsync(s => s.SetProperty(d => d.Closed, new[] { AiView.ElementStates })));
        cloud.Brain.Reads(key, ("list_faults", """{"period":"yesterday"}"""), ("count_faults", """{"period":"yesterday","by":"device"}"""),
            ("count_faults", """{"period":"yesterday","by":"cause","kind":"offline"}"""));
        cloud.Brain.Says(key, "La cave.");

        await AskAsync(boss, "Qu'est-ce qui tombe en panne ?");

        var results = ResultsOf(key);
        Assert.Contains("\"total\":2", results[0]);
        Assert.Contains("\"duration\":\"40 min", results[0]);
        Assert.Contains("\"timesIn7Days\":2", results[0]);
        Assert.DoesNotContain("Coffre", results[0]);
        Assert.DoesNotContain("secret", results[0]);
        Assert.Contains("\"most\":{\"key\":\"Cave\",\"count\":2}", results[1]);
        Assert.Contains("\"count\":2", results[2]);
    }

    [Fact]
    public async Task Les_commandes_les_alertes_et_les_connexions_se_comptent_aussi()
    {
        var (boss, key, _, probe, fan) = await AutomationsAsync();
        await AsAccountOfAsync(fan, db =>
        {
            var me = db.Devices.IgnoreQueryFilters().Where(d => d.Id == fan).Select(d => d.AccountId).Single();
            var user = db.Memberships.IgnoreQueryFilters().Where(m => m.AccountId == me).Select(m => m.UserId).First();
            db.Commands.AddRange(
                new DeviceCommand { DeviceId = fan, Type = "switch", Status = CommandStatus.Done, CreatedBy = user, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5) },
                new DeviceCommand { DeviceId = fan, Type = "switch", Status = CommandStatus.Failed, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-4) });
            return Task.CompletedTask;
        });
        cloud.Brain.Reads(key,
            ("count_commands", """{"period":"last_24_hours","by":"person"}"""),
            ("count_commands", """{"period":"last_24_hours","by":"result"}"""),
            ("count_alerts", """{"period":"last_7_days","by":"rule"}"""),
            ("count_sign_ins", """{"period":"today","by":"result"}"""));
        cloud.Brain.Says(key, "Voilà.");

        await AskAsync(boss, "Combien de commandes ?");

        var results = ResultsOf(key);
        Assert.Contains("\"total\":2", results[0]);
        Assert.Contains("{\"key\":\"Kiwibi\",\"count\":1}", results[0]);
        Assert.Contains("{\"key\":\"échouée\",\"count\":1}", results[1]);
        Assert.Contains("{\"key\":\"faite\",\"count\":1}", results[1]);
        Assert.Contains("{\"key\":\"Cave humide\",\"count\":2}", results[2]);
        Assert.Contains("\"key\":\"réussie\"", results[3]);
        _ = probe;

        var (other, theirs, _) = await OpenAsync();
        cloud.Brain.Reads(theirs, ("count_alerts", """{"period":"last_7_days","by":"rule"}"""), ("count_commands", """{"period":"last_24_hours","by":"device"}"""));
        cloud.Brain.Says(theirs, "Rien.");
        await AskAsync(other, "Et chez les autres ?");
        Assert.All(ResultsOf(theirs), r => Assert.Contains("\"total\":0", r));
    }
}
