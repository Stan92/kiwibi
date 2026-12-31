using System.Text.Json;
using Kiwibi.Core.Catalog;

namespace Kiwibi.Core.Alerts;

/// <summary>
/// Ce qui peut prouver que quelqu'un est là : un événement d'une carte (« motion »), ou l'état d'un élément qu'elle porte
/// (« door.contact » de telle porte).
/// </summary>
/// <param name="Element">Vide pour un événement de la carte elle-même.</param>
public sealed record Sign(string Device, string Signal, string? Element = null)
{
    /// <summary>« cuisine/motion », « passerelle/door.contact/24d6 ».</summary>
    public string Key => Element is null ? $"{Device}/{Signal}" : $"{Device}/{Signal}/{Element}";

    public static Sign? Parse(string? key) => key?.Split('/') switch
    {
        [{ Length: > 0 } device, var signal] when Signs.Events.Contains(signal) => new(device, signal),
        [{ Length: > 0 } device, { Length: > 0 } signal, var element] when Elements.Split(signal) is not null && Elements.IsId(element) => new(device, signal, element),
        _ => null,
    };
}

public static class Signs
{
    /// <summary>Une commande de Kiwibi n'en est jamais un : une lampe allumée toute seule ne prouve rien.</summary>
    public static readonly string[] Events = ["motion", "person"];

    private static readonly string[] Presence = ["motion", "presence", "occupancy"];

    /// <summary>L'état de cette sorte d'éléments dont chaque changement est un signe : une porte, un détecteur. Null : aucun.</summary>
    public static ElementState? Of(ElementKind kind) => Elements.Lasting(kind).FirstOrDefault(s => !s.Alert
        && (IsPresence(kind, s) || s.Code == "contact" || (kind.Category == "contact" && s.Choices.Any(c => c.Code == "open"))));

    /// <summary>Tant qu'il dit « oui », quelqu'un est là : une personne assise ne fait changer aucun état.</summary>
    public static bool IsPresence(ElementKind kind, ElementState state) =>
        state.Kind == ParameterKind.Switch && (Presence.Contains(state.Code) || kind.Category == Categories.Motion);

    /// <summary>
    /// Ce qui a changé entre deux listes d'éléments : (élément, « door.contact », nouvelle valeur). Un état inconnu jusque-là
    /// n'est pas un changement : la carte vient de démarrer.
    /// </summary>
    public static IEnumerable<(string Element, string Signal, string Value)> Changes(
        IReadOnlyList<ElementKind> kinds, IReadOnlyList<Element> before, IReadOnlyList<Element> after)
    {
        foreach (var kind in kinds)
        {
            if (Of(kind) is not { } state) continue;
            foreach (var now in after.Where(e => e.Kind == kind.Kind))
                if (now.State?.GetValueOrDefault(state.Code) is { } value
                    && before.FirstOrDefault(e => e.Id == now.Id && e.Kind == now.Kind)?.State?.GetValueOrDefault(state.Code) is { } old && old != value)
                    yield return (now.Id, Elements.OrderCode(kind.Kind, state.Code), value);
        }
    }
}

/// <summary>Ce qu'une règle « aucun signe » ajoute aux autres : ses heures, ce qui compte, et l'accord de la personne.</summary>
/// <param name="To">Égale à <paramref name="From"/> : jour et nuit.</param>
/// <param name="Signs">Les clés des signes choisis (<see cref="Sign.Key"/>).</param>
/// <param name="ConsentBy">Qui a dit que la personne était au courant et d'accord, et quand.</param>
public sealed record SilenceWatch(TimeOnly From, TimeOnly To, string TimeZone, string[] Signs, string ConsentBy, DateTimeOffset ConsentAt)
{
    /// <summary>L'historique des réglages compare ce texte.</summary>
    public override string ToString() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}

/// <summary>Les heures surveillées, chaque jour, dans un fuseau horaire.</summary>
public readonly record struct WatchHours(TimeOnly From, TimeOnly To, TimeZoneInfo Zone)
{
    public bool Always => From == To;

    /// <summary>La durée d'une plage, en minutes.</summary>
    public int Minutes => Always ? 24 * 60 : (int)(To - From).TotalMinutes;

    /// <summary>La plage en cours ; null en dehors. Une plage qui passe minuit a commencé la veille.</summary>
    public (DateTimeOffset Start, DateTimeOffset End)? At(DateTimeOffset now)
    {
        if (Always) return (DateTimeOffset.MinValue, DateTimeOffset.MaxValue);
        var today = Day(now);
        foreach (var day in new[] { today, today.AddDays(-1) })
            if (On(day) is var range && now >= range.Start && now < range.End) return range;
        return null;
    }

    /// <summary>Les plages entre deux moments, coupées à ces moments.</summary>
    public IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> Between(DateTimeOffset from, DateTimeOffset to)
    {
        if (Always)
        {
            if (from < to) yield return (from, to);
            yield break;
        }
        var last = Day(to);
        for (var day = Day(from).AddDays(-1); day <= last; day = day.AddDays(1))
        {
            var (start, end) = On(day);
            (start, end) = (start < from ? from : start, end > to ? to : end);
            if (start < end) yield return (start, end);
        }
    }

    private DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone).DateTime);

    private (DateTimeOffset Start, DateTimeOffset End) On(DateOnly day) => (Instant(day, From), Instant(To < From ? day.AddDays(1) : day, To));

    private DateTimeOffset Instant(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        // Au passage à l'heure d'été, une heure n'existe pas : la suivante.
        if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }
}

public static class Silences
{
    /// <summary>En minutes : 1 à 24 heures.</summary>
    public const int Shortest = 60, Longest = 24 * 60;

    /// <summary>Tous les détecteurs muets depuis moins longtemps : un redémarrage, on n'en dit rien.</summary>
    public static readonly TimeSpan BlindAfter = TimeSpan.FromMinutes(30);

    /// <summary>
    /// D'où part le décompte : le plus récent du dernier signe, du début de la plage, et du moment où l'on a commencé
    /// (ou recommencé) à regarder. Null en dehors des heures surveillées.
    /// </summary>
    public static DateTimeOffset? CountsFrom(WatchHours hours, DateTimeOffset now, params DateTimeOffset?[] starts) =>
        hours.At(now) is { } range ? starts.OfType<DateTimeOffset>().Append(range.Start).Max() : null;

    /// <summary>
    /// Ce que la règle aurait fait : le plus long silence pendant les heures surveillées, et combien de fois elle aurait
    /// prévenu. Une fois par silence, même s'il dure plusieurs plages.
    /// </summary>
    /// <param name="signs">Dans l'ordre.</param>
    public static (TimeSpan Longest, int Times) Replay(
        IReadOnlyList<DateTimeOffset> signs, WatchHours hours, int minutes, DateTimeOffset from, DateTimeOffset to)
    {
        var (longest, times, warned) = (TimeSpan.Zero, 0, false);
        var next = 0;
        foreach (var (start, end) in hours.Between(from, to))
        {
            var since = start;
            void Gap(DateTimeOffset until)
            {
                var gap = until - since;
                if (gap > longest) longest = gap;
                if (gap < TimeSpan.FromMinutes(minutes) || warned) return;
                (times, warned) = (times + 1, true);
            }
            // Un signe d'en dehors des heures surveillées met fin au silence, sans compter dans la plage.
            for (; next < signs.Count && signs[next] < start; next++) warned = false;
            for (; next < signs.Count && signs[next] < end; next++)
            {
                Gap(signs[next]);
                (since, warned) = (signs[next], false);
            }
            Gap(end);
        }
        return (longest, times);
    }
}
