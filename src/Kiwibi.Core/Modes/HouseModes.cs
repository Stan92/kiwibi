namespace Kiwibi.Core.Modes;

/// <summary>Où en est la maison. Gardé en base par son nom.</summary>
public enum HouseMode { Present, Away, Night, Vacation }

/// <summary>« Nuit de 23:00 à 7:00 », à l'heure du lieu.</summary>
public sealed record NightHours(TimeOnly From, TimeOnly To, TimeZoneInfo Zone)
{
    public bool Contains(DateTimeOffset at)
    {
        var time = TimeOnly.FromTimeSpan(TimeZoneInfo.ConvertTime(at, Zone).TimeOfDay);
        return From < To ? time >= From && time < To : time >= From || time < To;
    }

    /// <summary>La dernière fois que l'une des deux heures est passée, et si c'était celle du soir.</summary>
    internal (DateTimeOffset At, bool Evening) Last(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).DateTime);
        return new[] { today, today.AddDays(-1) }
            .SelectMany(day => new[] { (At: On(day, From), Evening: true), (At: On(day, To), Evening: false) })
            .Where(b => b.At <= now).MaxBy(b => b.At);
    }

    private DateTimeOffset On(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        // L'heure qui n'existe pas, au printemps : une heure plus tard.
        if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }
}

public static class HouseModes
{
    /// <summary>Un mode qui se termine seul le fait dans l'année.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromDays(366);

    /// <summary>Personne n'est censé être là.</summary>
    public static bool IsEmpty(this HouseMode mode) => mode is HouseMode.Away or HouseMode.Vacation;

    /// <summary>
    /// Le mode que l'heure impose maintenant ; null s'il ne change pas. L'heure ne mène que de Présent à Nuit, et de Nuit à
    /// Présent : une maison vide le reste jusqu'à son retour.
    /// </summary>
    /// <param name="since">Le dernier changement, ou le dernier réglage des heures : une heure passée avant ne compte plus.
    /// Remis en « Présent » à minuit, un lieu n'est pas ramené aussitôt à « Nuit ».</param>
    /// <param name="until">Quand le mode choisi doit se terminer seul.</param>
    public static HouseMode? Next(HouseMode mode, DateTimeOffset since, DateTimeOffset? until, NightHours? night, DateTimeOffset now)
    {
        if (until is { } end)
        {
            if (end > now) return null;
            var back = night?.Contains(now) == true ? HouseMode.Night : HouseMode.Present;
            return back == mode ? null : back;
        }
        if (night is null || mode.IsEmpty()) return null;
        var (at, evening) = night.Last(now);
        if (at <= since) return null;
        return (mode, evening) switch
        {
            (HouseMode.Present, true) => HouseMode.Night,
            (HouseMode.Night, false) => HouseMode.Present,
            _ => null,
        };
    }
}
