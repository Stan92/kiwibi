using Kiwibi.Application.Infrastructure;

namespace Kiwibi.Application.Demo;

/// <summary>
/// Crée le compte de démonstration au démarrage s'il manque, puis le remet à zéro chaque nuit à l'heure réglée (heure
/// de Paris). Un redémarrage ne déclenche pas de remise : la prochaine est calculée à partir de l'instant présent.
/// </summary>
public sealed class DemoKeeper(DemoAccount demo, DemoSettings settings, TimeProvider clock, ILogger<DemoKeeper> logger)
    : PeriodicService(TimeSpan.FromMinutes(5), "Compte de démonstration pas remis à zéro", logger)
{
    private static readonly TimeZoneInfo Paris =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Paris", out var zone) ? zone : TimeZoneInfo.Utc;

    private Guid? _account;
    private DateTimeOffset _next;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _account = await demo.EnsureAsync(stoppingToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Compte de démonstration pas encore prêt : {Reason}", e.Message);
        }
        _next = NextReset(clock.GetUtcNow(), settings.ResetAt);
        await base.ExecuteAsync(stoppingToken);
    }

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        _account ??= await demo.EnsureAsync(stop);
        var now = clock.GetUtcNow();
        if (_account is not { } account || now < _next) return;
        _next = NextReset(now, settings.ResetAt);
        await demo.ResetAsync(account, stop);
    }

    /// <summary>La prochaine fois où il sera <paramref name="at"/> à Paris, strictement après <paramref name="now"/>.</summary>
    public static DateTimeOffset NextReset(DateTimeOffset now, TimeOnly at)
    {
        var local = TimeZoneInfo.ConvertTime(now, Paris);
        for (var day = DateOnly.FromDateTime(local.DateTime); ; day = day.AddDays(1))
        {
            var wall = day.ToDateTime(at);
            if (Paris.IsInvalidTime(wall)) wall = wall.AddHours(1);   // heure sautée au printemps
            var instant = new DateTimeOffset(wall, Paris.GetUtcOffset(wall));
            if (instant > now) return instant;
        }
    }
}
