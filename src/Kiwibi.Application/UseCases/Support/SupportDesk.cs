using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Privacy;
using Kiwibi.Application.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Support;

/// <summary>
/// Exécute les demandes de l'administration, dans leur ordre d'arrivée, et note le résultat. Une demande refusée ou
/// en échec n'est pas refaite : le collaborateur la renouvelle s'il le faut. Appelé sur un signal de l'administration
/// (<see cref="SupportRequestListener"/>), et au démarrage pour celles qui attendaient.
/// </summary>
public sealed class SupportDesk(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SupportDesk> logger)
{
    private sealed record Outcome(SupportOutcome Kind, string? Error = null);

    private static readonly Outcome Done = new(SupportOutcome.Done);
    private static Outcome Refused(string why) => new(SupportOutcome.Refused, why);
    private const string NoMail = "Cette installation de Kiwibi n'envoie pas d'e-mails.";

    private readonly SemaphoreSlim _running = new(1, 1);

    public async Task RunAsync(CancellationToken stop)
    {
        // Un seul tour à la fois : une demande n'est jamais exécutée deux fois.
        await _running.WaitAsync(stop);
        try { await RunPendingAsync(stop); }
        finally { _running.Release(); }
    }

    /// <summary>Tant qu'il en reste : une demande arrivée pendant un tour est vue au suivant.</summary>

    private async Task RunPendingAsync(CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        List<SupportRequest> pending;
        while ((pending = await db.SupportRequests.Where(r => r.DoneAt == null).OrderBy(r => r.At).Take(20).ToListAsync(stop)).Count > 0)
        {
            foreach (var request in pending)
            {
                Outcome outcome;
                try { outcome = await HandleAsync(request, stop); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning("Demande {Kind} de l'administration en échec : {Reason}", request.Kind, e.Message);
                    outcome = new Outcome(SupportOutcome.Failed, "Kiwibi n'a pas pu le faire. Réessayez dans un moment.");
                }
                (request.DoneAt, request.Outcome, request.Error) = (clock.GetUtcNow(), outcome.Kind, outcome.Error);
                await db.SaveChangesAsync(stop);
                logger.LogInformation("Demande {Kind} de l'administration : {Outcome}", request.Kind, outcome.Kind);
            }
        }
    }

    /// <summary>Dans le compte visé : la base refuse d'écrire pour un autre que le compte courant.</summary>
    private async Task<Outcome> HandleAsync(SupportRequest request, CancellationToken stop)
    {
        await using var own = scopes.CreateAsyncScope();
        var services = own.ServiceProvider;
        var db = services.GetRequiredService<KiwibiDbContext>();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == request.AccountId, stop);
        if (account is null) return Refused("Ce compte n'existe plus.");
        var owners = await db.Memberships.Where(m => m.AccountId == account.Id && m.Role == MemberRole.SuperAdministrator)
            .Select(m => m.User!).ToListAsync(stop);

        var current = services.GetRequiredService<CurrentAccount>();
        (current.Id, current.Role, current.Places) = (account.Id, MemberRole.SuperAdministrator, null);
        // L'invitation est envoyée au nom du super administrateur du compte.
        if (owners.FirstOrDefault() is { } owner) current.UserId = owner.Id;
        var mails = services.GetService<AccountMails>();

