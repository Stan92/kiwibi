using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Support;

/// <summary>
/// Un collaborateur arrive de l'administration avec un ticket : il reçoit une session d'assistance sur le compte de
/// l'accès, si celui-ci est encore ouvert. Le ticket ne sert qu'une fois.
/// </summary>
[Anonymous]
public sealed record EnterAssistance(string? Code);

public sealed class EnterAssistanceHandler(
    KiwibiDbContext db, UserManager<AppUser> users, SessionService sessions, CurrentAccount current, TimeProvider clock,
    AssistanceMails notices)
    : ICommandHandler<EnterAssistance, SignInOutcome>
{
    private static readonly Error Refused = new(ErrorKind.Unauthorized, T("Ce lien d'assistance n'est plus valable : demandez-en un nouveau depuis l'administration."));

    public async Task<Result<SignInOutcome>> HandleAsync(EnterAssistance command, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(command.Code)) return Refused;
        var (hash, now) = (SessionService.Hash(command.Code), clock.GetUtcNow());
        var ticket = await db.SupportTickets.SingleOrDefaultAsync(t => t.Hash == hash, stop);
        if (ticket is null || ticket.UsedAt is not null || ticket.ExpiresAt <= now) return Refused;
        var grant = await db.SupportGrants.IgnoreQueryFilters().SingleAsync(g => g.Id == ticket.GrantId, stop);
        if (!grant.IsOpenAt(now)) return Refused;
        ticket.UsedAt = now;

        // La base n'écrit que pour le compte courant : celui de l'accès.
        current.Id = grant.AccountId;
        var user = await HelperAsync(ticket, now, stop);
        var tokens = await sessions.OpenForAssistanceAsync(user.Id, grant, stop);
        AssistanceLog.Add(db, grant, SupportGrantEventKind.SessionOpened, ticket.Operator, null, now);
        var first = grant.FirstSessionAt is null;
        grant.FirstSessionAt ??= now;
        await db.SaveChangesAsync(stop);
        if (first) await notices.SessionAsync(grant, ticket.Operator, stop);
        return new SignInOutcome(tokens, null);
    }

    /// <summary>
    /// « Assistance Kiwibi · Camille » : un par collaborateur, membre d'aucun compte, sans mot de passe. Son nom est
    /// écrit dans la langue du super administrateur du compte visité (« Kiwibi support · Camille »).
    /// </summary>
    private async Task<AppUser> HelperAsync(SupportTicket ticket, DateTimeOffset now, CancellationToken stop)
    {
        var language = await db.Memberships.Where(m => m.AccountId == current.Id && m.Role == MemberRole.SuperAdministrator)
            .Select(m => m.User!.Language).FirstOrDefaultAsync(stop);
        var name = AssistanceNames.Of(ticket.Operator, language);
        if (await db.Users.SingleOrDefaultAsync(u => u.OperatorId == ticket.OperatorId, stop) is { } known)
        {
            known.DisplayName = name;
            return known;
        }
        var user = new AppUser
        {
            // Identity veut une adresse unique : « .invalid » est réservé, rien n'y part jamais.
            UserName = $"assistance-{ticket.OperatorId:N}", Email = $"assistance-{ticket.OperatorId:N}@kiwibi.invalid",
            DisplayName = name, OperatorId = ticket.OperatorId,
            CreatedAt = now, EmailConfirmed = false, LockoutEnabled = true,
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
        return user;
    }
}

public static class AssistanceNames
{
    /// <summary>Le nom affiché comme auteur, partout dans Kiwibi, dans la langue donnée : il tient dans la colonne du nom.</summary>
    public static string Of(string firstName, string? language)
    {
        var name = Prefix.In(Language.Known(language) ?? Language.French) + firstName.Trim();
        return name.Length <= 100 ? name : name[..100];
    }

    /// <summary>« Camille », de « Assistance Kiwibi · Camille » ou de « Kiwibi support · Camille ».</summary>
    public static string FirstName(string displayName) =>
        Language.All.Select(l => Prefix.In(l)).FirstOrDefault(p => displayName.StartsWith(p, StringComparison.Ordinal)) is { } prefix
            ? displayName[prefix.Length..] : displayName;

    private static readonly Text Prefix = T($"Assistance Kiwibi · {""}");
}
