using Kiwibi.Application.History;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Privacy;

/// <summary>
/// Sans retour possible. Un utilisateur ou un administrateur ne retire que lui-même : le compte et ses données restent
/// à ceux qui les gèrent. Le super administrateur est le compte : tout part avec lui, appareils, historique, photos et
/// utilisateurs.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record DeleteMyAccount(string? Password);

public sealed class DeleteMyAccountHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, IDeviceAccess access, SettingTrail trail, AccountMails? mails = null)
    : ICommandHandler<DeleteMyAccount, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteMyAccount command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        // Le visiteur d'un espace d'essai n'a pas de mot de passe : il efface ce qui, de toute façon, va l'être.
        if (current.Kind != Kiwibi.Core.Accounts.AccountKind.Sandbox && await Passwords.CheckAsync(users, user, command.Password) is { } refused)
            return refused;

        var (account, everything) = (current.Id!.Value, current.Role == MemberRole.SuperAdministrator);
        var name = await db.Accounts.Where(a => a.Id == account).Select(a => a.Name).SingleAsync(stop);
        if (everything) await AccountEraser.EraseAsync(db, access, account, stop);
        else
        {
            await using var transaction = await db.Database.BeginTransactionAsync(stop);
            await UserRules.RemoveAsync(db, trail, account, user.Id, stop);
            await transaction.CommitAsync(stop);
        }
        mails?.AccountDeleted(user, name, everything);
        return new Done();
    }
}

/// <summary>Efface un compte entier : ses appareils, leur historique, ses lieux, ses utilisateurs qui n'ont que lui.</summary>
internal static class AccountEraser
{
    /// <summary>La base ne laisse effacer que le compte courant : <paramref name="db"/> doit être le sien.</summary>
    public static async Task EraseAsync(KiwibiDbContext db, IDeviceAccess access, Guid account, CancellationToken stop)
    {
        // La corbeille part aussi.
        db.ShowTrash = true;
        // Les cartes d'abord : si Mosquitto ne répond pas, rien n'est encore effacé et on peut recommencer.
        foreach (var device in await db.Devices.Select(d => d.Id).ToListAsync(stop)) await access.RevokeAsync(device, stop);

        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var kind = await db.Accounts.Where(a => a.Id == account).Select(a => a.Kind).SingleOrDefaultAsync(stop);
        var members = await db.Memberships.Where(m => m.AccountId == account).Select(m => m.UserId).ToListAsync(stop);
        // Les utilisateurs des écrans muraux et des accès de passage ne sont membres de rien : ils partent avec le compte.
        var walls = await db.WallScreens.Select(w => w.UserId).Concat(db.Passes.Select(p => p.UserId)).ToListAsync(stop);
        // Avant les appareils : la base refuse d'effacer un appareil qu'une règle d'alerte vise encore.
        await db.AlertRules.ExecuteDeleteAsync(stop);
        // Avant les lieux : la base refuse d'effacer un lieu qui contient encore un appareil.
        await db.Devices.ExecuteDeleteAsync(stop);
        await db.Accounts.Where(a => a.Id == account).ExecuteDeleteAsync(stop);   // emporte lieux, règles et accès
        await db.Users.Where(u => members.Contains(u.Id) && !db.Memberships.Any(m => m.UserId == u.Id)).ExecuteDeleteAsync(stop);
        await db.Users.Where(u => walls.Contains(u.Id)).ExecuteDeleteAsync(stop);
        await SupportSignal.NotifyAsync(db.Database, [account.ToString()], stop);
        // Le bac à sable arrête alors les cartes de l'espace et oublie son visiteur.
        if (kind == Kiwibi.Core.Accounts.AccountKind.Sandbox)
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Sandbox, [account.ToString()], stop);
        await DatabaseSignals.SendAsync(db.Database, Kiwibi.Core.Sensors.SensorChannels.Access, [""], stop);
        await transaction.CommitAsync(stop);
    }
}
