using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Live;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Languages;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>
/// Une invitation à créer son compte, telle que l'administration la lit dans la table de Kiwibi (sans l'empreinte du
/// lien). Elle n'écrit que la demande, le renvoi et l'annulation : le reste vient de Kiwibi.
/// </summary>
public sealed class CustomerInvitation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public required string Email { get; set; }
    public required string Language { get; set; }
    public string? AccountName { get; set; }
    public string? Message { get; set; }
    public Guid OperatorId { get; set; }
    public required string Operator { get; set; }
    public string? OperatorName { get; set; }
    public DateTimeOffset? ResendAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public DateTimeOffset? TriedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public Guid? AccountId { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// <c>sending</c> : Kiwibi ne l'a pas encore envoyée ; <c>failed</c> : elle n'est pas partie (<see cref="CustomerInvitationRow.Error"/>) ;
/// <c>pending</c>, <c>accepted</c>, <c>expired</c>, <c>cancelled</c>.
/// </summary>
public sealed record CustomerInvitationRow(
    Guid Id, DateTimeOffset At, string Email, string Language, string? AccountName, string Author, string State,
    DateTimeOffset? SentAt, DateTimeOffset? ExpiresAt, DateTimeOffset? AcceptedAt, Guid? AccountId, string? Error);

internal static class CustomerInvitations
{
    public const int MaxMessage = Kiwibi.Application.Domain.SignUpInvitation.MaxMessage;

    public static readonly Error NotFound = Error.NotFound;

    public static IQueryable<CustomerInvitationRow> Rows(AdminDbContext db, IQueryable<CustomerInvitation> found, DateTimeOffset now) =>
        found.Select(i => new CustomerInvitationRow(
            i.Id, i.At, i.Email, i.Language, i.AccountName,
            db.Users.Where(o => o.Id == i.OperatorId).Select(o => o.DisplayName).FirstOrDefault() ?? i.Operator,
            i.CancelledAt != null ? "cancelled"
            : i.AcceptedAt != null ? "accepted"
            : i.TriedAt == null || i.ResendAt > i.TriedAt ? "sending"
            : i.Error != null ? "failed"
            : i.ExpiresAt <= now ? "expired"
            : "pending",
            i.SentAt, i.ExpiresAt, i.AcceptedAt, i.AccountId, i.Error));

    /// <summary>Les invitations dans cet état, avec la même règle que <see cref="Rows"/>. Un état inconnu : aucune.</summary>
    public static IQueryable<CustomerInvitation> InState(IQueryable<CustomerInvitation> found, string state, DateTimeOffset now) => state switch
    {
        "cancelled" => found.Where(i => i.CancelledAt != null),
        "accepted" => found.Where(i => i.CancelledAt == null && i.AcceptedAt != null),
        "sending" => found.Where(i => i.CancelledAt == null && i.AcceptedAt == null && (i.TriedAt == null || i.ResendAt > i.TriedAt)),
        "failed" => found.Where(i => i.CancelledAt == null && i.AcceptedAt == null && i.TriedAt != null && !(i.ResendAt > i.TriedAt) && i.Error != null),
        "expired" => found.Where(i => i.CancelledAt == null && i.AcceptedAt == null && i.TriedAt != null && !(i.ResendAt > i.TriedAt) && i.Error == null && i.ExpiresAt <= now),
        "pending" => found.Where(i => i.CancelledAt == null && i.AcceptedAt == null && i.TriedAt != null && !(i.ResendAt > i.TriedAt) && i.Error == null && !(i.ExpiresAt <= now)),
        _ => found.Where(i => false),
    };

    /// <summary>Kiwibi s'en occupe aussitôt.</summary>
    public static Task AskAsync(AdminDbContext db, Guid id, CancellationToken stop) =>
        DatabaseSignals.SendAsync(db.Database, SignUpInvitationSignals.Asked, [id.ToString()], stop);
}

/// <summary>Les invitations, les plus récentes d'abord. Recherche dans l'adresse et le nom du compte proposé.</summary>
public sealed record ListCustomerInvitations(string? Search, int Page);

public sealed class ListCustomerInvitationsHandler(AdminDbContext db, TimeProvider clock)
    : IQueryHandler<ListCustomerInvitations, Page<CustomerInvitationRow>>
{
    public async Task<Page<CustomerInvitationRow>> HandleAsync(ListCustomerInvitations query, CancellationToken stop)
    {
        var found = db.CustomerInvitations.AsNoTracking();
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var like = $"%{search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            found = found.Where(i => EF.Functions.ILike(i.Email, like) || EF.Functions.ILike(i.AccountName ?? "", like));
        }
        return await CustomerInvitations.Rows(db, found.OrderByDescending(i => i.At).ThenByDescending(i => i.Id), clock.GetUtcNow())
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}

/// <summary>
/// Invite quelqu'un à créer son propre compte : Kiwibi lui envoie un lien valable 7 jours, une seule fois, pour cette
/// adresse. Refusé si l'adresse a déjà un compte, ou si une invitation l'attend déjà.
/// </summary>
public sealed record InviteCustomer(string? Email, string? Language, string? AccountName, string? Message, Visitor Visitor);

public sealed class InviteCustomerHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock)
    : ICommandHandler<InviteCustomer, CustomerInvitationRow>
{
    public async Task<Result<CustomerInvitationRow>> HandleAsync(InviteCustomer command, CancellationToken stop)
    {
        if (Emails.Clean(command.Email) is not { } email) return Emails.Bad;
        if (Language.Known(command.Language) is not { } language) return Error.Invalid(T("Cette langue n'est pas proposée."));
        var accountName = string.IsNullOrWhiteSpace(command.AccountName) ? null : Names.Clean(command.AccountName);
        if (!string.IsNullOrWhiteSpace(command.AccountName) && accountName is null) return Names.Bad;
        var message = command.Message?.Trim() is { Length: > 0 } text ? text : null;
        if (message?.Length > CustomerInvitations.MaxMessage)
            return Error.Invalid(T($"Le message dépasse {CustomerInvitations.MaxMessage} caractères."));

        var now = clock.GetUtcNow();
        if (await db.Members.AnyAsync(m => m.Email != null && m.Email.ToLower() == email.ToLower(), stop))
            return new Error(ErrorKind.Conflict, T("Cette adresse a déjà un compte Kiwibi."));
        if (await db.CustomerInvitations.AnyAsync(i => i.Email.ToLower() == email.ToLower() && i.CancelledAt == null
                && i.AcceptedAt == null && (i.ExpiresAt == null || i.ExpiresAt > now), stop))
            return new Error(ErrorKind.Conflict, T("Une invitation attend déjà cette adresse : renvoyez-la depuis la liste."));

        var me = await db.Users.Where(o => o.Id == current.Id).Select(o => o.DisplayName).SingleAsync(stop);
        var invitation = new CustomerInvitation
        {
            At = now, Email = email, Language = language, AccountName = accountName, Message = message,
            OperatorId = current.Id, Operator = current.Email, OperatorName = OperatorNames.FirstName(me),
        };
        db.CustomerInvitations.Add(invitation);
        journal.Note(current, ActionKinds.CustomerInvited, command.Visitor, email, accountName);
        await db.SaveChangesAsync(stop);
        await CustomerInvitations.AskAsync(db, invitation.Id, stop);
        return await CustomerInvitations.Rows(db, db.CustomerInvitations.AsNoTracking().Where(i => i.Id == invitation.Id), now).SingleAsync(stop);
    }
}

