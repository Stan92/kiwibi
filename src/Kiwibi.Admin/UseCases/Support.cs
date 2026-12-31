using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="User">L'adresse de la personne visée, pour une action sur un utilisateur.</param>
public sealed record RequestView(
    Guid Id, DateTimeOffset At, SupportKind Kind, string? User, string? Reason, string Operator,
    DateTimeOffset? DoneAt, SupportOutcome? Outcome, string? Error);

/// <summary>
/// Une action sur un compte client, demandée à Kiwibi qui l'exécute dans les secondes qui suivent. Motif obligatoire pour
/// suspendre et pour désactiver une double authentification ; mot de passe du collaborateur redemandé pour celle-ci et
/// pour supprimer un compte, ce que seul un super administrateur peut faire.
/// </summary>
public sealed record AskSupport(Guid AccountId, SupportKind Kind, Guid? UserId, string? Reason, string? Password, Visitor Visitor);

public sealed class AskSupportHandler(
    AdminDbContext db, UserManager<Operator> operators, CurrentOperator current, Journal journal, TimeProvider clock)
    : ICommandHandler<AskSupport, RequestView>
{
    private static readonly Error ReasonNeeded = Error.Invalid(T("Indiquez le motif : il est écrit au journal et envoyé au client."));
    private static Error Conflict(Text message) => new(ErrorKind.Conflict, message);

    public async Task<Result<RequestView>> HandleAsync(AskSupport command, CancellationToken stop)
    {
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == command.AccountId, stop);
        if (account is null) return Error.NotFound;
        var reason = command.Reason?.Trim() is { Length: > 0 } text ? text : null;
        if (reason?.Length > SupportRequest.MaxReason) return Error.Invalid(T($"Le motif dépasse {SupportRequest.MaxReason} caractères."));

        if (command.Kind == SupportKind.Delete && current.Role != OperatorRole.SuperAdministrator) return Error.Forbidden;
        if (command.Kind is SupportKind.Delete or SupportKind.DisableTwoFactor)
        {
            var me = (await operators.FindByIdAsync(current.Id.ToString()))!;
            if (await Passwords.CheckAsync(operators, me, command.Password) is { } refused) return refused;
        }

        SupportMember? person = null;
        var userId = command.Kind is SupportKind.DisableTwoFactor or SupportKind.Invitation or SupportKind.PasswordLink ? command.UserId : null;
        if (userId is not null)
        {
            person = await db.Members.SingleOrDefaultAsync(m => m.AccountId == account.Id && m.UserId == userId, stop);
            if (person is null) return Error.NotFound;
        }

        var problem = command.Kind switch
        {
            SupportKind.Suspend when account.SuspendedAt is not null => Conflict(T("Ce compte est déjà suspendu.")),
            SupportKind.Suspend when reason is null => ReasonNeeded,
            SupportKind.Resume when account.SuspendedAt is null => Conflict(T("Ce compte n'est pas suspendu.")),
            SupportKind.ResetDemo when account.Kind != Kiwibi.Core.Accounts.AccountKind.Demo => Conflict(T("Ce n'est pas le compte de démonstration.")),
            SupportKind.DisableTwoFactor when !person!.TwoFactorEnabled => Conflict(T("Sa double authentification est déjà désactivée.")),
            SupportKind.DisableTwoFactor when reason is null => ReasonNeeded,
            SupportKind.Invitation when !person!.Invited => Conflict(T("Cette personne a déjà choisi son mot de passe.")),
            SupportKind.PasswordLink when person!.Invited => Conflict(T("Cette personne n'a pas encore de mot de passe : renvoyez-lui son invitation.")),
            SupportKind.AskAssistance when await db.Grants.AnyAsync(g => g.AccountId == account.Id && g.ClosedAt == null && g.EndsAt > clock.GetUtcNow(), stop)
                => Conflict(T("Ce client a déjà ouvert un accès d'assistance.")),
            _ => null,
        };
        if (problem is not null) return problem;
        if (await db.SupportRequests.AnyAsync(r => r.AccountId == account.Id && r.Kind == command.Kind && r.UserId == userId && r.DoneAt == null, stop))
            return Conflict(T("La même demande est déjà en cours."));

        var request = new SupportRequest
        {
            At = clock.GetUtcNow(), AccountId = account.Id, UserId = userId, Kind = command.Kind,
            Reason = command.Kind is SupportKind.Suspend or SupportKind.Resume or SupportKind.DisableTwoFactor or SupportKind.Delete or SupportKind.AskAssistance ? reason : null,
            OperatorId = current.Id, Operator = current.Email,
            // Ce que le client lira de lui : son prénom, jamais son adresse.
            OperatorName = command.Kind == SupportKind.AskAssistance
                ? OperatorNames.FirstName(await db.Users.Where(o => o.Id == current.Id).Select(o => o.DisplayName).SingleAsync(stop))
                : null,
        };
        db.SupportRequests.Add(request);
        journal.Note(current, ActionKinds.Support(command.Kind), command.Visitor,
            person?.Email is { } email ? $"{email} · {AccountRows.Label(account)}" : AccountRows.Label(account), request.Reason);
        await db.SaveChangesAsync(stop);
        // Kiwibi l'exécute aussitôt.
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.SupportRequests, [request.Id.ToString()], stop);
        return SupportRequests.View(request, person?.Email);
    }
}

public static class SupportRequests
{
    public static RequestView View(SupportRequest r, string? user) =>
        new(r.Id, r.At, r.Kind, user, r.Reason, r.Operator, r.DoneAt, r.Outcome, r.Error);
}

/// <summary>Les demandes faites pour un compte, les plus récentes d'abord. Lues sans rien écrire au journal.</summary>
public sealed record GetRequests(Guid AccountId, int Page);

public sealed class GetRequestsHandler(AdminDbContext db) : IQueryHandler<GetRequests, Page<RequestView>>
{
    public async Task<Page<RequestView>> HandleAsync(GetRequests query, CancellationToken stop)
    {
        var found = db.SupportRequests.Where(r => r.AccountId == query.AccountId);
        return await found.OrderByDescending(r => r.At).ThenByDescending(r => r.Id)
            .Select(r => new RequestView(r.Id, r.At, r.Kind,
                db.Members.Where(m => m.AccountId == r.AccountId && m.UserId == r.UserId).Select(m => m.Email).FirstOrDefault(),
                r.Reason, r.Operator, r.DoneAt, r.Outcome, r.Error))
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}
