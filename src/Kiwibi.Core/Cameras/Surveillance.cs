using System.Text.Json;
using Kiwibi.Core.Modes;

namespace Kiwibi.Core.Cameras;

/// <summary>Ce que fait une caméra quand le mode de la maison ne lui demande pas de surveiller.</summary>
public enum SurveillanceRest { Watch, Pause, Hours }

/// <summary>Une plage de pause, certains jours de la semaine.</summary>
/// <param name="Days">« 12345 » : du lundi (1) au vendredi (5). Une plage qui passe minuit est du jour où elle commence.</param>
/// <param name="To">Égale à <paramref name="From"/> : vingt-quatre heures.</param>
public sealed record PauseHours(string Days, TimeOnly From, TimeOnly To);

/// <summary>
/// Quand une caméra surveille, et quand elle est en pause : ni mouvement ni personne n'est alors gardé. Le mode de la maison
/// l'emporte sur les heures.
/// </summary>
/// <param name="Modes">Dans ces modes, elle surveille toujours.</param>
/// <param name="Rest">Dans les autres, ou si le lieu n'a pas de mode.</param>
/// <param name="Since">Réglée à ce moment : avant, elle surveillait.</param>
/// <param name="LeaveMinutes">Quand la maison se vide, elle ne reprend qu'après : le temps de sortir.</param>
public sealed record Surveillance(HouseMode[] Modes, SurveillanceRest Rest, PauseHours[] Hours, int LeaveMinutes, string TimeZone, DateTimeOffset Since = default)
{
    public const int MaxHours = 6, MaxLeaveMinutes = 30, UsualLeaveMinutes = 2;

    /// <summary>Lit ce qu'une page envoie, ou dit pourquoi c'est impossible.</summary>
    public static (Surveillance? Value, Text? Error) Read(HouseMode[]? modes, SurveillanceRest rest, PauseHours[]? hours, int leave, string zone)
    {
        // Gardées même quand elles ne servent pas : en changeant d'avis, on les retrouve.
        var slots = hours ?? [];
        if (!Enum.IsDefined(rest) || (modes ?? []).Any(m => m == HouseMode.Present || !Enum.IsDefined(m))) return (null, T("Ce réglage n'existe pas."));
        if (slots.Length > MaxHours) return (null, T($"{MaxHours} plages de pause au plus."));
        if (rest == SurveillanceRest.Hours && slots.Length == 0) return (null, T("Ajoutez au moins une plage de pause."));
        if (slots.Any(s => s.Days is not { Length: > 0 and <= 7 } || s.Days.Any(c => c is < '1' or > '7') || s.Days.Distinct().Count() != s.Days.Length))
            return (null, T("Choisissez au moins un jour pour chaque plage."));
        if (leave is < 0 or > MaxLeaveMinutes) return (null, T($"La caméra reprend {MaxLeaveMinutes} minutes après votre départ, au plus tard."));
        return (new([.. (modes ?? []).Distinct().Order()], rest, [.. slots.Select(s => s with { Days = string.Concat(s.Days.Order()) })], leave, zone), null);
    }

    /// <summary>Ce que fait une caméra que personne n'a réglée.</summary>
    public static Surveillance Usual(string zone) => new([HouseMode.Away, HouseMode.Vacation], SurveillanceRest.Watch, [], UsualLeaveMinutes, zone);

    /// <summary>Le mode d'avant ne compte que le temps de sortir.</summary>
    public bool IsLeaving(DateTimeOffset at, (HouseMode Mode, DateTimeOffset Since) mode) =>
        Modes.Contains(mode.Mode) && mode.Mode.IsEmpty() && at < mode.Since.AddMinutes(LeaveMinutes);

    /// <summary>Est-elle en pause à cet instant, après ces modes, du plus ancien à celui du moment ? Vide : le lieu n'en a pas.</summary>
    public bool IsPaused(DateTimeOffset at, IReadOnlyList<(HouseMode Mode, DateTimeOffset Since)> modes)
    {
        if (at < Since) return false;
        var was = false;
        for (var i = 1; i < modes.Count; i++) was = IsPaused(modes[i].Since, modes[i - 1], was);
        return IsPaused(at, modes.Count == 0 ? null : modes[^1], was);
    }

    /// <summary>Est-elle en pause à cet instant ?</summary>
    /// <param name="mode">Le mode du lieu et depuis quand ; null : il n'en a pas.</param>
    /// <param name="was">Elle l'était jusqu'ici : elle le reste le temps de sortir.</param>
    public bool IsPaused(DateTimeOffset at, (HouseMode Mode, DateTimeOffset Since)? mode, bool was)
    {
        if (mode is { } now && Modes.Contains(now.Mode)) return was && IsLeaving(at, now);
        return Rest switch
        {
            // Sans mode, personne ne pourrait lui dire que la maison est vide : dans le doute, elle surveille.
            SurveillanceRest.Pause => mode is not null,
            SurveillanceRest.Hours => Hours.Any(h => Contains(h, at)),
            _ => false,
        };
    }

    /// <summary>Quand elle changera d'elle-même, si le mode reste le même. Null : pas dans la semaine.</summary>
    public DateTimeOffset? Next(DateTimeOffset now, (HouseMode Mode, DateTimeOffset Since)? mode, bool paused)
    {
        if (mode is { } known && Modes.Contains(known.Mode)) return paused ? known.Since.AddMinutes(LeaveMinutes) : null;
        if (Rest != SurveillanceRest.Hours) return null;
        var today = Day(now);
        // Huit jours : la même plage, la semaine prochaine.
        return Enumerable.Range(-1, 10).Select(i => today.AddDays(i)).SelectMany(day => Hours.Where(h => On(h, day)).Select(h => Span(h, day)))
            .SelectMany(span => new[] { span.Start, span.End }).Where(at => at > now).Order()
            .Select(at => (DateTimeOffset?)at).FirstOrDefault(at => IsPaused(at!.Value, mode, paused) != paused);
    }

    private TimeZoneInfo Zone => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;

    private DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone).DateTime);

    private static bool On(PauseHours hours, DateOnly day) => hours.Days.Contains((char)('0' + (day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek)));

    private bool Contains(PauseHours hours, DateTimeOffset at)
    {
        var today = Day(at);
        return new[] { today, today.AddDays(-1) }.Any(day => On(hours, day) && Span(hours, day) is var span && at >= span.Start && at < span.End);
    }

    private (DateTimeOffset Start, DateTimeOffset End) Span(PauseHours hours, DateOnly day) =>
        (Instant(day, hours.From), Instant(hours.To <= hours.From ? day.AddDays(1) : day, hours.To));

    private DateTimeOffset Instant(DateOnly day, TimeOnly time)
    {
        var (local, zone) = (day.ToDateTime(time), Zone);
        // Au passage à l'heure d'été, une heure n'existe pas : la suivante.
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    public bool Equals(Surveillance? other) => other is not null && ToString() == other.ToString();

    public override int GetHashCode() => ToString().GetHashCode();

    /// <summary>L'historique des réglages compare ce texte.</summary>
    public override string ToString() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}