/// <summary>Un nouveau lien pour 7 jours : l'ancien ne vaut plus. Pas pour une invitation acceptée ou annulée.</summary>
public sealed record ResendCustomerInvitation(Guid Id, Visitor Visitor);

public sealed class ResendCustomerInvitationHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock)
    : ICommandHandler<ResendCustomerInvitation, Done>
{
    public async Task<Result<Done>> HandleAsync(ResendCustomerInvitation command, CancellationToken stop)
    {
        var invitation = await db.CustomerInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == command.Id, stop);
        if (invitation is null) return CustomerInvitations.NotFound;
        if (invitation.AcceptedAt is not null) return new Error(ErrorKind.Conflict, T("Cette invitation a déjà servi."));
        if (invitation.CancelledAt is not null) return new Error(ErrorKind.Conflict, T("Cette invitation est annulée."));
        var now = clock.GetUtcNow();
        await db.CustomerInvitations.Where(i => i.Id == command.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.ResendAt, now), stop);
        journal.Note(current, ActionKinds.CustomerInvitationResent, command.Visitor, invitation.Email);
        await db.SaveChangesAsync(stop);
        await CustomerInvitations.AskAsync(db, command.Id, stop);
        return new Done();
    }
}

/// <summary>Le lien ne vaut plus rien. Pas pour une invitation qui a déjà servi.</summary>
public sealed record CancelCustomerInvitation(Guid Id, Visitor Visitor);

public sealed class CancelCustomerInvitationHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock)
    : ICommandHandler<CancelCustomerInvitation, Done>
{
    public async Task<Result<Done>> HandleAsync(CancelCustomerInvitation command, CancellationToken stop)
    {
        var invitation = await db.CustomerInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == command.Id, stop);
        if (invitation is null) return CustomerInvitations.NotFound;
        if (invitation.AcceptedAt is not null) return new Error(ErrorKind.Conflict, T("Cette invitation a déjà servi."));
        if (invitation.CancelledAt is not null) return new Done();
        var now = clock.GetUtcNow();
        await db.CustomerInvitations.Where(i => i.Id == command.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.CancelledAt, now), stop);
        journal.Note(current, ActionKinds.CustomerInvitationCancelled, command.Visitor, invitation.Email);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>
/// Ce que Kiwibi annonce d'une invitation (partie, pas partie, acceptée) : les pages ouvertes relisent la liste, et
/// l'auteur d'une invitation acceptée reçoit un e-mail.
/// </summary>
public sealed class CustomerInvitationListener(
    DatabaseConnection connection, IHubContext<LiveHub> hub, IServiceScopeFactory scopes, ILogger<CustomerInvitationListener> logger)
    : DatabaseListener(connection, SignUpInvitationSignals.Changed, logger)
{
    /// <summary>Annoncé aux pages comme un « compte » changé : seules les listes sans compte le suivent.</summary>
    public const string Topic = "invitations";

    protected override async Task OnSignalAsync(string payload, CancellationToken stop)
    {
        await hub.Clients.All.SendAsync("changed", Topic, stop);
        if (!Guid.TryParse(payload, out var id)) return;
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<OperatorMails>() is not { } mails) return;
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var invitation = await db.CustomerInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, stop);
        if (invitation is not { AcceptedAt: not null, AccountId: { } account }) return;
        var author = await db.Users.SingleOrDefaultAsync(o => o.Id == invitation.OperatorId, stop);
        if (author is null) return;
        var name = await db.Accounts.Where(a => a.Id == account).Select(a => a.Name).FirstOrDefaultAsync(stop) ?? "";
        mails.CustomerJoined(author, invitation.Email, name, account);
    }

    protected override Task CatchUpAsync(CancellationToken stop) => hub.Clients.All.SendAsync("changed", Topic, stop);
}
