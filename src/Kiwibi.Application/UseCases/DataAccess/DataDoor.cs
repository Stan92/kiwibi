using System.Net.Http.Headers;
using System.Text;
using System.Threading.RateLimiting;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.DataAccess;

/// <summary>Ce qu'un tableur lit en ce moment : avec quelle clé, et comment elle veut ses dates et ses noms.</summary>
public sealed class DataSession
{
    public Guid Key { get; set; }
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;
    public string Language { get; set; } = Core.Languages.Language.French;
}

/// <summary>Les limites de l'accès en lecture, en mémoire, par serveur.</summary>
public sealed class DataGate(IConfiguration configuration) : IDisposable
{
    private const int MaxFailures = 20;
    /// <summary>Un tableur lance volontiers plusieurs lectures ensemble : les suivantes attendent leur tour.</summary>
    private const int MaxWaiting = 10;
    private readonly int _perMinute = configuration.GetValue("Kiwibi:Data:ReadingsPerMinute", 30);
    private readonly PartitionedRateLimiter<string> _failures = PerMinute<string>(MaxFailures);
    private readonly PartitionedRateLimiter<Guid> _one = PartitionedRateLimiter.Create<Guid, Guid>(key => RateLimitPartition.GetConcurrencyLimiter(key,
        _ => new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = MaxWaiting, QueueProcessingOrder = QueueProcessingOrder.OldestFirst }));
    private PartitionedRateLimiter<Guid>? _readings;

    private static PartitionedRateLimiter<T> PerMinute<T>(int most) where T : notnull =>
        PartitionedRateLimiter.Create<T, T>(one => RateLimitPartition.GetSlidingWindowLimiter(one, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = most, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6,
        }));

    /// <summary>Faux : trop de mauvaises clés depuis cette connexion. La base n'est même pas lue.</summary>
    public bool MayTry(string source)
    {
        using var lease = _failures.AttemptAcquire(source, 0);
        return lease.IsAcquired;
    }

    public void Fail(string source) => _failures.AttemptAcquire(source).Dispose();

    /// <summary>La place de cette lecture, à rendre à la fin ; null s'il y en a trop.</summary>
    public async Task<RateLimitLease?> EnterAsync(Guid key, CancellationToken stop)
    {
        _readings ??= PerMinute<Guid>(_perMinute);
        using (var reading = _readings.AttemptAcquire(key))
            if (!reading.IsAcquired) return null;
        var place = await _one.AcquireAsync(key, 1, stop);
        if (place.IsAcquired) return place;
        place.Dispose();
        return null;
    }

    public void Dispose()
    {
        _failures.Dispose();
        _one.Dispose();
        _readings?.Dispose();
    }
}

/// <summary>
/// Reconnaît la clé d'un tableur et ouvre ses lieux, et rien d'autre : jamais plus que ce que voit encore la personne qui
/// l'a créée, et plus rien si elle ne gère plus ce compte.
/// </summary>
public sealed class DataDoor(KiwibiDbContext db, CurrentAccount current, DataSession session, TimeProvider clock)
{
    private static readonly Error Unknown = new(ErrorKind.Unauthorized, T("Clé inconnue ou retirée. Créez un accès en lecture dans Kiwibi, page « Intégrations »."));

    /// <summary>La clé, envoyée par un programme (« Bearer ») ou à la place du mot de passe (« Basic »), comme le font les tableurs.</summary>
    public static string? KeyOf(string? authorization)
    {
        if (!AuthenticationHeaderValue.TryParse(authorization, out var header) || header.Parameter is not { Length: > 0 } sent) return null;
        if (header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) return sent;
        if (!header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)) return null;
        var bytes = new byte[sent.Length];
        return Convert.TryFromBase64String(sent, bytes, out var length) && Encoding.UTF8.GetString(bytes, 0, length).Split(':', 2) is [_, { Length: > 0 } password]
            ? password : null;
    }

    public async Task<Result<Done>> OpenAsync(string? key, CancellationToken stop)
    {
        if (key is not { Length: > 0 and <= DataKeyScope.MaxLength }) return Unknown;
        var (hash, now) = (DataKeyScope.Hash(key), clock.GetUtcNow());
        var found = await db.DataKeys.AsNoTracking().Where(k => k.Hash == hash)
            .Select(k => new
            {
                k.Id, k.AccountId, k.PlaceIds, k.TimeZone, k.Language, k.CreatedBy, k.EndsAt,
                Suspended = db.Accounts.Any(a => a.Id == k.AccountId && a.SuspendedAt != null),
                Role = db.Memberships.Where(m => m.AccountId == k.AccountId && m.UserId == k.CreatedBy).Select(m => (MemberRole?)m.Role).FirstOrDefault(),
                Mine = db.PlaceAccess.Where(a => a.AccountId == k.AccountId && a.UserId == k.CreatedBy).Select(a => a.PlaceId).ToArray(),
            })
            .IgnoreQueryFilters()   // le compte n'est pas encore connu
            .FirstOrDefaultAsync(stop);
        if (found is null) return Unknown;
        if (found.EndsAt <= now) return new Error(ErrorKind.Forbidden, T("Cet accès en lecture est terminé. Créez-en un autre dans Kiwibi."));
        if (found.Suspended) return new Error(ErrorKind.Forbidden, T("Ce compte est suspendu."));
        if (found.Role is null or MemberRole.User)
            return new Error(ErrorKind.Forbidden, T("La personne qui a créé cet accès ne gère plus ce compte. Créez-en un autre dans Kiwibi."));

        (current.Id, current.UserId, current.Role) = (found.AccountId, found.CreatedBy, MemberRole.User);
        // Vide veut dire « tout le compte » pour un super administrateur seulement ; une liste vide de lieux ne montre rien.
        current.Places = found.Role == MemberRole.SuperAdministrator ? found.PlaceIds is { Length: > 0 } chosen ? chosen : null
            : found.PlaceIds.Length == 0 ? found.Mine : [.. found.PlaceIds.Intersect(found.Mine)];
        (session.Key, session.Zone, session.Language) = (found.Id, TimeZoneInfo.FindSystemTimeZoneById(found.TimeZone), found.Language);
        // À la minute près : inutile d'écrire à chaque lecture.
        var recent = now.AddMinutes(-1);
        await db.DataKeys.Where(k => k.Id == found.Id && (k.LastReadAt == null || k.LastReadAt < recent))
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastReadAt, now), stop);
        return new Done();
    }
}
