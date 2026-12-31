using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Help;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="Mine">Le collaborateur qui lit l'a prise.</param>
public sealed record HelpRow(
    Guid Id, Guid AccountId, string Account, string AuthorName, HelpSubject Subject, HelpState State, DateTimeOffset CreatedAt,
    DateTimeOffset LastAt, string? AssignedTo, bool Mine, string Excerpt);

public sealed record HelpMessageRow(Guid Id, DateTimeOffset At, bool FromSupport, string AuthorName, string Text, bool Image);

/// <param name="BrowserName">Le navigateur et le système, lus dans ce qu'il annonce.</param>
/// <param name="Pending">Les réponses envoyées à Kiwibi qu'il n'a pas encore écrites.</param>
public sealed record HelpDetail(
    Guid Id, Guid AccountId, string Account, string AuthorName, HelpSubject Subject, HelpState State, DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt, HelpContext Context, string? BrowserName, string? AssignedTo, bool Mine, bool AssistanceOpen,
    List<HelpMessageRow> Messages, List<RequestView> Pending);

public enum HelpFilter { Open, Waiting, Answered, Closed, All }

/// <summary>Les demandes d'aide des clients, celles qui attendent une réponse d'abord. Lues sans rien écrire au journal.</summary>
/// <param name="Account">Celles d'un seul compte (l'onglet « Demandes » de sa fiche).</param>
public sealed record ListHelp(HelpFilter Filter, HelpSubject? Subject, bool Mine, Guid? Account, int Page);

public sealed class ListHelpHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<ListHelp, Page<HelpRow>>
{
    public async Task<Page<HelpRow>> HandleAsync(ListHelp query, CancellationToken stop)
    {
        var found = db.HelpThreads.AsQueryable();
        found = query.Filter switch
        {
            HelpFilter.Open => found.Where(t => t.State != HelpState.Closed),
            HelpFilter.Waiting => found.Where(t => t.State == HelpState.Waiting),
            HelpFilter.Answered => found.Where(t => t.State == HelpState.Answered),
            HelpFilter.Closed => found.Where(t => t.State == HelpState.Closed),
            _ => found,
        };
        if (query.Subject is { } subject) found = found.Where(t => t.Subject == subject);
        if (query.Account is { } account) found = found.Where(t => t.AccountId == account);
        if (query.Mine) found = found.Where(t => db.HelpAssignments.Any(a => a.ThreadId == t.Id && a.OperatorId == current.Id));
        return await found
            .OrderBy(t => t.State == HelpState.Waiting ? 0 : t.State == HelpState.Answered ? 1 : 2)
            .ThenBy(t => t.State == HelpState.Waiting ? t.LastAt : DateTimeOffset.MaxValue)
            .ThenByDescending(t => t.LastAt)
            .Select(t => new HelpRow(
                t.Id, t.AccountId, db.Accounts.Where(a => a.Id == t.AccountId).Select(a => a.Name).FirstOrDefault() ?? "",
                t.AuthorName, t.Subject, t.State, t.CreatedAt, t.LastAt,
                db.HelpAssignments.Where(a => a.ThreadId == t.Id).Join(db.Users, a => a.OperatorId, o => o.Id, (a, o) => o.DisplayName).FirstOrDefault(),
                db.HelpAssignments.Any(a => a.ThreadId == t.Id && a.OperatorId == current.Id),
                db.HelpMessages.Where(m => m.ThreadId == t.Id).OrderByDescending(m => m.At).Select(m => m.Text.Substring(0, 120)).FirstOrDefault() ?? ""))
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}

/// <summary>Combien attendent une réponse : le compteur du menu et le pavé du tableau de bord.</summary>
public sealed record CountWaitingHelp;

public sealed class CountWaitingHelpHandler(AdminDbContext db) : IQueryHandler<CountWaitingHelp, int>
{
    public Task<int> HandleAsync(CountWaitingHelp query, CancellationToken stop) =>
        db.HelpThreads.CountAsync(t => t.State == HelpState.Waiting, stop);
}

public sealed record GetHelp(Guid Id);

public sealed class GetHelpHandler(AdminDbContext db, CurrentOperator current, TimeProvider clock) : IQueryHandler<GetHelp, HelpDetail?>
{
    public async Task<HelpDetail?> HandleAsync(GetHelp query, CancellationToken stop)
    {
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == query.Id, stop);
        if (thread is null) return null;
        var now = clock.GetUtcNow();
        var account = await db.Accounts.Where(a => a.Id == thread.AccountId).Select(a => a.Name).FirstOrDefaultAsync(stop) ?? "";
        var assigned = await db.HelpAssignments.Where(a => a.ThreadId == thread.Id)
            .Join(db.Users, a => a.OperatorId, o => o.Id, (a, o) => new { o.Id, o.DisplayName }).FirstOrDefaultAsync(stop);
        var messages = await db.HelpMessages.Where(m => m.ThreadId == thread.Id).OrderBy(m => m.At)
            .Select(m => new HelpMessageRow(m.Id, m.At, m.FromSupport, m.AuthorName, m.Text, m.HasImage)).ToListAsync(stop);
        var pending = await db.SupportRequests.Where(r => r.ThreadId == thread.Id && r.DoneAt == null).OrderBy(r => r.At)
            .ToListAsync(stop);
        var open = await db.Grants.AnyAsync(g => g.AccountId == thread.AccountId && g.ClosedAt == null && g.EndsAt > now, stop);
        return new HelpDetail(
            thread.Id, thread.AccountId, account, thread.AuthorName, thread.Subject, thread.State, thread.CreatedAt, thread.ClosedAt,
            thread.Context, thread.Context.Browser is { } browser ? Origins.BrowserName(browser) : null,
            assigned?.DisplayName, assigned?.Id == current.Id, open, messages,
            [.. pending.Select(r => SupportRequests.View(r, null))]);
    }
}

