using Kiwibi.Application.History;
using Kiwibi.Core.History;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Users;

/// <summary>
/// Un membre, vu par celui qui fait la demande. <c>Places</c> ne contient que les lieux qu'ils ont en commun ;
/// <c>HasOtherPlaces</c> dit seulement qu'il en existe d'autres. <c>Invited</c> : il n'a pas encore choisi son
/// mot de passe.
/// </summary>
public sealed record UserView(
    Guid Id, string DisplayName, string Email, DateTimeOffset? AvatarAt, MemberRole Role, Guid[] Places, bool HasOtherPlaces,
    bool Invited, bool CanEdit, bool CanDelete);

/// <summary>Qui peut gérer qui.</summary>
public static class UserRules
{
    internal static readonly Error ChoosePlace = Error.Invalid(T("Choisissez au moins un de vos lieux."));

    /// <summary>Seulement un rôle au-dessous du sien : personne ne modifie le super administrateur.</summary>
    public static bool CanEdit(MemberRole mine, MemberRole theirs) => mine <= MemberRole.Administrator && mine < theirs;

    /// <summary>Un administrateur ne supprime pas quelqu'un qui a aussi accès à des lieux qu'il ne gère pas.</summary>
    public static bool CanDelete(MemberRole mine, MemberRole theirs, bool hasOtherPlaces) =>
        CanEdit(mine, theirs) && !hasOtherPlaces;

    /// <summary>Un administrateur ne voit pas les membres avec qui il n'a aucun lieu en commun.</summary>
    internal static bool IsVisible(CurrentAccount current, List<PlaceAccess> access) =>
        current.Places is null || access.Any(a => current.Places.Contains(a.PlaceId));

    internal static bool HasOtherPlaces(CurrentAccount current, List<PlaceAccess> access) =>
        current.Places is not null && access.Any(a => !current.Places.Contains(a.PlaceId));

    /// <summary>Les lieux demandés, sans doublon. Null si l'un d'eux n'est pas parmi ceux que le demandeur gère.</summary>
    internal static async Task<Guid[]?> PlacesAsync(KiwibiDbContext db, Guid[]? asked, CancellationToken stop)
    {
        var ids = (asked ?? []).Distinct().ToArray();
        return await db.Places.CountAsync(p => ids.Contains(p.Id), stop) == ids.Length ? ids : null;
    }

    /// <summary>Ses lieux et ses conversations partent avec le membre, et ses sessions avec l'utilisateur : il est déconnecté aussitôt.</summary>
    internal static async Task RemoveAsync(KiwibiDbContext db, SettingTrail trail, Guid account, Guid userId, CancellationToken stop)
    {
        await trail.NoteItemsAsync(db, db.Memberships.Where(m => m.AccountId == account && m.UserId == userId), ChangeAction.Deleted, stop);
        await db.AiConversations.IgnoreQueryFilters().Where(c => c.AccountId == account && c.UserId == userId).ExecuteDeleteAsync(stop);
        await db.Memberships.Where(m => m.AccountId == account && m.UserId == userId).ExecuteDeleteAsync(stop);
        await db.Users.Where(u => u.Id == userId && !db.Memberships.Any(m => m.UserId == u.Id)).ExecuteDeleteAsync(stop);
    }

    /// <summary>
    /// Le membre et tous ses lieux. Il reste verrouillé jusqu'à la fin de la transaction : ses droits ne peuvent
    /// pas changer entre la vérification et l'écriture.
    /// </summary>
    internal static async Task<(Membership Member, List<PlaceAccess> Access)?> LockAsync(
        KiwibiDbContext db, CurrentAccount current, Guid userId, CancellationToken stop)
    {
        var found = await db.Memberships.FromSql($"""
            SELECT * FROM "Memberships" WHERE "AccountId" = {current.Id} AND "UserId" = {userId} FOR UPDATE
            """).ToListAsync(stop);
        if (found is not [var member]) return null;
        return (member, await db.PlaceAccess.Where(a => a.UserId == userId).ToListAsync(stop));
    }
}

