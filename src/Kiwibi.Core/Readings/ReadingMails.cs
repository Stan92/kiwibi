using Kiwibi.Core.Ai;
using Kiwibi.Core.Schedules;

namespace Kiwibi.Core.Readings;

/// <summary>À quel rythme une personne reçoit ses mesures ; elle peut en choisir plusieurs.</summary>
public enum MailRhythm { Daily, Weekly, Monthly }

public static class ReadingMails
{
    /// <summary>L'heure du départ, chez la personne : les mesures arrivées en retard pendant la nuit y sont déjà.</summary>
    private static readonly TimeOnly Leaves = new(7, 0);

    /// <summary>Le prochain départ : demain, lundi prochain ou le premier du mois prochain, au matin.</summary>
    public static DateTimeOffset Next(MailRhythm rhythm, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (rhythm != MailRhythm.Monthly)
            return new Timetable(null, rhythm == MailRhythm.Weekly ? "1" : "1234567", Leaves).Next(now, zone)!.Value.ToUniversalTime();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var first = new DateOnly(today.Year, today.Month, 1);
        var next = new Timetable(first, "", Leaves).Next(now, zone) ?? new Timetable(first.AddMonths(1), "", Leaves).Next(now, zone);
        return next!.Value.ToUniversalTime();
    }

    /// <summary>Ce que raconte celui qui part à cette heure : la veille, la semaine ou le mois écoulé, à l'heure de la personne.</summary>
    public static Span Past(MailRhythm rhythm, DateTimeOffset due, TimeZoneInfo zone) => Periods.Resolve(rhythm switch
    {
        MailRhythm.Daily => NamedPeriod.Yesterday,
        MailRhythm.Weekly => NamedPeriod.LastWeek,
        _ => NamedPeriod.LastMonth,
    }, null, null, due, zone).Span!.Value;
}
