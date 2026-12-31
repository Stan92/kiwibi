using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application;

/// <summary>Une personne au nom de qui Kiwibi travaille sans qu'elle soit connectée, avec ses droits du moment.</summary>
internal sealed record ActingMember(Guid Account, Guid User, string Name, MemberRole Role, Guid[] Places, bool Suspended)
{
    public void Enter(CurrentAccount current)
    {
        (current.Id, current.UserId, current.Role) = (Account, User, Role);
        current.Places = Role == MemberRole.SuperAdministrator ? null : Places;
    }
}

internal static class Members
{
    /// <summary>Null si elle n'est dans aucun compte.</summary>
    internal static Task<ActingMember?> FindMemberAsync(this KiwibiDbContext db, Guid user, CancellationToken stop) =>
        db.Memberships.Where(m => m.UserId == user).OrderBy(m => m.CreatedAt)
            .Select(m => new ActingMember(m.AccountId, m.UserId, m.User!.DisplayName, m.Role,
                db.PlaceAccess.Where(a => a.AccountId == m.AccountId && a.UserId == user).Select(a => a.PlaceId).ToArray(), m.Account!.SuspendedAt != null))
            .IgnoreQueryFilters()   // aucun compte n'est encore choisi
            .FirstOrDefaultAsync(stop);

    /// <summary>Les personnes qui peuvent régler ce qui touche à un lieu.</summary>
    internal static Task<List<Guid>> PlaceManagersAsync(this KiwibiDbContext db, Guid account, Guid place, CancellationToken stop) =>
        db.Memberships.Where(m => m.AccountId == account && (m.Role == MemberRole.SuperAdministrator
                || (m.Role == MemberRole.Administrator && db.PlaceAccess.Any(a => a.UserId == m.UserId && a.PlaceId == place))))
            .Select(m => m.UserId).ToListAsync(stop);

    /// <summary>Les personnes qui voient un lieu, quel que soit leur rôle.</summary>
    internal static Task<List<Guid>> PlaceReadersAsync(this KiwibiDbContext db, Guid account, Guid place, CancellationToken stop) =>
        db.Memberships.Where(m => m.AccountId == account && (m.Role == MemberRole.SuperAdministrator
                || db.PlaceAccess.Any(a => a.UserId == m.UserId && a.PlaceId == place)))
            .OrderBy(m => m.CreatedAt).Select(m => m.UserId).ToListAsync(stop);
}
