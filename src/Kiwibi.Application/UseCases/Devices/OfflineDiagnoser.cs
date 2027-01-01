using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Diagnosis;
using Kiwibi.Core.Fleet;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Devices;

/// <summary>Pourquoi une carte n'est pas en ligne, et quoi faire : l'encadré de sa fiche, la ligne de la liste, Kiwa.</summary>
/// <param name="Steps">Les conseils, dans l'ordre. Ceux qui demandent une nouvelle clé ne sont donnés qu'aux administrateurs.</param>
/// <param name="CardError">La dernière erreur de connexion annoncée par la carte, en quelques mots.</param>
public sealed record OfflineView(
    OfflineCause Cause, Text Name, Text Explanation, Text[] Others, Text[] Steps,
    DateTimeOffset? LastSeenAt, int Refused, DateTimeOffset? LastRefusedAt, int? Wifi, double? Battery,
    Text? CardError = null, int? CardErrorCount = null, DateTimeOffset? CardErrorAt = null)
{
    public static OfflineView Of(OfflineFact fact, FleetThresholds limits, DateTimeOffset now, bool manager)
    {
        var found = Offline.Diagnose(fact.ToFacts(), limits, now);
        return new OfflineView(
            found.Cause, Offline.Name(found.Cause), Offline.Explain(found.Cause), [.. found.Others.Select(Offline.Name)],
            [.. found.Steps.Where(s => manager || !s.ForManagers).Select(s => s.Text)],
            fact.LastSeenAt, fact.Refused, fact.LastRefusedAt, fact.Wifi, fact.Battery,
            fact.LastErrorCode is { } code && CardErrors.Causes.TryGetValue(code, out var seen) ? Offline.Name(seen) : null,
            fact.LastErrorCount, fact.LastErrorAt);
    }
}

/// <summary>Le diagnostic des cartes hors ligne du compte courant, en une requête pour toute une page.</summary>
public sealed class OfflineDiagnoser(KiwibiDbContext db, FleetCache fleet, CurrentAccount current, TimeProvider clock)
{
    /// <summary>Le diagnostic de chacune de ces cartes qui n'est pas en ligne ; celles en ligne n'en ont pas.</summary>
    public async Task<Dictionary<string, OfflineView>> ForAsync(IReadOnlyCollection<string> ids, CancellationToken stop)
    {
        if (ids.Count == 0) return [];
        // La vue ignore les comptes : seulement des appareils que la personne voit. Un capteur du commerce n'a ni clé refusée,
        // ni état à lire : sa fiche dit seulement depuis quand il se tait.
        var visible = db.Devices.Where(d => ids.Contains(d.Id) && !d.Online && !d.Bought).Select(d => d.Id);
        var facts = await db.OfflineFacts.AsNoTracking().Where(f => visible.Contains(f.Id)).ToListAsync(stop);
        if (facts.Count == 0) return [];
        var limits = await fleet.GetAsync(stop);
        var now = clock.GetUtcNow();
        var manager = current.Role <= MemberRole.Administrator;
        return facts.ToDictionary(f => f.Id, f => OfflineView.Of(f, limits, now, manager));
    }
}
