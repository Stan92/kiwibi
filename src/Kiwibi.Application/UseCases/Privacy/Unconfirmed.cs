using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Privacy;

/// <summary>
/// Efface chaque minute les inscriptions dont l'adresse n'a pas été confirmée dans l'heure : l'utilisateur et son
/// compte. Sans envoi d'e-mails, aucune inscription n'est à confirmer, et rien n'est effacé.
/// </summary>
public sealed class UnconfirmedSignUps(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<UnconfirmedSignUps> logger, AccountMails? mails = null)
    : PeriodicService(TimeSpan.FromMinutes(1), "Effacement des inscriptions non confirmées remis à plus tard", logger)
{
    protected override Task RunOnceAsync(CancellationToken stop) => EraseAsync(stop);

    public async Task EraseAsync(CancellationToken stop)
    {
        if (mails is null) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var limit = clock.GetUtcNow() - SignUpTickets.Lifetime;
        // Un invité qui n'a pas encore choisi son mot de passe n'est pas une inscription : il garde son invitation.
        var late = await db.Users.Where(u => !u.EmailConfirmed && u.PasswordHash != null && u.CreatedAt < limit)
            .Select(u => u.Id).ToListAsync(stop);
        if (late.Count == 0) return;
        var accounts = await db.Memberships.IgnoreQueryFilters()
            .Where(m => late.Contains(m.UserId) && m.Role == MemberRole.SuperAdministrator).Select(m => m.AccountId).ToListAsync(stop);
        await EachAccountAsync(scopes, accounts, (account, own) =>
            AccountEraser.EraseAsync(own.GetRequiredService<KiwibiDbContext>(), own.GetRequiredService<IDeviceAccess>(), account, stop));
        // Un utilisateur sans compte, s'il en reste un.
        await db.Users.Where(u => late.Contains(u.Id) && !db.Memberships.IgnoreQueryFilters().Any(m => m.UserId == u.Id)).ExecuteDeleteAsync(stop);
        logger.LogInformation("Inscriptions non confirmées effacées : {Count}", late.Count);
    }
}
