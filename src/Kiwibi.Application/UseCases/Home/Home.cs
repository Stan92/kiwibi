using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Home;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Home;

internal static class PersonalHomes
{
    /// <summary>L'accueil que la personne s'est composé ; null : celui d'origine. En assistance, toujours celui d'origine.</summary>
    public static async Task<HomeLayout?> HomeAsync(this KiwibiDbContext db, CurrentAccount current, CancellationToken stop) =>
        current.Assistance is not null ? null
            : await db.PersonalHomes.Where(h => h.UserId == current.UserId).Select(h => h.Layout).SingleOrDefaultAsync(stop);
}

/// <summary>Compose son accueil : il suit la personne, du téléphone à l'ordinateur.</summary>
[AllowedFor(MemberRole.User)]
public sealed record SaveHome(List<HomeWidget>? Widgets, List<HomeGroup>? Follows);

public sealed class SaveHomeHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<SaveHome, Done>
{
    public async Task<Result<Done>> HandleAsync(SaveHome command, CancellationToken stop)
    {
        var (layout, problem) = HomeLayouts.Check(command.Widgets, command.Follows);
        if (layout is null)
            return Error.Invalid(problem == "too-many" ? T($"Un accueil a {HomeLayouts.Max} widgets au plus.") : T("Un widget est incomplet : choisissez ce qu'il montre."));
        if (await db.PersonalHomes.SingleOrDefaultAsync(h => h.UserId == current.UserId, stop) is { } home) home.Layout = layout;
        else db.PersonalHomes.Add(new PersonalHome { UserId = current.UserId, Layout = layout });
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>« Revenir à l'accueil d'origine ».</summary>
[AllowedFor(MemberRole.User)]
public sealed record ResetHome;

public sealed class ResetHomeHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<ResetHome, Done>
{
    public async Task<Result<Done>> HandleAsync(ResetHome command, CancellationToken stop)
    {
        await db.PersonalHomes.Where(h => h.UserId == current.UserId).ExecuteDeleteAsync(stop);
        return new Done();
    }
}

/// <summary>« Mettre sur mon accueil », proposé à qui a choisi ses favoris un par un.</summary>
[AllowedFor(MemberRole.User)]
public sealed record ShowFavorite(Guid Id);

public sealed class ShowFavoriteHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<ShowFavorite, Done>
{
    public async Task<Result<Done>> HandleAsync(ShowFavorite command, CancellationToken stop)
    {
        if (!await db.Favorites.AnyAsync(f => f.Id == command.Id && f.UserId == current.UserId, stop)) return Error.NotFound;
        // L'accueil d'origine montre déjà tous les favoris.
        if (await db.PersonalHomes.SingleOrDefaultAsync(h => h.UserId == current.UserId, stop) is not { } home) return new Done();
        var (layout, _) = HomeLayouts.Check([.. home.Layout.Widgets, new HomeWidget(HomeKind.Favorite, Id: command.Id)], home.Layout.Follows);
        if (layout is null) return new Error(ErrorKind.Conflict, T($"Un accueil a {HomeLayouts.Max} widgets au plus."));
        home.Layout = layout;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
