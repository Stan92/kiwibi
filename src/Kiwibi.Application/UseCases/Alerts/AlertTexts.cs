using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>Ce qu'une alerte dit, par notification, par e-mail ou dans un résumé.</summary>
internal static class AlertTexts
{
    private const int MaxNames = 8;

    /// <summary>Le titre d'une alerte et ses lignes ; celles d'une coupure quand elle parle pour plusieurs appareils.</summary>
    /// <param name="names">Les appareils des coupures (<see cref="NamesAsync"/>).</param>
    public static (Text Title, Text[] Lines) Say(Alert alert, string? place, IReadOnlyDictionary<string, string> names, Catalog catalog, TimeZoneInfo zone)
    {
        if (Group(alert) is { } outage) return Say(outage, alert.Rule!.Kind, place, names, zone);
        var where = Where(alert, place);
        return (Ready(alert.Rule!.Name), Ending(alert, catalog, zone) is { } ending
            ? [where, Describe(alert, catalog, zone), ending] : [where, Describe(alert, catalog, zone)]);
    }

    /// <summary>« Cave, Maison ». « Aucun signe » parle d'un lieu, pas du détecteur qui a donné le dernier.</summary>
    public static Text Where(Alert alert, string? place) =>
        alert.Rule!.Kind == AlertKind.Silence ? Ready(place ?? "") : Ready($"{alert.Device!.Name}, {place}");

    /// <summary>La coupure dont cette alerte parle. Une alerte urgente ne parle que d'elle-même.</summary>
    public static Outage? Group(Alert alert) =>
        alert is { Outage: { } outage, Rule.Urgent: false } && (outage.AlertId == alert.Id || outage.BackAlertId == alert.Id) ? outage : null;

    public static async Task<Dictionary<string, string>> NamesAsync(KiwibiDbContext db, IEnumerable<Alert> alerts, CancellationToken stop)
    {
        var ids = alerts.SelectMany(a => a.Outage?.Devices ?? []).Distinct().ToArray();
        return ids.Length == 0 ? [] : await db.Devices.IgnoreQueryFilters().Where(d => ids.Contains(d.Id) && d.DeletedAt == null).ToDictionaryAsync(d => d.Id, d => d.Name, stop);
    }

    private static (Text, Text[]) Say(Outage outage, AlertKind kind, string? place, IReadOnlyDictionary<string, string> names, TimeZoneInfo zone)
    {
        var count = outage.Devices.Count;
        var known = outage.Devices.Select(names.GetValueOrDefault).OfType<string>().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var listed = Ready(string.Join(", ", known.Take(MaxNames)) + (known.Count > MaxNames ? "…" : ""));
        if (outage.EndedAt is { } end)
        {
            var span = T($"Du {LocalTimes.Say(outage.Since, zone)} au {LocalTimes.Say(end, zone)}.");
            var title = kind == AlertKind.Online ? T($"{place} : {count} appareils sont revenus") : T($"{place} : {count} appareils n'ont pas répondu");
            return (title, outage.Cause switch
            {
                OutageCause.Power => [listed, span, T("Sans doute une coupure de courant : les cartes ont redémarré.")],
                OutageCause.Network => [listed, span, T("Sans doute une coupure d'Internet : les cartes n'ont pas redémarré.")],
                _ => [listed, span],
            });
        }
        var since = T($"Depuis le {LocalTimes.Say(outage.Since, zone)}, presque en même temps.");
        return (T($"{place} : {count} appareils ne répondent plus"),
            outage.Whole ? [listed, since, T("Plus rien ne répond dans ce lieu : sans doute Internet ou le courant.")]
            : count < outage.Total ? [listed, since, T($"{count} appareils sur {outage.Total} dans ce lieu.")] : [listed, since]);
    }

    /// <summary>La fin d'un problème. Une mesure qui ne monte plus n'est pas revenue à la normale pour autant.</summary>
    public static Text? Ending(Alert alert, Catalog catalog, TimeZoneInfo zone)
    {
        // Un retour en ligne n'est pas un problème : rien à dire de sa fin.
        if (alert.ClosedAt is not { } end || alert.Rule!.Kind == AlertKind.Online || WasPast(alert)) return null;
        var at = LocalTimes.Say(end, zone);
        if (alert.Rule.Kind == AlertKind.Silence && alert.Unsure) return T($"Un détecteur au moins répond de nouveau depuis le {at} : Kiwibi surveille.");
        if (alert.Rule.Kind == AlertKind.Silence && alert.LastAt > alert.Since) return T($"Un signe le {LocalTimes.Say(alert.LastAt, zone)}.");
        if (alert.Rule.Kind == AlertKind.Battery) return T($"Rechargée le {at}.");
        if (alert.Rule.Kind != AlertKind.Change) return T($"Le problème a pris fin le {at}.");
        var value = Quantity(alert, catalog)(alert.Value ?? 0);
        return alert.Rule.Comparison == Comparison.Above
            ? T($"Ne monte plus depuis le {at} : {value} à ce moment-là.") : T($"Ne descend plus depuis le {at} : {value} à ce moment-là.");
    }

