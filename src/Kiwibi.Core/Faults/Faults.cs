using Kiwibi.Core.Diagnosis;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;

namespace Kiwibi.Core.Faults;

/// <summary>Ce qui ne marche pas sur un matériel. Une température trop haute n'en est pas une : c'est une alerte. Gardé en base par son nom.</summary>
public enum FaultKind
{
    /// <summary>Il ne répond plus.</summary>
    Offline,
    /// <summary>Il répond, mais des mesures manquent.</summary>
    Missing,
    /// <summary>Il envoie trop de messages : une partie est écartée.</summary>
    Chatty,
    /// <summary>La carte a redémarré sans qu'on le lui demande.</summary>
    Restart,
    /// <summary>Une commande refusée, ou restée sans réponse.</summary>
    Command,
    /// <summary>Sa batterie est presque vide.</summary>
    Battery,
}

/// <summary>Pourquoi, quand Kiwibi le sait. Les premières portent le nom de leur <see cref="OfflineCause"/>. Gardé en base par son nom.</summary>
public enum FaultCause
{
    Unknown,
    KeyRefused, NotBackAfterRestart, BatteryEmpty, PowerDrop, WeakWifi,
    WifiNotFound, WifiPassword, NoAddress, ServerNotFound, SecureLinkRefused, ServerUnreachable,
    /// <summary>Plusieurs appareils du lieu, et les cartes ont redémarré : le courant.</summary>
    PowerCut,
    /// <summary>De même, sans redémarrer : Internet, ou la box.</summary>
    NetworkCut,
    /// <summary>D'autres comptes se sont tus au même moment.</summary>
    Kiwibi,
    /// <summary>Le boîtier qui lit cette machine ne répond plus.</summary>
    Box,
    Crash, Watchdog, Brownout,
    Refused, NoAnswer,
    TooMany,
}

public static class FaultRules
{
    /// <summary>Au-delà, un redémarrage demandé aurait dû être fini.</summary>
    public static readonly TimeSpan RestartTime = Offline.RestartTime;
    /// <summary>« 4e fois en 7 jours ».</summary>
    public static readonly TimeSpan Again = TimeSpan.FromDays(7);
    /// <summary>Une batterie doit remonter d'autant au-dessus du seuil pour ne plus être « presque vide » : elle hésite autour.</summary>
    public const double BatteryMargin = 5;

    /// <summary>Null : ce n'est pas une panne (carte éteinte depuis Kiwibi, jamais branchée, ou déliée).</summary>
    public static FaultCause? Of(OfflineCause cause) => cause switch
    {
        OfflineCause.NotLinked or OfflineCause.NeverConnected or OfflineCause.TurnedOff => null,
        _ => Enum.Parse<FaultCause>(cause.ToString()),
    };

    /// <summary>La raison d'un démarrage que personne n'a voulu, telle que la carte la donne.</summary>
    public static FaultCause OfRestart(string? reason) => reason switch
    {
        "crash" => FaultCause.Crash, "watchdog" => FaultCause.Watchdog, "brownout" => FaultCause.Brownout, _ => FaultCause.Unknown,
    };

    public static Text Name(FaultCause cause) => cause switch
    {
        FaultCause.Unknown => T("Cause inconnue"),
        FaultCause.PowerCut => T("Sans doute une coupure de courant"),
        FaultCause.NetworkCut => T("Sans doute une coupure d'Internet"),
        FaultCause.Kiwibi => T("La panne venait peut-être de Kiwibi"),
        FaultCause.Box => T("Son boîtier ne répond plus"),
        FaultCause.Crash => T("Le programme de la carte a planté"),
        FaultCause.Watchdog => T("Le programme de la carte s'est bloqué"),
        FaultCause.Brownout => T("Alimentation trop faible"),
        FaultCause.Refused => T("Refusée par l'appareil"),
        FaultCause.NoAnswer => T("Aucune réponse de l'appareil"),
        FaultCause.TooMany => T("L'appareil envoyait trop de messages"),
        _ => Offline.Name(Enum.Parse<OfflineCause>(cause.ToString())),
    };

    /// <summary>Quoi faire pour une panne qui dure. Celle d'un appareil muet a son propre diagnostic (<see cref="Offline"/>).</summary>
    public static Text? Advice(FaultKind kind, FaultCause cause) => (kind, cause) switch
    {
        (FaultKind.Battery, _) => T("Rechargez ou changez la batterie."),
        (FaultKind.Missing, _) => T("Vérifiez que le capteur est bien branché, puis redémarrez l'appareil."),
        (FaultKind.Chatty, _) => T("Espacez ses envois dans ses propres réglages."),
        (FaultKind.Offline, FaultCause.Box) => T("Vérifiez que le boîtier est allumé et relié à Internet."),
        (FaultKind.Offline, _) => T("Vérifiez qu'il est allumé, et à portée."),
        _ => null,
    };

    /// <summary>Les trous de plusieurs mesures d'un même appareil n'en font qu'un quand ils se touchent.</summary>
    public static List<(DateTimeOffset Since, DateTimeOffset Until)> Merge(IEnumerable<(DateTimeOffset Since, DateTimeOffset Until)> holes)
    {
        var merged = new List<(DateTimeOffset Since, DateTimeOffset Until)>();
        foreach (var hole in holes.OrderBy(h => h.Since))
            if (merged.Count > 0 && hole.Since <= merged[^1].Until) merged[^1] = (merged[^1].Since, hole.Until > merged[^1].Until ? hole.Until : merged[^1].Until);
            else merged.Add(hole);
        return merged;
    }

    /// <summary>Un trou déjà expliqué n'est pas une panne de plus : l'appareil était hors ligne, ou son lieu coupé.</summary>
    public static bool IsOwnFault(GapCause cause) => cause is GapCause.Unknown or GapCause.TooMany;
}
