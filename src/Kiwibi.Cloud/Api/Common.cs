using System.Security.Claims;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Support;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Cloud.Api;

/// <summary>
/// Trouve le compte de l'utilisateur et vérifie que sa session n'a pas été révoquée : un jeton d'accès
/// encore valable ne suffit pas. Toutes les requêtes qui suivent se limitent à ce compte et aux
/// lieux de ce membre.
/// </summary>
public sealed class AccountFilter(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        switch (await db.FindAccountAsync(context.HttpContext.User, current, clock))
        {
            case AccountAccess.NoSession: return Results.Unauthorized();
            case AccountAccess.Suspended: return Results.Problem(T("Ce compte est suspendu.").ToString(), statusCode: 403);
        }
        try
        {
            if (current.Wall is not null && !WallAccess.Allows(context.HttpContext))
                return Results.Problem(T("Ce n'est pas permis depuis un écran mural.").ToString(), statusCode: 403, type: WallAccess.Refused);
            if (current.Pass is not null && !PassAccess.Allows(context.HttpContext))
                return Results.Problem(T("Ce n'est pas permis avec un accès de passage.").ToString(), statusCode: 403, type: PassAccess.Refused);
            return current.Assistance is { } assistance
                ? await AssistanceRules.ApplyAsync(context, next, assistance)
                : await next(context);
        }
        catch (ServiceUnavailableException e)
        {
            return Results.Problem(T($"{e.Reason} Réessayez dans un instant.").ToString(), statusCode: 503);
        }
    }
}

public enum AccountAccess { Granted, NoSession, Suspended }

public static class Common
{
    public static async Task<AccountAccess> FindAccountAsync(
        this KiwibiDbContext db, ClaimsPrincipal user, CurrentAccount current, TimeProvider clock)
    {
        if (!Guid.TryParse(user.FindFirstValue("sub"), out var userId)
            || !Guid.TryParse(user.FindFirstValue(SessionService.SessionClaim), out var sessionId)) return AccountAccess.NoSession;

        var now = clock.GetUtcNow();
        // Un utilisateur n'a qu'un compte pour l'instant ; le choix entre plusieurs viendra plus tard.
        var found = await db.Memberships
            .Where(m => m.UserId == userId && db.Sessions.Any(s =>
                s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now
                && (s.App == null || m.Account!.AppsAllowed)))
            .OrderBy(m => m.CreatedAt)
            .Select(m => new
            {
                m.AccountId, m.Account!.SuspendedAt, m.Account.Kind, m.Role,
                Places = db.PlaceAccess.Where(a => a.AccountId == m.AccountId && a.UserId == userId)
                    .Select(a => a.PlaceId).ToArray(),
            })
            .IgnoreQueryFilters()   // le compte courant n'est pas encore connu
            .FirstOrDefaultAsync();
        if (found is null) return await AssistedAsync(db, userId, sessionId, current, now);
        if (found.SuspendedAt is not null) return AccountAccess.Suspended;
        (current.Id, current.UserId, current.SessionId) = (found.AccountId, userId, sessionId);
        (current.Role, current.Kind) = (found.Role, found.Kind);
        current.Places = found.Role == MemberRole.SuperAdministrator ? null : found.Places;
        return AccountAccess.Granted;
    }