public sealed record GetHelpImage(Guid MessageId);

public sealed class GetHelpImageHandler(AdminDbContext db) : IQueryHandler<GetHelpImage, byte[]?>
{
    public Task<byte[]?> HandleAsync(GetHelpImage query, CancellationToken stop) =>
        db.HelpImages.Where(i => i.Id == query.MessageId).Select(i => i.Image).FirstOrDefaultAsync(stop);
}

/// <summary>
/// Répondre ou fermer : une demande à Kiwibi, qui écrit la réponse et prévient le client. Celui qui répond prend la
/// demande si personne ne l'a.
/// </summary>
public sealed record AnswerHelp(Guid Id, SupportKind Kind, string? Text, Visitor Visitor);

public sealed class AnswerHelpHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock)
    : ICommandHandler<AnswerHelp, RequestView>
{
    public async Task<Result<RequestView>> HandleAsync(AnswerHelp command, CancellationToken stop)
    {
        if (command.Kind is not (SupportKind.HelpReply or SupportKind.HelpClose)) return Error.Invalid(T("Demande inconnue."));
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == command.Id, stop);
        if (thread is null) return Error.NotFound;
        var text = command.Text?.Trim();
        if (command.Kind == SupportKind.HelpReply)
        {
            if (string.IsNullOrEmpty(text)) return Error.Invalid(T("Écrivez la réponse."));
            if (text.Length > HelpThread.MaxText) return Error.Invalid(T($"La réponse tient en {HelpThread.MaxText} caractères au plus."));
        }
        else if (thread.State == HelpState.Closed) return new Error(ErrorKind.Conflict, T("Cette demande est déjà fermée."));

        var account = await db.Accounts.SingleAsync(a => a.Id == thread.AccountId, stop);
        var name = await db.Users.Where(o => o.Id == current.Id).Select(o => o.DisplayName).SingleAsync(stop);
        var request = new SupportRequest
        {
            At = clock.GetUtcNow(), AccountId = thread.AccountId, Kind = command.Kind, ThreadId = thread.Id,
            Text = command.Kind == SupportKind.HelpReply ? text : null,
            OperatorId = current.Id, Operator = current.Email, OperatorName = OperatorNames.FirstName(name),
        };
        db.SupportRequests.Add(request);
        if (command.Kind == SupportKind.HelpReply && !await db.HelpAssignments.AnyAsync(a => a.ThreadId == thread.Id, stop))
            db.HelpAssignments.Add(new HelpAssignment { ThreadId = thread.Id, OperatorId = current.Id, At = request.At });
        // La réponse elle-même est dans le fil du client ; le journal garde qui a répondu, et à quel compte.
        journal.Note(current, ActionKinds.Support(command.Kind), command.Visitor, $"{thread.AuthorName} · {AccountRows.Label(account)}");
        await db.SaveChangesAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.SupportRequests, [request.Id.ToString()], stop);
        return SupportRequests.View(request, null);
    }
}

