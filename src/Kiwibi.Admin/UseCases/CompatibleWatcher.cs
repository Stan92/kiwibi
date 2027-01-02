using System.Text.Json;
using Kiwibi.Admin.Compatibility;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Compatibility;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Compatibility;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>
/// Cherche une fois par mois une nouvelle liste d'appareils Zigbee, et la range « à relire » : jamais mise en service
/// toute seule. Une recherche manquée (serveur arrêté, registre muet) est refaite dès que possible.
/// </summary>
public sealed class CompatibleWatcher(
    IServiceScopeFactory scopes, IZigbeeLibrary library, IConfiguration configuration, TimeProvider clock, ILogger<CompatibleWatcher> logger)
    : Kiwibi.Application.Infrastructure.PeriodicService(TimeSpan.FromHours(1), "Liste des appareils compatibles non cherchée", logger)
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromDays(1);
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["Kiwibi:Admin:TimeZone"] is { Length: > 0 } zone ? zone : "Europe/Paris");
    private volatile bool _asked, _busy;

    public bool Enabled => library.Enabled;
    /// <summary>Une recherche est en cours, ou va commencer.</summary>
    public bool Busy => _busy || _asked;

    /// <summary>Cherche tout de suite, sans faire attendre la page.</summary>
    public void Ask()
    {
        _asked = true;
        Wake();
    }

    /// <summary>Le premier du mois qui suit la dernière recherche ; le lendemain si elle a échoué faute de réponse.</summary>
    public DateTimeOffset? NextAt(CompatibleCheck? last)
    {
        if (!Enabled || last is null) return null;
        if (last.Outcome == CheckOutcome.Unreachable) return last.At + RetryAfter;
        var day = TimeZoneInfo.ConvertTime(last.At, _zone);
        var first = new DateTime(day.Year, day.Month, 1).AddMonths(1);
        return new DateTimeOffset(first, _zone.GetUtcOffset(first));
    }

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        if (!Enabled) return;
        try
        {
            if (!_asked)
            {
                await using var scope = scopes.CreateAsyncScope();
                var last = await scope.ServiceProvider.GetRequiredService<AdminDbContext>().CompatibleChecks.AsNoTracking().SingleOrDefaultAsync(stop);
                if (NextAt(last) > clock.GetUtcNow()) return;
            }
            await CheckAsync(stop);
        }
        finally { _asked = false; }
    }

    /// <summary>Cherche, compare avec la liste en service, et range la nouvelle « à relire » si elle change quelque chose.</summary>
    public async Task CheckAsync(CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        _busy = true;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var check = await db.CompatibleChecks.SingleOrDefaultAsync(stop);
            if (check is null) db.CompatibleChecks.Add(check = new CompatibleCheck());
            (check.Outcome, check.Version, check.Gone, check.Known, check.Detail) = (CheckOutcome.Fine, null, 0, 0, null);
            try
            {
                check.Version = await library.LatestAsync(stop);
                await LookAsync(db, scope.ServiceProvider.GetRequiredService<Journal>(), check, stop);
            }
            catch (Exception e) when (Reason(e, stop) is { } outcome)
            {
                (check.Outcome, check.Detail) = (outcome, Short(e.Message));
                logger.LogWarning("Liste des appareils compatibles : {Outcome}, {Reason}", outcome, e.Message);
            }
            check.At = clock.GetUtcNow();
            await db.SaveChangesAsync(stop);
        }
        finally
        {
            _busy = false;
            _one.Release();
        }
    }

    private async Task LookAsync(AdminDbContext db, Journal journal, CompatibleCheck check, CancellationToken stop)
    {
        var version = check.Version!;
        var service = await CompatibleShelf.InServiceAsync(db, stop);
        var ready = await db.CompatibleReleases.SingleOrDefaultAsync(r => r.State == ReleaseState.Ready, stop);
        if (!CompatibleFile.IsNewer(version, service.Version) || version == check.IgnoredVersion || version == ready?.Version) return;

        var lines = await library.ReadAsync(version, stop);
        var proposal = ZigbeeUpdate.Compare(service.Lines, lines);
        if (proposal.Refused is { } refused)
        {
            (check.Outcome, check.Gone, check.Known, check.Detail) =
                (refused.Detail is null ? CheckOutcome.Shrunk : CheckOutcome.Unreadable, refused.Gone, refused.Known, refused.Detail is { } detail ? Short(detail) : null);
            return;
        }
        if (proposal.Changes.Count == 0) return;
        // Une seule à relire : la plus récente.
        if (ready is not null)
        {
            db.CompatibleReleases.Remove(ready);
            await db.SaveChangesAsync(stop);
        }
        db.CompatibleReleases.Add(new CompatibleRelease
        {
            Id = Guid.CreateVersion7(), Version = version, Content = CompatibleFile.Pack(lines), Count = lines.Length, State = ReleaseState.Ready, FoundAt = clock.GetUtcNow(),
        });
        journal.Note(null, Journal.Server, ActionKinds.CompatibleFound, target: version, detail: CompatibleShelf.Describe(proposal.Changes));
    }

    private static CheckOutcome? Reason(Exception e, CancellationToken stop) => e switch
    {
        UnreadableLibraryException or InvalidDataException => CheckOutcome.Unreadable,
        HttpRequestException or JsonException or IOException or KeyNotFoundException => CheckOutcome.Unreachable,
        OperationCanceledException when !stop.IsCancellationRequested => CheckOutcome.Unreachable,
        _ => null,
    };

    private static string Short(string text) => text[..Math.Min(text.Length, 300)];
}