    /// <summary>
    /// Une session d'assistance : le compte de son accès, s'il est ouvert à cet instant. Tous les lieux ; administrateur
    /// si les modifications sont permises, simple utilisateur sinon. Ce qui lui est permis est marqué adresse par adresse.
    /// </summary>
    private static async Task<AccountAccess> AssistedAsync(
        KiwibiDbContext db, Guid userId, Guid sessionId, CurrentAccount current, DateTimeOffset now)
    {
        var found = await db.Sessions
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now && s.GrantId != null)
            .SelectMany(s => db.SupportGrants.Where(g => g.Id == s.GrantId && g.ClosedAt == null && g.EndsAt > now))
            .Select(g => new
            {
                g.Id, g.AccountId, g.Photos, g.Changes,
                Suspended = db.Accounts.Any(a => a.Id == g.AccountId && a.SuspendedAt != null),
                Name = db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).First(),
                Places = db.Places.Where(p => p.AccountId == g.AccountId).Select(p => p.Id).ToArray(),
            })
            .IgnoreQueryFilters()   // le compte courant n'est pas encore connu
            .FirstOrDefaultAsync();
        if (found is null) return await WallAsync(db, userId, sessionId, current, now);
        if (found.Suspended) return AccountAccess.Suspended;
        (current.Id, current.UserId, current.SessionId) = (found.AccountId, userId, sessionId);
        current.Role = found.Changes ? MemberRole.Administrator : MemberRole.User;
        current.Places = found.Places;
        current.Assistance = new AssistanceSession(found.Id, AssistanceNames.FirstName(found.Name), found.Photos, found.Changes);
        return AccountAccess.Granted;
    }

    /// <summary>
    /// Une session d'écran mural : simple utilisateur, limité aux lieux de l'écran que voit encore la personne qui l'a
    /// réglé, et à rien si elle n'est plus administrateur du compte. Ce qui lui est permis est marqué adresse par adresse.
    /// </summary>
    private static async Task<AccountAccess> WallAsync(
        KiwibiDbContext db, Guid userId, Guid sessionId, CurrentAccount current, DateTimeOffset now)
    {
        var found = await db.WallScreens
            .Where(w => w.UserId == userId
                && db.Sessions.Any(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now))
            .Select(w => new
            {
                w.Id, w.AccountId, w.PlaceIds, w.Commands,
                Suspended = db.Accounts.Any(a => a.Id == w.AccountId && a.SuspendedAt != null),
                Manager = db.Memberships.Where(m => m.AccountId == w.AccountId && m.UserId == w.ManagedBy).Select(m => (MemberRole?)m.Role)
                    .FirstOrDefault(),
                ManagerPlaces = db.PlaceAccess.Where(a => a.AccountId == w.AccountId && a.UserId == w.ManagedBy).Select(a => a.PlaceId).ToArray(),
            })
            .IgnoreQueryFilters()   // le compte courant n'est pas encore connu
            .FirstOrDefaultAsync();
        if (found is null) return await PassAsync(db, userId, sessionId, current, now);
        if (found.Suspended) return AccountAccess.Suspended;
        (current.Id, current.UserId, current.SessionId) = (found.AccountId, userId, sessionId);
        current.Role = MemberRole.User;
        current.Places = found.Manager switch
        {
            MemberRole.SuperAdministrator => found.PlaceIds,
            MemberRole.Administrator => [.. found.PlaceIds.Intersect(found.ManagerPlaces)],
            _ => [],
        };
        current.Wall = new WallSession(found.Id, found.Commands);
        return AccountAccess.Granted;
    }

    /// <summary>
    /// L'invité d'un accès de passage : simple utilisateur, limité au lieu de l'accès. Plus de session dès qu'il est terminé
    /// ou retiré, ou si la personne qui l'a donné ne gère plus ce lieu. Ce qui lui est permis est marqué adresse par adresse.
    /// </summary>
    private static async Task<AccountAccess> PassAsync(
        KiwibiDbContext db, Guid userId, Guid sessionId, CurrentAccount current, DateTimeOffset now)
    {
        var found = await db.Passes.AsNoTracking()
            .Where(p => p.UserId == userId
                && db.Sessions.Any(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
                && db.Memberships.Any(m => m.AccountId == p.AccountId && m.UserId == p.GivenBy && (m.Role == MemberRole.SuperAdministrator
                    || (m.Role == MemberRole.Administrator && db.PlaceAccess.Any(a => a.AccountId == p.AccountId && a.UserId == p.GivenBy && a.PlaceId == p.PlaceId)))))
            .Select(p => new { Pass = p, Suspended = db.Accounts.Any(a => a.Id == p.AccountId && a.SuspendedAt != null) })
            .IgnoreQueryFilters()   // le compte courant n'est pas encore connu
            .FirstOrDefaultAsync();
        if (found?.Pass.PhaseAt(now) is not { } phase || phase == Kiwibi.Core.Passes.PassPhase.Ended) return AccountAccess.NoSession;
        if (found.Suspended) return AccountAccess.Suspended;
        (current.Id, current.UserId, current.SessionId) = (found.Pass.AccountId, userId, sessionId);
        (current.Role, current.Places) = (MemberRole.User, [found.Pass.PlaceId]);
        current.Pass = new PassSession(found.Pass.Id, phase);
        return AccountAccess.Granted;
    }
}
