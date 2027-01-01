namespace Kiwibi.Core.Alerts;

/// <summary>Un appareil qui a cessé de répondre, et quand Kiwibi l'a su.</summary>
/// <param name="Through">L'appareil par lequel passent tous ses messages (son Zigbee2MQTT), s'il y en a un.</param>
public sealed record Fallen(string DeviceId, Guid PlaceId, DateTimeOffset At, string? Through = null);

/// <summary>Ce que l'on peut penser d'une coupure terminée. Gardé en base par son nom.</summary>
public enum OutageCause { Unknown, Power, Network }

/// <summary>
/// Plusieurs appareils d'un même lieu qui se taisent ensemble : une seule cause, donc un seul message. Rien ici
/// n'affirme cette cause : on dit seulement ce que les cartes laissent penser.
/// </summary>
public static class Outages
{
    /// <summary>En dessous, chaque appareil est annoncé seul, sauf si l'un a fait tomber l'autre (<see cref="Fallen.Through"/>).</summary>
    public const int MinDevices = 3;
    /// <summary>Une box coupée n'est pas vue au même instant pour toutes les cartes.</summary>
    public static readonly TimeSpan Spread = TimeSpan.FromMinutes(3);
    /// <summary>Le temps laissé aux cartes pour dire pourquoi elles ont redémarré, une fois la dernière revenue.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(40);
    /// <summary>Quand la moitié est revenue : passé ce délai, les autres sont annoncés seuls.</summary>
    public static readonly TimeSpan Lateness = TimeSpan.FromMinutes(10);

    /// <summary>Le premier moment où l'on sait si d'autres se taisent aussi.</summary>
    public static DateTimeOffset KnownAt(DateTimeOffset fallenAt) => fallenAt + Spread + TimeSpan.FromSeconds(10);

    /// <summary>Les coupures de plusieurs appareils, lieu par lieu. Chacune commence à son premier appareil muet.</summary>
    public static List<List<Fallen>> Find(IEnumerable<Fallen> fallen)
    {
        var found = new List<List<Fallen>>();
        foreach (var place in fallen.GroupBy(f => f.PlaceId))
        {
            var waiting = place.OrderBy(f => f.At).ThenBy(f => f.DeviceId, StringComparer.Ordinal).ToList();
            while (waiting.Count > 1)
            {
                var together = waiting.TakeWhile(f => f.At - waiting[0].At <= Spread).ToList();
                if (together.Count < MinDevices && !together.Exists(f => together.Exists(o => o.DeviceId == f.Through))) waiting.RemoveAt(0);
                else
                {
                    found.Add(together);
                    waiting.RemoveRange(0, together.Count);
                }
            }
        }
        return found;
    }

    /// <summary>
    /// Toutes ont redémarré parce que le courant revenait : une coupure de courant. Aucune n'a redémarré : la liaison
    /// seule. Un mélange, ou une carte qui ne sait pas le dire : on ne dit rien.
    /// </summary>
    /// <param name="restarts">Par carte revenue : la raison de son démarrage, « » si elle n'a pas redémarré, null si elle ne sait pas le dire.</param>
    public static OutageCause Cause(IReadOnlyCollection<string?> restarts) =>
        restarts.Count == 0 ? OutageCause.Unknown
        : restarts.All(r => r is "power_on" or "brownout") ? OutageCause.Power
        : restarts.All(r => r == "") ? OutageCause.Network : OutageCause.Unknown;
}
