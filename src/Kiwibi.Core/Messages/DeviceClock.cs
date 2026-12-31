namespace Kiwibi.Core.Messages;

/// <summary>
/// Choisit la date d'une mesure. Une carte sans pile perd l'heure quand le courant est coupé : elle
/// annonce alors 1970, ou n'importe quoi. Dans ce cas, la date de réception est plus juste.
/// </summary>
public static class DeviceClock
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);
    private static readonly DateTimeOffset Oldest = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static bool IsPlausible(DateTimeOffset? at, DateTimeOffset receivedAt) =>
        at is { } value && value >= Oldest && value <= receivedAt + Tolerance;

    public static DateTimeOffset Resolve(DateTimeOffset? at, DateTimeOffset receivedAt) =>
        IsPlausible(at, receivedAt) ? at!.Value : receivedAt;
}
