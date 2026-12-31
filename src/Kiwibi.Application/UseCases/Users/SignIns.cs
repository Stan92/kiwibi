using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Users;

/// <param name="AvatarAt">Quand la photo de profil a été choisie ; null s'il n'y en a pas.</param>
/// <param name="Passkey">Connexion réussie avec une clé d'accès.</param>
public sealed record SignInView(
    Guid Id, DateTimeOffset At, Guid UserId, string DisplayName, string Email, DateTimeOffset? AvatarAt,
    SignInKind Kind, string? Address, string? Place, string? Browser, bool Passkey = false);

/// <summary>La mention que demande l'éditeur de la base des adresses IP. Null si aucun lieu n'est cherché.</summary>
public sealed record PlaceSource(string Text, string Url);

/// <summary>
/// Le journal des connexions, de la plus récente à la plus ancienne. Tout le compte pour le super administrateur ;
/// pour un administrateur, ceux qui partagent un de ses lieux, comme dans la liste des utilisateurs.
/// </summary>
/// <param name="Search">Une partie du nom ou de l'adresse e-mail.</param>
/// <param name="Success">Vrai : les connexions réussies ; faux : les refus ; null : tout.</param>
public sealed record ListSignIns(string? Search, bool? Success, Period Period, int Page);

/// <summary>Rend null si le rôle ne le permet pas.</summary>
public sealed class ListSignInsHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListSignIns, Page<SignInView>?>
{
    public async Task<Page<SignInView>?> HandleAsync(ListSignIns query, CancellationToken stop)
    {
        if (Filtered(db, current, query) is not { } found) return null;
        return await found.OrderByDescending(s => s.At).ThenByDescending(s => s.Id)
            .Select(s => new SignInView(
                s.Id, s.At, s.UserId, s.User!.DisplayName, s.User.Email!,
                db.Avatars.Where(a => a.UserId == s.UserId).Select(a => (DateTimeOffset?)a.At).FirstOrDefault(),
                s.Kind, s.Address, s.Place, s.Browser, s.Passkey))
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }

    /// <summary>Les connexions que la demande désigne, avec les droits de la page ; null pour un simple utilisateur.</summary>
    public static IQueryable<SignIn>? Filtered(KiwibiDbContext db, CurrentAccount current, ListSignIns query)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var members = db.Memberships.Where(m => m.AccountId == current.Id);
        if (current.Places is { } places)
            members = members.Where(m => db.PlaceAccess.Any(a => a.UserId == m.UserId && places.Contains(a.PlaceId)));

        var found = db.SignIns.AsNoTracking().Where(s => members.Any(m => m.UserId == s.UserId));
        if (Paging.Containing(query.Search) is { } text)
            found = found.Where(s => EF.Functions.ILike(s.User!.Email!, text, Paging.Escape)
                || EF.Functions.ILike(EF.Functions.Unaccent(s.User.DisplayName), EF.Functions.Unaccent(text), Paging.Escape));
        if (query.Success is { } success) found = found.Where(s => s.Kind == SignInKind.Success == success);
        if (query.Period.From is { } from) found = found.Where(s => s.At >= from);
        if (query.Period.To is { } to) found = found.Where(s => s.At < to);
        return found;
    }
}
