using System.Security.Cryptography;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Kiwibi.Admin.UseCases;

public sealed record GrantView(DateTimeOffset OpenedAt, DateTimeOffset EndsAt, string? Reason, bool Photos, bool Changes);

public sealed record GrantEventView(DateTimeOffset At, SupportGrantEventKind Kind, string? By, string? Subject);

/// <param name="Open">L'accès ouvert par le client, s'il y en a un.</param>
/// <param name="CanEnter">L'administration connaît l'adresse de Kiwibi : un collaborateur peut y entrer.</param>
public sealed record AssistanceState(GrantView? Open, bool CanEnter);

/// <summary>Le prénom que le client lit : le premier mot du nom du collaborateur.</summary>
public static class OperatorNames
{
    public static string FirstName(string displayName) =>
        displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? displayName;
}

/// <summary>L'accès d'assistance d'un compte, tel que le client l'a ouvert. Lu sans rien écrire au journal.</summary>
public sealed record GetAssistance(Guid AccountId);

public sealed class GetAssistanceHandler(AdminDbContext db, AssistanceSite site, TimeProvider clock) : IQueryHandler<GetAssistance, AssistanceState>
{
    public async Task<AssistanceState> HandleAsync(GetAssistance query, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var open = await db.Grants.Where(g => g.AccountId == query.AccountId && g.ClosedAt == null && g.EndsAt > now)
            .Select(g => new GrantView(g.OpenedAt, g.EndsAt, g.Reason, g.Photos, g.Changes)).FirstOrDefaultAsync(stop);
        return new(open, site.Address is not null);
    }
}

/// <summary>Ce qui s'est passé pendant les accès d'un compte, les plus récents d'abord : la même liste que le client.</summary>
public sealed record GetAssistanceEvents(Guid AccountId, int Page);

public sealed class GetAssistanceEventsHandler(AdminDbContext db) : IQueryHandler<GetAssistanceEvents, Page<GrantEventView>>
{
    public async Task<Page<GrantEventView>> HandleAsync(GetAssistanceEvents query, CancellationToken stop)
    {
        var found = db.GrantEvents.Where(e => e.AccountId == query.AccountId);
        return await found.OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new GrantEventView(e.At, e.Kind, e.By, e.Subject))
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}

/// <summary>L'adresse publique de Kiwibi, où le collaborateur entre. Null : pas réglée, personne n'y entre.</summary>
public sealed class AssistanceSite(string? address)
{
    public string? Address { get; } = address is { Length: > 0 } ? address.TrimEnd('/') : null;
}

/// <summary>L'adresse à ouvrir dans un nouvel onglet : elle porte un code à usage unique, valable deux minutes.</summary>
public sealed record AssistanceLink(string Url);

/// <summary>
/// Entrer dans Kiwibi avec l'accès d'assistance d'un client : un ticket que Kiwibi échange contre une session. La base
/// le refuse si l'accès n'est pas ouvert.
/// </summary>
public sealed record EnterAssistance(Guid AccountId, Visitor Visitor);

public sealed class EnterAssistanceHandler(
    AdminDbContext db, CurrentOperator current, Journal journal, AssistanceSite site, TimeProvider clock)
    : ICommandHandler<EnterAssistance, AssistanceLink>
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private static readonly Error Closed = new(ErrorKind.Conflict, T("Ce client n'a pas ouvert d'accès d'assistance, ou il est fermé."));

    public async Task<Result<AssistanceLink>> HandleAsync(EnterAssistance command, CancellationToken stop)
    {
        if (site.Address is not { } address) return Error.Forbidden;
        var now = clock.GetUtcNow();
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == command.AccountId, stop);
        if (account is null) return Error.NotFound;
        var grant = await db.Grants.Where(g => g.AccountId == account.Id && g.ClosedAt == null && g.EndsAt > now)
            .Select(g => (Guid?)g.Id).FirstOrDefaultAsync(stop);
        if (grant is null) return Closed;
        var name = await db.Users.Where(o => o.Id == current.Id).Select(o => o.DisplayName).SingleAsync(stop);

        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        db.SupportTickets.Add(new SupportTicketRow
        {
            // Une marge sous la limite que la base impose, pour l'écart d'horloge entre les deux serveurs.
            Hash = SessionService.Hash(code), GrantId = grant.Value, OperatorId = current.Id,
            Operator = OperatorNames.FirstName(name), ExpiresAt = now + Lifetime - TimeSpan.FromSeconds(10),
        });
        journal.Note(current, ActionKinds.AssistanceEntered, command.Visitor, AccountRows.Label(account));
        await db.SaveChangesAsync(stop);
        return new AssistanceLink($"{address}/assistance#{code}");
    }
}
