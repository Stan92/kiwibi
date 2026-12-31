using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Une ambiance, telle qu'une IA la nomme.</summary>
internal static class NamedScenes
{
    /// <param name="place">Null ou vide : dans n'importe quel lieu.</param>
    public static async Task<(Scene? Scene, object? Refused)> FindAsync(KiwibiDbContext db, string name, string? place, CancellationToken stop)
    {
        Guid? within = null;
        if (!string.IsNullOrWhiteSpace(place))
        {
            var (at, _, refused) = await NamedRooms.FindAsync(db, place, null, stop);
            if (at is null) return (null, refused);
            within = at.Id;
        }
        var found = (await db.Scenes.AsNoTracking().Where(s => within == null || s.PlaceId == within).ToListAsync(stop)).FindAll(s => NamedRooms.Same(s.Name, name));
        if (found.Count == 0) return (null, ProposalDrafts.Refused("Cette ambiance n'existe pas, ou cette personne n'y a pas accès : lis leurs noms avec list_scenes."));
        if (found.Count > 1)
            return (null, ProposalDrafts.Refused(within is null ? "Plusieurs ambiances portent ce nom : demande dans quel lieu, puis donne place."
                : "Deux ambiances de ce lieu portent ce nom : elles se lancent à la main, sur la page « Accueil »."));
        // Une ambiance règle tous ses appareils : l'assistant n'en touche pas un qu'on lui a fermé.
        var (home, ids) = (found[0].PlaceId, found[0].Steps.Select(s => s.DeviceId).ToArray());
        return await db.Devices.AnyAsync(d => d.PlaceId == home && ids.Contains(d.Id) && !d.ForAssistant, stop)
            ? (null, ProposalDrafts.Refused("Un des appareils de cette ambiance n'est pas ouvert à l'assistant : elle se lance à la main, sur la page « Accueil », et se programme dans la page « Automatismes »."))
            : (found[0], null);
    }
}