/// <summary>Prendre une demande, ou la laisser à d'autres.</summary>
public sealed record AssignHelp(Guid Id, bool Take, Visitor Visitor);

public sealed class AssignHelpHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock)
    : ICommandHandler<AssignHelp, Done>
{
    public async Task<Result<Done>> HandleAsync(AssignHelp command, CancellationToken stop)
    {
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == command.Id, stop);
        if (thread is null) return Error.NotFound;
        var account = await db.Accounts.SingleAsync(a => a.Id == thread.AccountId, stop);
        var assignment = await db.HelpAssignments.SingleOrDefaultAsync(a => a.ThreadId == thread.Id, stop);
        if (command.Take)
        {
            if (assignment is null) db.HelpAssignments.Add(new HelpAssignment { ThreadId = thread.Id, OperatorId = current.Id, At = clock.GetUtcNow() });
            else (assignment.OperatorId, assignment.At) = (current.Id, clock.GetUtcNow());
        }
        else if (assignment is not null) db.HelpAssignments.Remove(assignment);
        else return new Done();
        journal.Note(current, command.Take ? ActionKinds.HelpTaken : ActionKinds.HelpLeft, command.Visitor, $"{thread.AuthorName} · {AccountRows.Label(account)}");
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Recevoir ou non un e-mail quand un client écrit.</summary>
public sealed record SetMyHelpMails(bool Enabled);

public sealed class SetMyHelpMailsHandler(AdminDbContext db, CurrentOperator current) : ICommandHandler<SetMyHelpMails, Done>
{
    public async Task<Result<Done>> HandleAsync(SetMyHelpMails command, CancellationToken stop)
    {
        await db.Users.Where(o => o.Id == current.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.HelpMails, command.Enabled), stop);
        return new Done();
    }
}

/// <summary>
/// Quand un client écrit : un e-mail à qui a pris la demande, sinon à tous les collaborateurs qui le veulent. Une
/// coupure de l'écoute fait manquer des e-mails, pas des demandes : la page les montre toujours.
/// </summary>
public sealed class HelpListener(DatabaseConnection connection, IServiceScopeFactory scopes, ILogger<HelpListener> logger)
    : DatabaseListener(connection, HelpSignals.Channel, logger)
{
    protected override async Task OnSignalAsync(string payload, CancellationToken stop)
    {
        if (!Guid.TryParse(payload, out var id)) return;
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<OperatorMails>() is not { } mails) return;
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == id, stop);
        if (thread is null) return;
        var account = await db.Accounts.Where(a => a.Id == thread.AccountId).Select(a => a.Name).FirstOrDefaultAsync(stop) ?? "";
        var text = await db.HelpMessages.Where(m => m.ThreadId == id && !m.FromSupport).OrderByDescending(m => m.At)
            .Select(m => m.Text).FirstOrDefaultAsync(stop) ?? "";
        var assigned = await db.HelpAssignments.Where(a => a.ThreadId == id).Select(a => (Guid?)a.OperatorId).FirstOrDefaultAsync(stop);
        var to = await db.Users.Where(o => o.TwoFactorChosen && (assigned == null ? o.HelpMails : o.Id == assigned)).ToListAsync(stop);
        foreach (var person in to) mails.HelpWritten(person, account, thread.AuthorName, thread.Subject, text, thread.Id);
    }

    protected override Task CatchUpAsync(CancellationToken stop) => Task.CompletedTask;
}
