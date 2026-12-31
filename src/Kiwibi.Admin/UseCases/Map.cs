using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>Un lieu sur la carte : sa position, son compte et son numéro dans ce compte, jamais son nom.</summary>
public sealed record MapPlace(Guid AccountId, string Account, bool Suspended, int Number, double Latitude, double Longitude, int Devices);

/// <summary>Le fond de carte, les lieux placés, et combien de lieux existent en tout.</summary>
public sealed record MapView(string? TileUrl, string? Attribution, MapPlace[] Places, int Total);

public sealed record GetMap(Visitor Visitor);

public sealed class GetMapHandler(AdminDbContext db, IConfiguration configuration, CurrentOperator current, Journal journal, TimeProvider clock)
    : IQueryHandler<GetMap, MapView>
{
    private static readonly TimeSpan Reopened = TimeSpan.FromMinutes(15);

    public async Task<MapView> HandleAsync(GetMap query, CancellationToken stop)
    {
        // Toute la carte d'un coup : il faut tous les points pour les regrouper. Les numéros suivent l'ordre de création
        // des lieux de chaque compte, comme dans la fiche du compte.
        var places = await db.Places.Where(p => db.Customers.Any(a => a.Id == p.AccountId)).OrderBy(p => p.AccountId).ThenBy(p => p.Id)
            .Select(p => new { p.AccountId, p.Latitude, p.Longitude, p.Devices }).ToListAsync(stop);
        var accounts = await db.Customers.ToDictionaryAsync(a => a.Id, a => new { a.Name, Suspended = a.SuspendedAt != null }, stop);
        var placed = places.GroupBy(p => p.AccountId)
            .SelectMany(g => g.Select((p, i) => (p, Number: i + 1)))
            .Where(x => x.p.Latitude is not null && x.p.Longitude is not null && accounts.ContainsKey(x.p.AccountId))
            .Select(x => new MapPlace(x.p.AccountId, accounts[x.p.AccountId].Name, accounts[x.p.AccountId].Suspended, x.Number,
                x.p.Latitude!.Value, x.p.Longitude!.Value, x.p.Devices))
            .ToArray();

        // Relue en direct, la carte n'est pas notée de nouveau : une ouverture par quart d'heure suffit au journal.
        var since = clock.GetUtcNow() - Reopened;
        if (!await db.Actions.AnyAsync(a => a.OperatorId == current.Id && a.Kind == ActionKinds.MapOpened && a.At > since, stop))
        {
            journal.Note(current, ActionKinds.MapOpened, query.Visitor);
            await db.SaveChangesAsync(stop);
        }

        return new MapView(configuration["Kiwibi:Map:TileUrl"], configuration["Kiwibi:Map:Attribution"], placed, places.Count);
    }
}
