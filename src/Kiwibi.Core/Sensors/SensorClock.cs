namespace Kiwibi.Core.Sensors;

/// <summary>L'heure que donne un message pour sa mesure. Un capteur a pu la garder pendant une coupure, ou mal régler son horloge.</summary>
public static class SensorClock
{
    public static readonly TimeSpan MaxLate = TimeSpan.FromDays(30);
    public static readonly TimeSpan MaxAhead = TimeSpan.FromMinutes(5);

    /// <summary>Null si elle n'est pas croyable. Jamais après la réception : une horloge un peu en avance cacherait les mesures suivantes.</summary>
    public static DateTimeOffset? Check(DateTimeOffset? given, DateTimeOffset received) =>
        given is not { } at || at < received - MaxLate || at > received + MaxAhead ? null : at > received ? received : at;
}