        switch (request.Kind)
        {
            case SupportKind.Suspend:
                if (account.SuspendedAt is not null) return Refused("Ce compte est déjà suspendu.");
                await SetDevicesAsync(db, services, false, stop);
                account.SuspendedAt = clock.GetUtcNow();
                // Coupées par Mosquitto, les cartes ne peuvent pas annoncer elles-mêmes leur départ.
                foreach (var device in await db.Devices.Where(d => d.Online).ToListAsync(stop))
                {
                    device.Online = false;
                    db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = account.SuspendedAt.Value, Type = EventType.Offline });
                }
                await db.SaveChangesAsync(stop);
                await DatabaseSignals.SendAsync(db.Database, Kiwibi.Core.Sensors.SensorChannels.Access, [""], stop);
                foreach (var person in owners) mails?.AccountSuspended(person, account.Name, request.Reason ?? "");
                return Done;

            case SupportKind.Resume:
                if (account.SuspendedAt is null) return Refused("Ce compte n'est pas suspendu.");
                await SetDevicesAsync(db, services, true, stop);
                account.SuspendedAt = null;
                await db.SaveChangesAsync(stop);
                foreach (var person in owners) mails?.AccountResumed(person, account.Name);
                return Done;

            case SupportKind.AskAssistance:
                if (mails is null) return Refused(NoMail);
                // La trace d'abord : le client voit la demande même si l'e-mail tarde.
                db.SupportGrantEvents.Add(new SupportGrantEvent
                {
                    At = clock.GetUtcNow(), AccountId = account.Id, Kind = SupportGrantEventKind.Asked,
                    By = request.OperatorName, Subject = request.Reason?[..Math.Min(request.Reason.Length, SupportGrantEvent.MaxSubject)],
                });
                await db.SaveChangesAsync(stop);
                await services.GetRequiredService<AssistanceMails>().AskedAsync(account.Id, request.OperatorName ?? "", request.Reason, stop);
                return Done;

            case SupportKind.HelpReply or SupportKind.HelpClose:
                return await services.GetRequiredService<Help.HelpAnswers>().HandleAsync(request, stop) is { } refused
                    ? Refused(refused) : Done;

            case SupportKind.ResetDemo:
                if (account.Kind != Kiwibi.Core.Accounts.AccountKind.Demo) return Refused("Ce n'est pas le compte de démonstration.");
                if (services.GetService<Demo.DemoAccount>() is not { } demo) return Refused("Le compte de démonstration n'est pas réglé sur ce serveur.");
                await demo.ResetAsync(account.Id, stop);
                return Done;

            case SupportKind.Delete:
                await AccountEraser.EraseAsync(db, services.GetRequiredService<IDeviceAccess>(), account.Id, stop);
                foreach (var person in owners) mails?.AccountDeleted(person, account.Name, everything: true);
                return Done;
        }

        var users = services.GetRequiredService<UserManager<AppUser>>();
        var user = request.UserId is { } id && await db.Memberships.AnyAsync(m => m.AccountId == account.Id && m.UserId == id, stop)
            ? await users.FindByIdAsync(id.ToString())
            : null;
        if (user is null) return Refused("Cette personne n'est plus dans ce compte.");

        switch (request.Kind)
        {
            case SupportKind.DisableTwoFactor:
                if (!user.TwoFactorEnabled) return Refused("Sa double authentification est déjà désactivée.");
                await users.SetTwoFactorEnabledAsync(user, false);
                await users.ResetAuthenticatorKeyAsync(user);
                mails?.TwoFactorDisabledBySupport(user, request.Reason ?? "");
                return Done;

            case SupportKind.Invitation:
                if (mails is null) return Refused(NoMail);
                if (user.PasswordHash is not null) return Refused("Cette personne a déjà choisi son mot de passe.");
                await users.UpdateSecurityStampAsync(user);   // l'ancien lien ne marche plus
                return (await services.GetRequiredService<Invitations>().CreateAsync(user, stop)).Sent
                    ? Done : new Outcome(SupportOutcome.Failed, "L'e-mail n'est pas parti. Réessayez dans un moment.");

            case SupportKind.PasswordLink:
                if (mails is null) return Refused(NoMail);
                if (user.PasswordHash is null) return Refused("Cette personne n'a pas encore choisi de mot de passe : renvoyez-lui son invitation.");
                mails.ResetPassword(user, services.GetRequiredService<PasswordTickets>().Create(user));
                return Done;
        }
        return Refused("Demande inconnue.");
    }

    /// <summary>Les cartes du compte : bloquées sans perdre leur clé, puis rétablies telles quelles.</summary>
    private static async Task SetDevicesAsync(KiwibiDbContext db, IServiceProvider services, bool enabled, CancellationToken stop)
    {
        var access = services.GetRequiredService<IDeviceAccess>();
        foreach (var device in await db.Devices.Where(d => d.ProtectedSecret != null).Select(d => d.Id).ToListAsync(stop))
            await access.SetEnabledAsync(device, enabled, stop);
    }
}

/// <summary>Exécute une demande dès que l'administration l'a enregistrée.</summary>
public sealed class SupportRequestListener(DatabaseConnection connection, SupportDesk desk, ILogger<SupportRequestListener> logger)
    : DatabaseListener(connection, DatabaseSignals.SupportRequests, logger)
{
    protected override Task OnSignalAsync(string payload, CancellationToken stop) => desk.RunAsync(stop);

    /// <summary>Celles arrivées pendant un arrêt ou une coupure.</summary>
    protected override Task CatchUpAsync(CancellationToken stop) => desk.RunAsync(stop);
}
