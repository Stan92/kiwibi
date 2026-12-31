using System.Globalization;
using Kiwibi.Core.Sky;

namespace Kiwibi.Core.Scenarios;

/// <summary>Les jours et les heures où un scénario a le droit de partir.</summary>
/// <param name="Days">« 12345 » : du lundi (1) au vendredi (5).</param>
/// <param name="From">Vide, comme <paramref name="To"/> : toute la journée.</param>
/// <param name="Night">Seulement quand il fait nuit, au lieu d'heures fixes.</param>
public sealed record TimeWindow(string Days, TimeOnly? From, TimeOnly? To, bool Night = false)
{
    /// <summary>Lit ce qu'une page ou un assistant envoie, ou dit pourquoi c'est impossible.</summary>
    public static (TimeWindow? Value, Text? Error) Read(string? days, string? from, string? to, bool night = false)
    {
        var week = days?.Trim() ?? "";
        if (week.Length == 0 || week.Any(c => c is < '1' or > '7') || week.Distinct().Count() != week.Length)
            return (null, T("Choisissez au moins un jour de la semaine."));
        week = string.Concat(week.Order());
        var free = string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to);
        if (night && !free) return (null, T("Choisissez des heures, ou la nuit, mais pas les deux."));
        if (free) return (new(week, null, null, night), null);
        static bool Time(string? text, out TimeOnly time) =>
            TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
        if (!Time(from, out var start) || !Time(to, out var end) || start == end)
            return (null, T("Donnez une heure de début et une heure de fin différentes, ou laissez les deux vides."));
        return (new(week, start, end), null);
    }

    /// <summary>« De 18:00 à 07:00 » passe minuit : la nuit entière appartient au jour où elle commence.</summary>
    /// <param name="position">Latitude et longitude du lieu, pour la nuit. Null : on ne sait pas, donc non.</param>
    public bool Contains(DateTimeOffset at, TimeZoneInfo zone, (double Latitude, double Longitude)? position = null)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var (day, time) = (DateOnly.FromDateTime(local.DateTime), TimeOnly.FromTimeSpan(local.TimeOfDay));
        if (Night)
        {
            if (position is not { } place || !Sun.IsNight(at, place.Latitude, place.Longitude)) return false;
            if (time.Hour < 12) day = day.AddDays(-1);
        }
        if (From is { } from && To is { } to)
        {
            if (from < to ? time < from || time >= to : time < from && time >= to) return false;
            if (from > to && time < to) day = day.AddDays(-1);
        }
        return Days.Contains((char)('0' + (day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek)));
    }
}

/// <summary>Ce dont un scénario se souvient d'un passage à l'autre.</summary>
/// <param name="Since">Le début de la condition. Null : elle n'est pas remplie, ou on n'en sait rien.</param>
/// <param name="Fired">Déjà parti pour cette fois : il attend qu'elle cesse.</param>
/// <param name="Engaged">Parti, il doit encore envoyer sa commande de retour.</param>
/// <param name="LastAt">Son dernier départ, aller ou retour.</param>
public sealed record TriggerState(DateTimeOffset? Since, bool Fired, bool Engaged, DateTimeOffset? LastAt);

/// <param name="Holds">La condition est-elle remplie ? Null : carte hors ligne, ou valeur trop ancienne pour le dire.</param>
/// <param name="Since">Depuis quand, si on le sait mieux que par les passages : le départ d'une carte.</param>
/// <param name="Returned">La mesure est revenue de l'autre côté du second seuil.</param>
/// <param name="Allowed">On est dans les jours et les heures choisis.</param>
/// <param name="Momentary">Un instant, sans durée : un événement, un retour en ligne.</param>
public sealed record Reading(bool? Holds, DateTimeOffset? Since = null, bool Returned = false, bool Allowed = true, bool Momentary = false);

public enum Departure
{
    None, Forward, Back,
    /// <summary>C'était le moment, mais <see cref="Reading.Allowed"/> le retient.</summary>
    Held,
}

public static class Trigger
{
    /// <summary>Entre deux départs d'un même scénario. Sans ce repos, deux scénarios se renverraient la balle sans fin.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Ce qu'il faut faire maintenant. Un scénario part une fois quand sa condition devient vraie, pas tant qu'elle le
    /// reste ; son retour ne suit que s'il est vraiment parti, même hors des heures choisies.
    /// </summary>
    /// <param name="delay">La durée minimale de la condition.</param>
    /// <param name="returns">Le scénario a une commande de retour.</param>
    /// <param name="waiting">
    /// Une de ses étapes « Attendre » est en cours : un nouveau départ ne fait que la relancer, sans repos ; le retour
    /// attend la fin de ce qui a commencé.
    /// </param>
    public static (TriggerState State, Departure Departure) Next(
        TriggerState state, Reading reading, TimeSpan delay, bool returns, DateTimeOffset now, bool waiting = false)
    {
        // Une horloge reculée ne doit pas le bloquer : seul un départ passé compte.
        var rested = waiting || state.LastAt is not { } last || now - last >= Rest || last > now;
        if (reading.Momentary)
            return reading.Holds != true || !rested ? (state, Departure.None)
                : reading.Allowed ? (state with { LastAt = now }, Departure.Forward) : (state, Departure.Held);
        // On ne sait pas : la durée est à reprouver, mais ce qui est déjà parti le reste.
        if (reading.Holds is not { } holds) return (state with { Since = null }, Departure.None);
        if (state.Engaged)
            return reading.Returned && rested && !waiting ? (new(null, false, false, now), Departure.Back) : (state, Departure.None);
        if (!holds) return (state with { Since = null, Fired = false }, Departure.None);

        state = state with { Since = state.Since ?? reading.Since ?? now };
        if (state.Fired || !rested || now - state.Since < delay) return (state, Departure.None);
        return reading.Allowed ? (state with { Fired = true, Engaged = returns, LastAt = now }, Departure.Forward) : (state, Departure.Held);
    }
}