    public static Text Describe(Alert alert, Catalog catalog, TimeZoneInfo zone)
    {
        var rule = alert.Rule!;
        var since = LocalTimes.Say(alert.Since, zone);
        if (rule.Kind == AlertKind.Offline) return T($"Cet appareil ne donne plus de nouvelles depuis le {since}.");
        if (rule.Kind == AlertKind.Online) return T($"Cet appareil est en ligne depuis le {since}.");
        if (rule.Kind == AlertKind.Silence) return DescribeSilence(alert, since);
        if (rule.Kind == AlertKind.State) return DescribeState(alert, rule, catalog, since);
        if (rule.Kind == AlertKind.Battery) return T($"Batterie vide dans moins de {Span(rule.Minutes)}, d'après sa dernière décharge complète. Dernier niveau reçu : {Quantity(alert, catalog)(alert.Value ?? 0)}.");
        var name = Find(alert, catalog)?.Name ?? rule.Signal!;
        if (rule.Kind == AlertKind.Event) return T($"{name} : signalé le {since}.");
        var number = Quantity(alert, catalog);
        if (rule.Kind == AlertKind.Change)
            return rule.Comparison == Comparison.Above
                ? T($"{name} : monte vite, de {number(alert.Before ?? 0)} à {number(alert.Value ?? 0)} en moins de {Span(rule.Minutes)}, le {since}.")
                : T($"{name} : descend vite, de {number(alert.Before ?? 0)} à {number(alert.Value ?? 0)} en moins de {Span(rule.Minutes)}, le {since}.");
        if (WasPast(alert)) return DescribePast(alert, name, number, since, LocalTimes.Say(alert.ClosedAt!.Value, zone));
        return rule.Comparison == Comparison.Above
            ? T($"{name} : {number(alert.Value ?? 0)}, au-dessus du seuil de {number(rule.Threshold ?? 0)}, depuis le {since}.")
            : T($"{name} : {number(alert.Value ?? 0)}, au-dessous du seuil de {number(rule.Threshold ?? 0)}, depuis le {since}.");
    }

    /// <summary>« Je ne sais pas » ne se dit jamais comme « rien ne bouge ».</summary>
    private static Text DescribeSilence(Alert alert, LocalTime since)
    {
        if (alert.Unsure) return T($"Kiwibi ne peut plus surveiller : plus aucun détecteur ne répond depuis le {since}. Cela ne dit rien de la personne.");
        var said = alert.ElementName is { } name ? T($"Aucun signe depuis le {since} ({name}).") : T($"Aucun signe depuis le début de la surveillance, le {since}.");
        return alert.Count switch
        {
            0 => said,
            1 => Join(" ", said, T("Un détecteur ne répond plus : les autres continuent.")),
            var n => Join(" ", said, T($"{n} détecteurs ne répondent plus : les autres continuent.")),
        };
    }

    /// <summary>Un dépassement découvert une fois fini : une pointe d'un instant, ou des mesures arrivées après une coupure.</summary>
    private static bool WasPast(Alert alert) => alert is { Rule.Kind: AlertKind.Measure, ClosedAt: { } end, OpenedAt: { } opened } && end <= opened;

    private static Text DescribePast(Alert alert, string name, Func<double, Quantity> number, LocalTime since, LocalTime end)
    {
        var (above, peak, limit) = (alert.Rule!.Comparison == Comparison.Above, number(alert.Value ?? 0), number(alert.Rule.Threshold ?? 0));
        if (alert.ClosedAt == alert.OpenedAt)
            return above ? T($"{name} : montée un instant à {peak} le {since}, au-dessus du seuil de {limit}.")
                : T($"{name} : descendue un instant à {peak} le {since}, au-dessous du seuil de {limit}.");
        var said = above ? T($"{name} : au-dessus du seuil de {limit} du {since} au {end}, jusqu'à {peak}. Ces mesures viennent d'arriver, après une coupure.")
            : T($"{name} : au-dessous du seuil de {limit} du {since} au {end}, jusqu'à {peak}. Ces mesures viennent d'arriver, après une coupure.");
        return alert.Count > 1 ? Join(" ", said, T($"C'est arrivé {alert.Count} fois ; voici la plus longue.")) : said;
    }

    private static Signal? Find(Alert alert, Catalog catalog) => catalog.For(alert.Device!.Contract)
        .Find(alert.Rule!.Signal!, alert.Rule.Kind.IsMeasured() || alert.Rule.Kind == AlertKind.Battery ? SignalKind.Measure : SignalKind.Event);

    private static Func<double, Quantity> Quantity(Alert alert, Catalog catalog)
    {
        var signal = Find(alert, catalog);
        return value => new(value, signal?.Decimals ?? 1, signal?.Unit);
    }

    private static Text Span(int minutes) =>
        minutes < 60 ? T($"{minutes} minutes") : minutes == 60 ? T("1 heure")
        : minutes % 60 == 0 ? T($"{minutes / 60} heures") : T($"{minutes / 60} h {minutes % 60:00}");

    /// <summary>« Entrée : Ouverte depuis le … ». Un oui ou non se lit avec le nom de l'état.</summary>
    private static Text DescribeState(Alert alert, AlertRule rule, Catalog catalog, LocalTime since)
    {
        var state = Elements.FindLasting(alert.Device!.Contract?.In(catalog.Language).Kinds ?? [], rule.Signal);
        var name = alert.ElementName ?? "";
        if (state?.Kind != ParameterKind.Switch) return T($"{name} : {state?.Choices.FirstOrDefault(c => c.Code == rule.State)?.Name ?? rule.State ?? ""} depuis le {since}.");
        return rule.State == "on" ? T($"{name} : {state.Name} (oui) depuis le {since}.") : T($"{name} : {state.Name} (non) depuis le {since}.");
    }
}
