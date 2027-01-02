using System.Collections.Concurrent;

namespace Kiwibi.Intake;

/// <summary>Compte par minute et par clé, en mémoire. Les minutes passées sont oubliées.</summary>
public sealed class PerMinute(int max, TimeProvider clock)
{
    private const int CleanEvery = 1_000;
    private readonly ConcurrentDictionary<string, (long Minute, int Count)> _counts = new();
    private int _calls;

    private long Now => clock.GetUtcNow().ToUnixTimeSeconds() / 60;

    public bool IsOver(string key) => _counts.TryGetValue(key, out var seen) && seen.Minute == Now && seen.Count >= max;

    /// <summary>Faux si la limite est dépassée.</summary>
    public bool Add(string key)
    {
        var now = Now;
        if (Interlocked.Increment(ref _calls) % CleanEvery == 0)
            foreach (var old in _counts.Where(c => c.Value.Minute != now)) _counts.TryRemove(old);
        return _counts.AddOrUpdate(key, _ => (now, 1), (_, seen) => seen.Minute == now ? (now, seen.Count + 1) : (now, 1)).Count <= max;
    }

    /// <summary>Le temps d'ici la minute suivante.</summary>
    public TimeSpan UntilNext => TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(clock.GetUtcNow().Ticks % TimeSpan.TicksPerMinute);
}

/// <summary>Ce que compte la porte, pour ses deux entrées ensemble : passer par l'une ne redonne pas de place dans l'autre.</summary>
public sealed class DoorLimits(DoorSettings settings, TimeProvider clock)
{
    private readonly PerMinute _sensors = new(settings.MessagesPerMinute, clock);
    private readonly PerMinute _many = new(settings.HomeMessagesPerMinute, clock);

    /// <summary>Par nom et par adresse IP.</summary>
    public PerMinute Refusals { get; } = new(settings.RefusalsPerMinute, clock);
    public PerMinute Batches { get; } = new(settings.BatchesPerMinute, clock);
    public PerMinute Rate(SensorAccess access) => access.Home || access.Relay ? _many : _sensors;
}
