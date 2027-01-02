using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Notifications;

/// <summary>Le seul endroit où un envoi facultatif demande si la personne en veut.</summary>
public static class NotificationChoices
{
    /// <summary>Son choix pour cette catégorie, ou le défaut s'il n'en a pas fait.</summary>
    public static async Task<TopicChoice> ChoiceAsync(this KiwibiDbContext db, Guid user, Topic topic, CancellationToken stop) =>
        await db.NotificationChoices.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.UserId == user && c.Topic == topic)
            .Select(c => new TopicChoice(c.Email, c.Push)).SingleOrDefaultAsync(stop)
        ?? Topics.Default(topic);

    public static async Task<bool> WantsAsync(this KiwibiDbContext db, Guid user, Topic topic, Channel channel, CancellationToken stop) =>
        Topics.Wants(await db.ChoiceAsync(user, topic, stop), topic, channel);

    /// <summary>
    /// Peut-on la prévenir de cette catégorie, d'une façon ou d'une autre ? Par e-mail si elle le veut, ou sur un
    /// appareil si elle le veut et en a abonné un.
    /// </summary>
    public static async Task<bool> ReachableAsync(this KiwibiDbContext db, Guid user, Topic topic, CancellationToken stop)
    {
        var choice = await db.ChoiceAsync(user, topic, stop);
        return Topics.Wants(choice, topic, Channel.Email)
               || Topics.Wants(choice, topic, Channel.Push) && await db.PushSubscriptions.AnyAsync(s => s.UserId == user, stop);
    }

    /// <summary>Enregistre son choix. Revenir au défaut efface la ligne : rien n'est gardé sans raison.</summary>
    public static async Task SetChoiceAsync(this KiwibiDbContext db, Guid user, Topic topic, TopicChoice choice, CancellationToken stop)
    {
        var mine = await db.NotificationChoices.SingleOrDefaultAsync(c => c.UserId == user && c.Topic == topic, stop);
        if (choice == Topics.Default(topic))
        {
            if (mine is not null) db.NotificationChoices.Remove(mine);
            return;
        }
        if (mine is null) db.NotificationChoices.Add(mine = new NotificationChoice { UserId = user, Topic = topic });
        (mine.Email, mine.Push) = (choice.Email, choice.Push);
    }
}

/// <param name="Topic">Le code de la catégorie : « alerts »…</param>
/// <param name="OffersPush">Faux : cette catégorie ne part jamais sur un appareil (la corbeille).</param>
public sealed record NotificationChoiceView(string Topic, bool Email, bool Push, bool OffersPush);

/// <param name="Devices">Le nombre de ses appareils abonnés aux notifications : sans eux, « Téléphone » ne sert à rien.</param>
public sealed record NotificationChoicesView(IReadOnlyList<NotificationChoiceView> Topics, int Devices);

public sealed record GetNotificationChoices;

public sealed class GetNotificationChoicesHandler(KiwibiDbContext db, CurrentAccount current)
    : IQueryHandler<GetNotificationChoices, NotificationChoicesView>
{
    public async Task<NotificationChoicesView> HandleAsync(GetNotificationChoices query, CancellationToken stop)
    {
        var views = new List<NotificationChoiceView>();
        foreach (var topic in Topics.All)
        {
            var choice = await db.ChoiceAsync(current.UserId, topic, stop);
            views.Add(new NotificationChoiceView(Topics.Code(topic), Topics.Wants(choice, topic, Channel.Email),
                Topics.Wants(choice, topic, Channel.Push), Topics.Offers(topic, Channel.Push)));
        }
        return new NotificationChoicesView(views, await db.PushSubscriptions.CountAsync(s => s.UserId == current.UserId, stop));
    }
}

[AllowedFor(MemberRole.User)]
public sealed record SetNotificationChoice(string Topic, bool Email, bool Push);

public sealed class SetNotificationChoiceHandler(KiwibiDbContext db, CurrentAccount current)
    : ICommandHandler<SetNotificationChoice, Done>
{
    public async Task<Result<Done>> HandleAsync(SetNotificationChoice command, CancellationToken stop)
    {
        if (Topics.Parse(command.Topic) is not { } topic) return Error.Invalid(T("Cette catégorie n'existe pas."));
        // Un canal que la catégorie n'offre pas reste fermé, quoi que demande l'écran.
        await db.SetChoiceAsync(current.UserId, topic, new TopicChoice(command.Email, command.Push && Topics.Offers(topic, Channel.Push)), stop);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Ce que le lien a coupé : le code d'une catégorie, « bulletin » ou « readings ».</summary>
public sealed record UnsubscribedView(string List);

/// <summary>
/// Le lien « Ne plus recevoir ces e-mails », ou le désabonnement en un clic d'une messagerie : sans connexion, le jeton
/// suffit. Il coupe l'e-mail de cette liste, et rien d'autre.
/// </summary>
[Anonymous]
public sealed record Unsubscribe(string? Token);

/// <summary>« Annuler » sur la page du lien : l'e-mail de cette catégorie revient. Le bulletin et les mesures, eux, se règlent dans « Mon compte ».</summary>
[Anonymous]
public sealed record Resubscribe(string? Token);

public sealed class UnsubscribeHandler(KiwibiDbContext db, UnsubscribeTokens tokens)
    : ICommandHandler<Unsubscribe, UnsubscribedView>, ICommandHandler<Resubscribe, UnsubscribedView>
{
    internal static readonly Error Wrong = Error.Invalid(T("Ce lien n'est pas valable. Choisissez ce que vous recevez dans « Mon compte »."));

    public Task<Result<UnsubscribedView>> HandleAsync(Unsubscribe command, CancellationToken stop) => SetAsync(command.Token, false, stop);

    public Task<Result<UnsubscribedView>> HandleAsync(Resubscribe command, CancellationToken stop) => SetAsync(command.Token, true, stop);

    private async Task<Result<UnsubscribedView>> SetAsync(string? token, bool email, CancellationToken stop)
    {
        if (tokens.Read(token) is not var (user, list)) return Wrong;
        if (!await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == user, stop)) return Wrong;
        if (list == UnsubscribeTokens.Bulletin)
        {
            if (email) return Wrong;
            await db.BulletinPreferences.IgnoreQueryFilters().Where(p => p.UserId == user).ExecuteDeleteAsync(stop);
            return new UnsubscribedView(list);
        }
        if (list == UnsubscribeTokens.Readings)
        {
            if (email) return Wrong;
            await db.ReadingMails.IgnoreQueryFilters().Where(m => m.UserId == user).ExecuteDeleteAsync(stop);
            return new UnsubscribedView(list);
        }
        var topic = Topics.Parse(list)!.Value;
        var choice = await db.ChoiceAsync(user, topic, stop);
        await db.SetChoiceAsync(user, topic, choice with { Email = email }, stop);
        await db.SaveChangesAsync(stop);
        return new UnsubscribedView(list);
    }
}