/// <summary>Tout le compte pour le super administrateur ; pour un administrateur, ceux qui partagent un de ses lieux.</summary>
public sealed record ListUsers(string? Search, int Page);

/// <summary>Rend null si le rôle ne le permet pas.</summary>
public sealed class ListUsersHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListUsers, Page<UserView>?>
{
    public async Task<Page<UserView>?> HandleAsync(ListUsers query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var found = db.Memberships.AsNoTracking().Where(m => m.AccountId == current.Id);
        if (Paging.Containing(query.Search) is { } text)
            found = found.Where(m => EF.Functions.ILike(m.User!.Email!, text, Paging.Escape)
                || EF.Functions.ILike(EF.Functions.Unaccent(m.User.DisplayName), EF.Functions.Unaccent(text), Paging.Escape));
        var members = await found.OrderBy(m => m.User!.DisplayName).ThenBy(m => m.UserId)
            .Select(m => new
            {
                m.UserId, m.User!.DisplayName, m.User.Email, m.Role, Invited = m.User.PasswordHash == null,
                AvatarAt = db.Avatars.Where(a => a.UserId == m.UserId).Select(a => (DateTimeOffset?)a.At).FirstOrDefault(),
            })
            .ToListAsync(stop);
        var access = (await db.PlaceAccess.AsNoTracking().ToListAsync(stop)).ToLookup(a => a.UserId);

        var views = new List<UserView>();
        foreach (var m in members.OrderBy(m => m.Role))
        {
            var theirs = access[m.UserId].ToList();
            if (!UserRules.IsVisible(current, theirs)) continue;
            var others = UserRules.HasOtherPlaces(current, theirs);
            views.Add(new UserView(
                m.UserId, m.DisplayName, m.Email!, m.AvatarAt, m.Role,
                [.. theirs.Select(a => a.PlaceId).Where(p => current.Places?.Contains(p) ?? true)], others, m.Invited,
                UserRules.CanEdit(current.Role, m.Role), UserRules.CanDelete(current.Role, m.Role, others)));
        }
        return views.ToPage(query.Page);
    }
}

/// <summary>Ajoute un utilisateur à des lieux. S'il est déjà membre du compte, ces lieux s'ajoutent aux siens.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record AddUser(string? DisplayName, string? Email, MemberRole Role, Guid[]? Places);

public sealed class AddUserHandler(
    KiwibiDbContext db, UserManager<AppUser> users, Invitations invitations, CurrentAccount current, TimeProvider clock)
    : ICommandHandler<AddUser, InvitationView>
{
    public async Task<Result<InvitationView>> HandleAsync(AddUser command, CancellationToken stop)
    {
        if (!UserRules.CanEdit(current.Role, command.Role)) return Error.Forbidden;
        if (Names.Clean(command.DisplayName) is not { } name) return Names.Bad;
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;
        if (await UserRules.PlacesAsync(db, command.Places, stop) is not { Length: > 0 } places) return UserRules.ChoosePlace;

        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var now = clock.GetUtcNow();
        if (await users.FindByEmailAsync(email) is { } known)
        {
            if (await UserRules.LockAsync(db, current, known.Id, stop) is not var (member, access) || member.Role != command.Role)
                return Emails.Taken;
            db.PlaceAccess.AddRange(places.Except(access.Select(a => a.PlaceId))
                .Select(p => new PlaceAccess { UserId = known.Id, PlaceId = p }));
            await db.SaveChangesAsync(stop);
            await transaction.CommitAsync(stop);
            return new InvitationView(known.Id, null, null, false);
        }

        var user = new AppUser { DisplayName = name, UserName = email, Email = email, CreatedAt = now };
        var result = await users.CreateAsync(user);
        if (!result.Succeeded) return result.ToError();
        db.Memberships.Add(new Membership
        {
            AccountId = current.Id!.Value, UserId = user.Id, Role = command.Role, CreatedAt = now,
        });
        db.PlaceAccess.AddRange(places.Select(p => new PlaceAccess { UserId = user.Id, PlaceId = p }));
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        return await invitations.CreateAsync(user, stop);
    }
}

