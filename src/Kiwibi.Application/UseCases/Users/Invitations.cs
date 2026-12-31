using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Users;

/// <summary>
/// Le lien du nouvel utilisateur. Vide s'il avait déjà un accès : il garde son mot de passe. <c>Sent</c> : il l'a
/// aussi reçu par e-mail ; sinon, il faut le lui transmettre.
/// </summary>
public sealed record InvitationView(Guid UserId, string? Token, DateTimeOffset? ExpiresAt, bool Sent);

/// <summary>Crée le lien d'un utilisateur déjà enregistré, et le lui envoie si c'est possible.</summary>
public sealed class Invitations(
    KiwibiDbContext db, InvitationTickets tickets, CurrentAccount current, TimeProvider clock, AccountMails? mails = null)
{
    public async Task<InvitationView> CreateAsync(AppUser user, CancellationToken stop)
    {
        var (token, until) = (tickets.Create(user), clock.GetUtcNow() + InvitationTickets.Lifetime);
        return new InvitationView(user.Id, token, until, mails is not null && await SendAsync(mails, user, token, until, stop));
    }

    private async Task<bool> SendAsync(AccountMails mails, AppUser user, string token, DateTimeOffset until, CancellationToken stop)
    {
        var from = await db.Memberships.Where(m => m.AccountId == current.Id && m.UserId == current.UserId)
            .Select(m => new { Host = m.User!.DisplayName, Account = m.Account!.Name }).SingleAsync(stop);
        return await mails.InviteAsync(user, from.Host, from.Account, token, until, stop);
    }
}
