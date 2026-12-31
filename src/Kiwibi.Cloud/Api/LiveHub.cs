using Kiwibi.Application;
using Kiwibi.Application.Announcements;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Kiwibi.Cloud.Api;

/// <summary>La liaison en direct avec les pages ouvertes : un groupe par compte pour qui voit tout, un par lieu pour les autres.</summary>
[Authorize]
public sealed class LiveHub(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : Hub
{
    public const string Path = "/api/live";

    public static string Account(Guid id) => $"account-{id}";
    public static string Place(Guid id) => $"place-{id}";
    public static string Person(Guid id) => $"person-{id}";

    public override async Task OnConnectedAsync()
    {
        if (await db.FindAccountAsync(Context.User!, current, clock) != AccountAccess.Granted)
        {
            Context.Abort();
            return;
        }
        // Le groupe d'un lieu dit quand un détecteur s'active : pas pour un invité, dont la page se relit seule.
        if (current.Pass is not null)
        {
            Context.Abort();
            return;
        }
        // Si ses lieux changent, la liaison suit à son prochain renouvellement, dans les dix minutes. D'ici là, elle
        // ne reçoit que des identifiants : les données, elles, sont relues avec les droits du moment.
        // Une assistance voit tout le compte, même un lieu ajouté pendant qu'elle est ouverte.
        // Ce qui n'est qu'à la personne (ses demandes d'aide) : pas pour une assistance ni un écran mural.
        if (current.Assistance is null && current.Wall is null) await Groups.AddToGroupAsync(Context.ConnectionId, Person(current.UserId));
        if (current.Places is null || current.Assistance is not null) await Groups.AddToGroupAsync(Context.ConnectionId, Account(current.Id!.Value));
        else foreach (var place in current.Places) await Groups.AddToGroupAsync(Context.ConnectionId, Place(place));
    }
}

/// <summary>Envoie « changed », la sorte de changement et l'appareil. La page relit ce qu'elle affiche.</summary>
public sealed class LiveNotifier(IHubContext<LiveHub> hub) : IAccountNotifier
{
    public Task NotifyAsync(Guid accountId, Guid placeId, string kind, string deviceId) =>
        hub.Clients.Groups(LiveHub.Account(accountId), LiveHub.Place(placeId)).SendAsync("changed", kind, deviceId);
}

/// <summary>Envoie « mine », la sorte et l'identifiant, aux pages d'une seule personne.</summary>
public sealed class LivePerson(IHubContext<LiveHub> hub) : IPersonNotifier
{
    public Task NotifyAsync(Guid userId, string kind, string id, CancellationToken stop) =>
        hub.Clients.Group(LiveHub.Person(userId)).SendAsync("mine", kind, id, stop);
}

/// <summary>Envoie « announcement » à toutes les pages ouvertes : l'annonce à montrer, ou rien.</summary>
public sealed class LiveAnnouncements(IHubContext<LiveHub> hub) : IAnnouncementNotifier
{
    public Task ShowAsync(AnnouncementView? announcement, CancellationToken stop) =>
        hub.Clients.All.SendAsync("announcement", announcement, stop);
}
