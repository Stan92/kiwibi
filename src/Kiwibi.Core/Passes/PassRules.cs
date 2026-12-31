using Kiwibi.Core.Walls;

namespace Kiwibi.Core.Passes;

/// <summary>Où en est un accès de passage.</summary>
public enum PassPhase
{
    /// <summary>Il commence plus tard.</summary>
    Upcoming,
    Open,
    /// <summary>Hors de ses heures : il rouvrira.</summary>
    Closed,
    /// <summary>Sa date est passée, ou il a été retiré.</summary>
    Ended,
}

/// <summary>Les heures d'un accès, à l'heure du lieu. Elles peuvent passer minuit.</summary>
public sealed record PassHours(TimeOnly From, TimeOnly To, TimeZoneInfo Zone)
{
    public bool Covers(DateTimeOffset at) =>
        WallRules.IsNight(TimeOnly.FromTimeSpan(TimeZoneInfo.ConvertTime(at, Zone).TimeOfDay), From, To);
}

/// <summary>Un accès de passage : quelques boutons, quelques jours, pour quelqu'un qui n'a pas de compte.</summary>
public static class PassRules
{
    public const int MaxName = 40;
    public const int MaxDays = 30;
    /// <summary>Boutons, ambiances et mesures.</summary>
    public const int MaxThings = 12;
    /// <summary>En cours en même temps, par compte.</summary>
    public const int MaxOpen = 10;
    /// <summary>Terminé, il reste montré ce temps-là.</summary>
    public static readonly TimeSpan ShownAfter = TimeSpan.FromDays(30);
    /// <summary>Puis ce temps-là en base : le journal des commandes dit encore qui les a données.</summary>
    public const int KeptMonths = 12;

    /// <summary>
    /// Ce qu'un accès peut montrer. Jamais une caméra, ni le mode de la maison (il dit si elle est vide), ni la liste des
    /// appareils ou des alertes.
    /// </summary>
    public static bool Fits(WidgetKind kind) => kind is WidgetKind.Button or WidgetKind.Scene or WidgetKind.Value;

    public static bool IsValidPeriod(DateTimeOffset from, DateTimeOffset to, DateTimeOffset now) =>
        to > from && to > now && to - from <= TimeSpan.FromDays(MaxDays) && from <= now.AddDays(365);

    public static PassPhase PhaseOf(DateTimeOffset now, DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset? endedAt, PassHours? hours) =>
        endedAt is not null || now >= endsAt ? PassPhase.Ended
        : now < startsAt ? PassPhase.Upcoming
        : hours?.Covers(now) == false ? PassPhase.Closed
        : PassPhase.Open;
}
