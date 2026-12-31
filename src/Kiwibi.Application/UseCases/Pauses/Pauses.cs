using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Pauses;

/// <summary>Un lieu dont les automatismes sont en pause.</summary>
/// <param name="By">Qui l'a demandé ; null si cette personne n'existe plus.</param>
public sealed record PauseView(Guid PlaceId, string PlaceName, DateTimeOffset Until, string? By);

/// <summary>Les lieux en pause, parmi ceux que la personne voit.</summary>
public sealed record ListPauses;

public sealed class ListPausesHandler(KiwibiDbContext db, TimeProvider clock) : IQueryHandler<ListPauses, List<PauseView>>
{
    public Task<List<PauseView>> HandleAsync(ListPauses query, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        return db.Places.Where(p => p.PausedUntil > now).OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new PauseView(p.Id, p.Name, p.PausedUntil!.Value,
                db.Users.Where(u => u.Id == p.PausedBy).Select(u => u.DisplayName).FirstOrDefault())).ToListAsync(stop);
    }
}

/// <summary>
/// Met en pause les scénarios et les commandes programmées, ou les reprend. Les alertes continuent, et ce qui a déjà
/// commencé se termine : une vanne ouverte sera refermée.
/// </summary>
/// <param name="PlaceId">Null : tous les lieux de la personne.</param>
/// <param name="Until">Toujours une fin, pour qu'une pause ne s'oublie pas. Null : reprendre maintenant.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record PauseAutomations(Guid? PlaceId, DateTimeOffset? Until);

public sealed class PauseAutomationsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock, IAccountNotifier notifier)
    : ICommandHandler<PauseAutomations, Done>
{
    private const int MaxDays = 30;

    public async Task<Result<Done>> HandleAsync(PauseAutomations command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        // Un jour de plus : le dernier jour choisi compte en entier.
        if (command.Until is { } until && (until <= now || until > now.AddDays(MaxDays + 1)))
            return Error.Invalid(T($"Une pause se termine dans {MaxDays} jours au plus."));
        var places = await db.Places.Where(p => command.PlaceId == null || p.Id == command.PlaceId).ToListAsync(stop);
        if (places.Count == 0) return Error.NotFound;
        foreach (var place in places)
            (place.PausedUntil, place.PausedBy) = (command.Until?.ToUniversalTime(), command.Until is null ? null : current.UserId);
        await db.SaveChangesAsync(stop);
        foreach (var place in places) await notifier.NotifyAsync(place.AccountId, place.Id, "pause", "");
        return new Done();
    }
}
