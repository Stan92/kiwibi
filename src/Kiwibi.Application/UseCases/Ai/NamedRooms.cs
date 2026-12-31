using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Un lieu ou une pièce, tels qu'une IA les nomme.</summary>
internal static class NamedRooms
{
    /// <param name="room">Null ou vide : le lieu entier.</param>
    public static async Task<(Place? Place, Room? Room, object? Refused)> FindAsync(KiwibiDbContext db, string place, string? room, CancellationToken stop)
    {
        var found = (await db.Places.AsNoTracking().ToListAsync(stop)).FindAll(p => Same(p.Name, place));
        if (found.Count == 0) return (null, null, ProposalDrafts.Refused("Ce lieu n'existe pas, ou cette personne n'y a pas accès."));
        if (found.Count > 1) return (null, null, ProposalDrafts.Refused("Plusieurs lieux portent ce nom : vise chaque appareil par son identifiant."));
        if (string.IsNullOrWhiteSpace(room)) return (found[0], null, null);
        var id = found[0].Id;
        return (await db.Rooms.AsNoTracking().Where(r => r.PlaceId == id).ToListAsync(stop)).Find(r => Same(r.Name, room)) is { } within
            ? (found[0], within, null) : (null, null, ProposalDrafts.Refused("Cette pièce n'existe pas dans ce lieu."));
    }

    /// <summary>Les lumières d'une pièce, ou d'un lieu entier, si elles sont toutes ouvertes à l'assistant.</summary>
    public static async Task<(Place? Place, RoomTarget? Target, string? Name, int Lights, object? Refused)> LightsAsync(
        KiwibiDbContext db, Catalog catalog, string place, string? room, CancellationToken stop)
    {
        var (at, within, refused) = await FindAsync(db, place, room, stop);
        if (at is null) return (null, null, null, 0, refused);
        var target = new RoomTarget(at.Id, within?.Id);
        if (await RoomLights.RefuseAsync(db, catalog, target, stop) is { } reason) return (null, null, null, 0, ProposalDrafts.Refused(reason.ToString()));
        var lights = await RoomLights.OfTargetAsync(db, catalog, target, stop);
        // Une pièce commande toutes ses lumières : l'assistant n'en touche pas une qu'on lui a fermée.
        return lights.Exists(l => !l.Device.ForAssistant)
            ? (null, null, null, 0, ProposalDrafts.Refused("Une des lumières n'est pas ouverte à l'assistant : cela se prépare à la main, dans la page « Automatismes »."))
            : (at, target, within?.Name ?? at.Name, lights.Count, null);
    }

    internal static bool Same(string name, string asked) => string.Equals(name, asked.Trim(), StringComparison.OrdinalIgnoreCase);
}
