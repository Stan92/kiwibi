namespace Kiwibi.Core.Readings;

/// <summary>Pourquoi des mesures manquent. Seulement ce que Kiwibi sait : sinon, il dit qu'il ne sait pas.</summary>
public enum GapCause
{
    Unknown,
    /// <summary>L'appareil était hors ligne.</summary>
    Offline,
    /// <summary>Plusieurs appareils du lieu se sont tus ensemble.</summary>
    Place,
    /// <summary>De même, et les cartes ont redémarré.</summary>
    Power,
    /// <summary>De même, et elles n'ont pas redémarré.</summary>
    Network,
    /// <summary>D'autres comptes se sont tus au même moment.</summary>
    Kiwibi,
    /// <summary>Il envoyait trop de messages.</summary>
    TooMany,
    /// <summary>Son boîtier a dû les jeter : la coupure a duré plus longtemps que sa mémoire.</summary>
    BoxFull,
}

/// <summary>À partir de quand un silence, entre deux mesures, est un trou.</summary>
public static class ReadingRhythm
{
    /// <summary>Avec moins d'écarts que cela, le rythme ne se devine pas : rien n'est dit.</summary>
    public const int Enough = 20;
    private static readonly TimeSpan Shortest = TimeSpan.FromMinutes(10);

    /// <param name="common">L'écart que 95 mesures sur 100 ne dépassent pas, en secondes.</param>
    /// <param name="rare">Celui que 99 sur 100 ne dépassent pas : un capteur qui n'écrit que si la valeur change se tait plus longtemps
    /// la nuit. Il ne compte que jusqu'à dix fois le premier : quelques vraies coupures ne doivent pas passer pour son rythme.</param>
    public static TimeSpan? Limit(int gaps, double common, double rare) =>
        gaps < Enough ? null : TimeSpan.FromSeconds(Math.Max(Shortest.TotalSeconds, Math.Max(3 * common, Math.Min(2 * rare, 10 * common))));
}
