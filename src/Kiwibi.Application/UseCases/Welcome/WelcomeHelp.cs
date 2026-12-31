using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Welcome;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Welcome;

/// <summary>
/// Chaque heure, envoie l'e-mail d'aide au super administrateur de chaque compte dont aucune carte n'a été vue après le
/// délai réglé dans l'administration. Une seule fois par compte ; un compte suspendu n'en reçoit pas. Sans envoi
/// d'e-mails, rien n'est marqué : l'e-mail partira quand ils seront réglés.
/// </summary>
public sealed class WelcomeHelp(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WelcomeHelp> logger, AccountMails? mails = null)
    : PeriodicService(TimeSpan.FromHours(1), "Aide au premier branchement remise à plus tard", logger)
{
    protected override Task RunOnceAsync(CancellationToken stop) => SendAsync(stop);

    public async Task SendAsync(CancellationToken stop)
    {
        if (mails is null) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var days = await db.WelcomeSettings.AsNoTracking().Select(w => w.HelpAfterDays).SingleAsync(stop);
        var now = clock.GetUtcNow();
        var limit = now - TimeSpan.FromDays(days);
        // Une carte déjà vue, même mise à la corbeille depuis, veut dire que le premier branchement est fait.
        var accounts = await db.Accounts
            .Where(a => a.WelcomeHelpSentAt == null && a.SuspendedAt == null && a.Kind == Kiwibi.Core.Accounts.AccountKind.Customer && a.CreatedAt <= limit
                        && !db.Devices.IgnoreQueryFilters().Any(d => d.AccountId == a.Id && d.FirstSeenAt != null))
            .Select(a => new
            {
                a.Id,
                Place = db.Places.IgnoreQueryFilters().Any(p => p.AccountId == a.Id && p.DeletedAt == null),
                Device = db.Devices.IgnoreQueryFilters().Any(d => d.AccountId == a.Id && d.DeletedAt == null),
            })
            .ToListAsync(stop);
        foreach (var account in accounts)
        {
            if (await AccountOwner.FindAsync(db, account.Id, stop) is { } owner)
                mails.WelcomeHelp(owner.User, owner.Account, WelcomeRules.StepOf(account.Place, account.Device));
            await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.WelcomeHelpSentAt, now), stop);
        }
        if (accounts.Count > 0) logger.LogInformation("Aide au premier branchement envoyée : {Count} compte(s)", accounts.Count);
    }
}
