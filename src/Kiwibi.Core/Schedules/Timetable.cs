using System.Globalization;
using Kiwibi.Core.Sky;

namespace Kiwibi.Core.Schedules;

/// <summary>Le soleil à la place d'une heure : au lever ou au coucher, tant de minutes après (avant, si c'est négatif).</summary>
public sealed record SunTime(SunEvent Event, int Offset, double Latitude, double Longitude)
{
    public const int MaxOffset = 120;
}

/// <summary>Quand une commande programmée part : une seule fois, ou certains jours de la semaine, à une heure donnée.</summary>
/// <param name="Date">Le jour, pour une seule fois. Null : elle se répète.</param>
/// <param name="Days">« 12345 » : du lundi (1) au vendredi (5). Vide pour une seule fois.</param>
/// <param name="Time">Sans effet quand elle suit le soleil.</param>
/// <param name="Sun">Null : à une heure fixe.</param>
public sealed record Timetable(DateOnly? Date, string Days, TimeOnly Time, SunTime? Sun = null)
{
    /// <summary>Près des pôles, le soleil peut rester des mois sans se lever ou se coucher : on cherche jusqu'à l'année suivante.</summary>
    private const int SunDays = 366;

    /// <summary>Lit ce qu'une page ou un assistant envoie, ou dit pourquoi c'est impossible.</summary>
    public static (Timetable? Value, Text? Error) Read(string? date, string? days, string? time, SunTime? sun = null)
    {
        var invariant = CultureInfo.InvariantCulture;
        var at = TimeOnly.MinValue;
        if (sun is { Offset: < -SunTime.MaxOffset or > SunTime.MaxOffset }) return (null, T("Le décalage avec le soleil est de deux heures au plus."));
        if (sun is null && !TimeOnly.TryParseExact(time?.Trim(), "HH:mm", invariant, DateTimeStyles.None, out at)) return (null, T("L'heure s'écrit « 07:30 »."));
        var (once, repeated) = (!string.IsNullOrWhiteSpace(date), !string.IsNullOrWhiteSpace(days));
        if (once == repeated) return (null, T("Choisissez une date, ou au moins un jour de la semaine."));
        if (once)
            return DateOnly.TryParseExact(date!.Trim(), "yyyy-MM-dd", invariant, DateTimeStyles.None, out var day)
                ? (new(day, "", at, sun), null) : (null, T("Cette date n'existe pas."));
        var week = days!.Trim();
        if (week.Any(c => c is < '1' or > '7') || week.Distinct().Count() != week.Length) return (null, T("Jours inconnus."));
        return (new(null, string.Concat(week.Order()), at, sun), null);
    }

    /// <summary>La première fois après cet instant. Null : il n'y en aura plus.</summary>
    public DateTimeOffset? Next(DateTimeOffset after, TimeZoneInfo zone)
    {
        if (Date is { } only) return Instant(only, zone) is { } once && once > after ? once : null;
        // Huit jours : si l'heure d'aujourd'hui est passée, le même jour de la semaine prochaine compte aussi.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        for (var i = Sun is null ? 0 : -1; i <= (Sun is null ? 7 : SunDays); i++)
        {
            var day = today.AddDays(i);
            if (!Days.Contains((char)('0' + (day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek)))) continue;
            if (Instant(day, zone) is { } at && at > after) return at;
        }
        return null;
    }

    /// <summary>Les prochaines fois, de quoi les relire avant de donner son accord.</summary>
    public List<DateTimeOffset> Upcoming(DateTimeOffset after, TimeZoneInfo zone, int count)
    {
        var found = new List<DateTimeOffset>();
        while (found.Count < count && Next(after, zone) is { } next) found.Add(after = next);
        return found;
    }

    /// <summary>Null : ce jour-là, le soleil ne se lève pas ou ne se couche pas.</summary>
    private DateTimeOffset? Instant(DateOnly day, TimeZoneInfo zone)
    {
        if (Sun is { } sun) return Sky.Sun.At(day, zone, sun.Latitude, sun.Longitude, sun.Event)?.AddMinutes(sun.Offset);
        var local = day.ToDateTime(Time);
        // Au passage à l'heure d'été, une heure n'existe pas : la commande part à la suivante.
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        // Au retour à l'heure d'hiver, une heure existe deux fois : seule la première compte.
        return new DateTimeOffset(local, zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local));
    }
}