/// <summary>
/// Change le rôle et les lieux. Un administrateur ne touche qu'à ses propres lieux : les autres restent. En
/// retirant tous les siens, il met fin à l'accès de l'utilisateur chez lui.
/// </summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record UpdateUser(Guid Id, MemberRole Role, Guid[]? Places);

public sealed class UpdateUserHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<UpdateUser, Done>
{
    public async Task<Result<Done>> HandleAsync(UpdateUser command, CancellationToken stop)
    {
        if (await UserRules.PlacesAsync(db, command.Places, stop) is not { } places) return UserRules.ChoosePlace;

        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await UserRules.LockAsync(db, current, command.Id, stop) is not var (member, access)
            || !UserRules.IsVisible(current, access)) return Error.NotFound;
        if (!UserRules.CanEdit(current.Role, member.Role) || !UserRules.CanEdit(current.Role, command.Role))
            return Error.Forbidden;
        if (places.Length == 0 && !UserRules.HasOtherPlaces(current, access)) return UserRules.ChoosePlace;

        member.Role = command.Role;
        db.PlaceAccess.RemoveRange(access.Where(a =>
            !places.Contains(a.PlaceId) && (current.Places?.Contains(a.PlaceId) ?? true)));
        db.PlaceAccess.AddRange(places.Except(access.Select(a => a.PlaceId))
            .Select(p => new PlaceAccess { UserId = command.Id, PlaceId = p }));
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        return new Done();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteUser(Guid Id);

public sealed class DeleteUserHandler(KiwibiDbContext db, CurrentAccount current, SettingTrail trail) : ICommandHandler<DeleteUser, Done>
{
    private static readonly Error ElsewhereToo = new(ErrorKind.Conflict,
        T("Cet utilisateur a aussi accès à des lieux que vous ne gérez pas. Vous pouvez seulement lui retirer les vôtres."));

    public async Task<Result<Done>> HandleAsync(DeleteUser command, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await UserRules.LockAsync(db, current, command.Id, stop) is not var (member, access)
            || !UserRules.IsVisible(current, access)) return Error.NotFound;
        if (!UserRules.CanEdit(current.Role, member.Role)) return Error.Forbidden;
        if (!UserRules.CanDelete(current.Role, member.Role, UserRules.HasOtherPlaces(current, access))) return ElsewhereToo;

        await UserRules.RemoveAsync(db, trail, current.Id!.Value, command.Id, stop);
        await transaction.CommitAsync(stop);
        return new Done();
    }
}

/// <summary>Un nouveau lien, si le premier est perdu ou périmé.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record RenewInvitation(Guid Id);

public sealed class RenewInvitationHandler(
    KiwibiDbContext db, UserManager<AppUser> users, Invitations invitations, CurrentAccount current)
    : ICommandHandler<RenewInvitation, InvitationView>
{
    public async Task<Result<InvitationView>> HandleAsync(RenewInvitation command, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await UserRules.LockAsync(db, current, command.Id, stop) is not var (member, access)
            || !UserRules.IsVisible(current, access)) return Error.NotFound;
        if (!UserRules.CanEdit(current.Role, member.Role)) return Error.Forbidden;
        var user = (await users.FindByIdAsync(command.Id.ToString()))!;
        if (user.PasswordHash is not null) return new Error(ErrorKind.Conflict, T("Cet utilisateur a déjà choisi son mot de passe."));
        await users.UpdateSecurityStampAsync(user);   // l'ancien lien ne marche plus
        await transaction.CommitAsync(stop);
        return await invitations.CreateAsync(user, stop);
    }
}
