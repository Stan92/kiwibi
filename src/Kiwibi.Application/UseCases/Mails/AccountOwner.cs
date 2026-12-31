using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Mails;

/// <summary>Le super administrateur d'un compte, à qui Kiwibi écrit ce qui concerne le compte entier, et son fuseau.</summary>
public sealed record AccountOwner(AppUser User, string Account, TimeZoneInfo Zone)
{
    /// <summary>Lu sans filtre : les tâches de fond écrivent pour tous les comptes.</summary>
    public static async Task<AccountOwner?> FindAsync(KiwibiDbContext db, Guid account, CancellationToken stop)
    {
        var owner = await db.Memberships.IgnoreQueryFilters()
            .Where(m => m.AccountId == account && m.Role == MemberRole.SuperAdministrator)
            .Select(m => new { m.User, m.Account!.Name }).FirstOrDefaultAsync(stop);
        if (owner?.User is null) return null;
        var zone = await db.AlertPreferences.IgnoreQueryFilters().Where(p => p.UserId == owner.User.Id)
            .Select(p => p.TimeZone).FirstOrDefaultAsync(stop);
        return new AccountOwner(owner.User, owner.Name, LocalTimes.Zone(zone ?? AlertPreference.DefaultZone));
    }
}
