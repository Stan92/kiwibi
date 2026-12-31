using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Notifications;
using Kiwibi.Application.Push;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Webhooks;

/// <summary>
/// Prévient le super administrateur, et la personne qui l'a créé si elle est encore administrateur, qu'un webhook
/// s'est mis en pause : par e-mail et sur ses appareils, selon ses choix (catégorie « Intégrations »).
/// </summary>
public sealed class WebhookMails(KiwibiDbContext db, IPushSender pushes, AccountMails? mails = null)
{
    public async Task PausedAsync(Webhook hook, WebhookPause why, CancellationToken stop)
    {
        if (await AccountOwner.FindAsync(db, hook.AccountId, stop) is not { } owner) return;
        var to = new List<AppUser> { owner.User };
        if (hook.CreatedBy != owner.User.Id && await db.Memberships.IgnoreQueryFilters()
                .Where(m => m.AccountId == hook.AccountId && m.UserId == hook.CreatedBy && m.Role == MemberRole.Administrator)
                .Select(m => m.User).SingleOrDefaultAsync(stop) is { } creator)
            to.Add(creator);
        foreach (var user in to)
        {
            var choice = await db.ChoiceAsync(user.Id, Topic.Integrations, stop);
            if (mails is not null && Topics.Wants(choice, Topic.Integrations, Channel.Email))
                mails.WebhookPaused(user, owner.Account, hook.Name, why == WebhookPause.Gone);
            if (Topics.Wants(choice, Topic.Integrations, Channel.Push))
                await pushes.SendAsync(user.Id, new PushNote(T($"Webhook « {hook.Name} » en pause").In(user.Language),
                    T("Kiwibi a arrêté de l'appeler : vérifiez l'adresse et l'outil qui la reçoit.").In(user.Language),
                    "/integrations", $"webhook-{hook.Id}"), stop);
        }
    }
}
