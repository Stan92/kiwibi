using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Push;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Push;

/// <summary>Ce qui s'affiche sur le téléphone. <paramref name="Tag"/> : deux notifications de même repère se remplacent.</summary>
public sealed record PushNote(string Title, string Body, string Url, string Tag);

/// <summary>Envoie une notification aux navigateurs d'une personne qui en ont demandé.</summary>
public interface IPushSender
{
    /// <summary>La clé que le navigateur doit présenter pour s'abonner.</summary>
    Task<string> PublicKeyAsync(CancellationToken stop);

    /// <summary>Le nombre de navigateurs joints, parmi ceux encore connectés. Un navigateur qui s'est désabonné est oublié.</summary>
    Task<int> SendAsync(Guid userId, PushNote note, CancellationToken stop);
}

public sealed record PushKeyView(string PublicKey);

public sealed record GetPushKey;

public sealed class GetPushKeyHandler(IPushSender sender) : IQueryHandler<GetPushKey, PushKeyView>
{
    public async Task<PushKeyView> HandleAsync(GetPushKey query, CancellationToken stop) => new(await sender.PublicKeyAsync(stop));
}

/// <summary>Ce navigateur veut les notifications de la personne connectée. Redemandé, cela ne change rien.</summary>
[AllowedFor(MemberRole.User)]
[NotInSandbox]
public sealed record SubscribeToPush(string? Endpoint, string? P256dh, string? Auth);

public sealed class SubscribeToPushHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
    : ICommandHandler<SubscribeToPush, Done>
{
    private const int MaxKey = 200;

    public async Task<Result<Done>> HandleAsync(SubscribeToPush command, CancellationToken stop)
    {
        if (!PushEndpoints.IsAllowed(command.Endpoint) || command.P256dh is not { Length: > 0 and <= MaxKey } key
            || command.Auth is not { Length: > 0 and <= MaxKey } auth)
            return Error.Invalid(T("Ce navigateur ne peut pas recevoir les notifications de Kiwibi."));

        try { await SaveAsync(command.Endpoint!, key, auth, stop); }
        catch (DbUpdateException)
        {
            // La même demande est arrivée deux fois au même instant : la ligne existe maintenant, on la met à jour.
            db.ChangeTracker.Clear();
            await SaveAsync(command.Endpoint!, key, auth, stop);
        }
        return new Done();
    }

    private async Task SaveAsync(string endpoint, string key, string auth, CancellationToken stop)
    {
        var mine = await db.PushSubscriptions.SingleOrDefaultAsync(s => s.Endpoint == endpoint, stop);
        if (mine is null) db.PushSubscriptions.Add(mine = new PushSubscription { Endpoint = endpoint, CreatedAt = clock.GetUtcNow() });
        // Le navigateur appartient à celui qui s'y est connecté en dernier.
        (mine.UserId, mine.SessionId, mine.P256dh, mine.Auth) = (current.UserId, current.SessionId, key, auth);
        await db.SaveChangesAsync(stop);
    }
}

[AllowedFor(MemberRole.User)]
public sealed record UnsubscribeFromPush(string? Endpoint);

public sealed class UnsubscribeFromPushHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<UnsubscribeFromPush, Done>
{
    public async Task<Result<Done>> HandleAsync(UnsubscribeFromPush command, CancellationToken stop)
    {
        await db.PushSubscriptions.Where(s => s.UserId == current.UserId && s.Endpoint == command.Endpoint).ExecuteDeleteAsync(stop);
        return new Done();
    }
}

/// <summary>Une notification d'essai, pour voir qu'elle arrive.</summary>
[AllowedFor(MemberRole.User)]
public sealed record TestPush;

public sealed class TestPushHandler(IPushSender sender, CurrentAccount current) : ICommandHandler<TestPush, Done>
{
    public async Task<Result<Done>> HandleAsync(TestPush command, CancellationToken stop) =>
        await sender.SendAsync(current.UserId, new PushNote(
            "Kiwibi", T("Les notifications arrivent bien sur cet appareil.").ToString(), "/account", "essai"), stop) > 0
            ? new Done()
            : new Error(ErrorKind.Conflict, T("La notification n'a pu être remise à aucun de vos appareils. Activez-les de nouveau sur celui-ci."));
}
