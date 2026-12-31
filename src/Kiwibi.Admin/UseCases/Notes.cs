using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="Mine">Écrite par le collaborateur qui lit : lui seul peut la modifier.</param>
/// <param name="CanDelete">Son auteur, ou un super administrateur.</param>
public sealed record NoteRow(
    Guid Id, NoteKind Kind, string Text, bool Pinned, DateOnly? RemindOn, bool Done, string Author, bool Mine, bool CanDelete,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt);

/// <summary>Un rappel « À faire » échu, pour le tableau de bord de son auteur.</summary>
public sealed record ReminderRow(Guid Id, Guid AccountId, string Account, string Text, DateOnly RemindOn);

internal static class Notes
{
    public const string Removed = "collaborateur retiré";

    public static IQueryable<NoteRow> Rows(AdminDbContext db, IQueryable<AccountNote> notes, CurrentOperator current) => notes.Select(n => new NoteRow(
        n.Id, n.Kind, n.Text, n.Pinned, n.RemindOn, n.Done,
        db.Users.Where(o => o.Id == n.AuthorId).Select(o => o.DisplayName).FirstOrDefault() ?? Removed,
        n.AuthorId == current.Id, n.AuthorId == current.Id || current.Role == OperatorRole.SuperAdministrator,
        n.CreatedAt, n.EditedAt));

    public static Error? Check(string? text, NoteKind kind, DateOnly? remindOn)
    {
        if (string.IsNullOrWhiteSpace(text)) return Error.Invalid(T("Écrivez la note."));
        if (text.Trim().Length > AccountNote.MaxText) return Error.Invalid(T($"Une note tient en {AccountNote.MaxText} caractères au plus."));
        if (!Enum.IsDefined(kind)) return Error.Invalid(T("Sorte de note inconnue."));
        if (remindOn is not null && kind != NoteKind.Todo) return Error.Invalid(T("Seule une note « À faire » a un rappel."));
        return null;
    }

    /// <summary>Les pages ouvertes de la fiche relisent ses notes : le même signal que les changements de Kiwibi.</summary>
    public static Task SignalAsync(AdminDbContext db, Guid account, CancellationToken stop) =>
        DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Support, [account.ToString()], stop);

    /// <summary>
    /// Une seule note épinglée par compte (index unique) : l'autre est désépinglée dans la base avant la sauvegarde,
    /// dans la transaction que l'appelant a ouverte.
    /// </summary>
    public static Task UnpinOthersAsync(AdminDbContext db, AccountNote note, CancellationToken stop) =>
        db.Notes.Where(n => n.AccountId == note.AccountId && n.Pinned && n.Id != note.Id).ExecuteUpdateAsync(n => n.SetProperty(x => x.Pinned, false), stop);

    public static string Detail(AccountNote n) => $"{n.Kind} : {n.Text}";
}

/// <summary>Les notes d'un compte : l'épinglée d'abord, puis les plus récentes. 10 par page.</summary>
public sealed record ListNotes(Guid Account, int Page);

public sealed class ListNotesHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<ListNotes, Page<NoteRow>>
{
    public async Task<Page<NoteRow>> HandleAsync(ListNotes query, CancellationToken stop)
    {
        var found = db.Notes.AsNoTracking().Where(n => n.AccountId == query.Account);
        return await Notes.Rows(db, found.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.CreatedAt), current)
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}

/// <summary>La note épinglée d'un compte, montrée sous l'en-tête de sa fiche ; null s'il n'y en a pas.</summary>
public sealed record GetPinnedNote(Guid Account);

public sealed class GetPinnedNoteHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<GetPinnedNote, NoteRow?>
{
    public Task<NoteRow?> HandleAsync(GetPinnedNote query, CancellationToken stop) =>
        Notes.Rows(db, db.Notes.AsNoTracking().Where(n => n.AccountId == query.Account && n.Pinned), current).FirstOrDefaultAsync(stop);
}

/// <summary>Les rappels de celui qui lit, échus au jour donné (celui de son navigateur) et pas encore faits.</summary>
public sealed record ListMyReminders(DateOnly Today);

public sealed class ListMyRemindersHandler(AdminDbContext db, CurrentOperator current) : IQueryHandler<ListMyReminders, List<ReminderRow>>
{
    public Task<List<ReminderRow>> HandleAsync(ListMyReminders query, CancellationToken stop) =>
        db.Notes.AsNoTracking()
            .Where(n => n.AuthorId == current.Id && n.Kind == NoteKind.Todo && !n.Done && n.RemindOn != null && n.RemindOn <= query.Today)
            .OrderBy(n => n.RemindOn).Take(20)
            .Select(n => new ReminderRow(n.Id, n.AccountId, db.Accounts.Where(a => a.Id == n.AccountId).Select(a => a.Name).FirstOrDefault() ?? "", n.Text, n.RemindOn!.Value))
            .ToListAsync(stop);
}

public sealed record AddNote(Guid Account, NoteKind Kind, string? Text, DateOnly? RemindOn, bool Pinned, Visitor Visitor);

public sealed class AddNoteHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock) : ICommandHandler<AddNote, Done>
{
    public async Task<Result<Done>> HandleAsync(AddNote command, CancellationToken stop)
    {
        if (Notes.Check(command.Text, command.Kind, command.RemindOn) is { } refused) return refused;
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == command.Account, stop);
        if (account is null) return Error.NotFound;
        var note = new AccountNote
        {
            AccountId = account.Id, Kind = command.Kind, Text = command.Text!.Trim(), RemindOn = command.RemindOn, Pinned = command.Pinned,
            AuthorId = current.Id, CreatedAt = clock.GetUtcNow(),
        };
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (note.Pinned) await Notes.UnpinOthersAsync(db, note, stop);
        db.Notes.Add(note);
        journal.Note(current, ActionKinds.NoteAdded, command.Visitor, AccountRows.Label(account), Notes.Detail(note));
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        await Notes.SignalAsync(db, account.Id, stop);
        return new Done();
    }
}

/// <summary>Seul l'auteur modifie sa note ; l'ancienne version reste au journal.</summary>
public sealed record EditNote(Guid Id, NoteKind Kind, string? Text, DateOnly? RemindOn, Visitor Visitor);

public sealed class EditNoteHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock) : ICommandHandler<EditNote, Done>
{
    public async Task<Result<Done>> HandleAsync(EditNote command, CancellationToken stop)
    {
        if (Notes.Check(command.Text, command.Kind, command.RemindOn) is { } refused) return refused;
        var note = await db.Notes.SingleOrDefaultAsync(n => n.Id == command.Id, stop);
        if (note is null) return Error.NotFound;
        if (note.AuthorId != current.Id) return Error.Forbidden;
        var before = Notes.Detail(note);
        var text = command.Text!.Trim();
        if (note.Kind == command.Kind && note.Text == text && note.RemindOn == command.RemindOn) return new Done();
        if (note.RemindOn != command.RemindOn) note.RemindedAt = null;
        (note.Kind, note.Text, note.RemindOn, note.EditedAt) = (command.Kind, text, command.RemindOn, clock.GetUtcNow());
        if (note.Kind != NoteKind.Todo) note.Done = false;
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == note.AccountId, stop);
        journal.Note(current, ActionKinds.NoteEdited, command.Visitor, account is null ? null : AccountRows.Label(account), $"{before} → {Notes.Detail(note)}");
        await db.SaveChangesAsync(stop);
        await Notes.SignalAsync(db, note.AccountId, stop);
        return new Done();
    }
}

/// <summary>Épingler, désépingler, cocher « Fait » : tout collaborateur, sans toucher au texte.</summary>
public sealed record MarkNote(Guid Id, bool? Pinned, bool? Done);

public sealed class MarkNoteHandler(AdminDbContext db) : ICommandHandler<MarkNote, Done>
{
    public async Task<Result<Done>> HandleAsync(MarkNote command, CancellationToken stop)
    {
        var note = await db.Notes.SingleOrDefaultAsync(n => n.Id == command.Id, stop);
        if (note is null) return Error.NotFound;
        if (command.Done is { } done)
        {
            if (note.Kind != NoteKind.Todo) return Error.Invalid(T("Seule une note « À faire » se coche."));
            note.Done = done;
        }
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (command.Pinned is { } pinned)
        {
            if (pinned) await Notes.UnpinOthersAsync(db, note, stop);
            note.Pinned = pinned;
        }
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        await Notes.SignalAsync(db, note.AccountId, stop);
        return new Done();
    }
}

/// <summary>Son auteur supprime sa note ; un super administrateur, n'importe laquelle. Le texte reste au journal.</summary>
public sealed record DeleteNote(Guid Id, Visitor Visitor);

public sealed class DeleteNoteHandler(AdminDbContext db, CurrentOperator current, Journal journal) : ICommandHandler<DeleteNote, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteNote command, CancellationToken stop)
    {
        var note = await db.Notes.SingleOrDefaultAsync(n => n.Id == command.Id, stop);
        if (note is null) return Error.NotFound;
        if (note.AuthorId != current.Id && current.Role != OperatorRole.SuperAdministrator) return Error.Forbidden;
        db.Notes.Remove(note);
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == note.AccountId, stop);
        journal.Note(current, ActionKinds.NoteDeleted, command.Visitor, account is null ? null : AccountRows.Label(account), Notes.Detail(note));
        await db.SaveChangesAsync(stop);
        await Notes.SignalAsync(db, note.AccountId, stop);
        return new Done();
    }
}

/// <summary>
/// Le matin du jour dit, à l'heure de l'administration (<c>Kiwibi:Admin:TimeZone</c>), un e-mail à chaque auteur de
/// rappels échus. Une seule fois par rappel ; un rappel déplacé repart.
/// </summary>
public sealed class NoteReminders(IServiceScopeFactory scopes, TimeProvider clock, IConfiguration settings, ILogger<NoteReminders> logger)
    : Kiwibi.Application.Infrastructure.PeriodicService(TimeSpan.FromMinutes(15), "Rappels des notes non envoyés", logger)
{
    public const int Hour = 8;

    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(settings["Kiwibi:Admin:TimeZone"] is { Length: > 0 } name ? name : "Europe/Paris");

    protected override async Task RunOnceAsync(CancellationToken stop)
    {
        var now = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), _zone);
        if (now.Hour < Hour) return;
        await SendAsync(DateOnly.FromDateTime(now.DateTime), stop);
    }

    /// <summary>Envoie les rappels échus à ce jour. Rend le nombre de rappels envoyés.</summary>
    public async Task<int> SendAsync(DateOnly today, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<OperatorMails>() is not { } mails) return 0;
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var due = await db.Notes
            .Where(n => n.Kind == NoteKind.Todo && !n.Done && n.RemindOn != null && n.RemindOn <= today && n.RemindedAt == null && n.AuthorId != null)
            .ToListAsync(stop);
        if (due.Count == 0) return 0;
        var accounts = await db.Accounts.Where(a => due.Select(n => n.AccountId).Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, stop);
        var authors = await db.Users.Where(o => due.Select(n => n.AuthorId).Contains(o.Id)).ToDictionaryAsync(o => o.Id, stop);
        foreach (var group in due.GroupBy(n => n.AuthorId!.Value))
            if (authors.TryGetValue(group.Key, out var person) && person.Email is not null)
                mails.Reminders(person, [.. group.OrderBy(n => n.RemindOn).Select(n => (accounts.GetValueOrDefault(n.AccountId, ""), n.Text))]);
        foreach (var note in due) note.RemindedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(stop);
        return due.Count;
    }
}

/// <summary>Les notes d'un compte effacé par Kiwibi partent avec lui : appelé sur son signal.</summary>
public static class NoteCleaner
{
    public static async Task ForgetAsync(IServiceScopeFactory scopes, string payload, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        if (Guid.TryParse(payload, out var account))
        {
            if (!await db.Accounts.AnyAsync(a => a.Id == account, stop)) await db.Notes.Where(n => n.AccountId == account).ExecuteDeleteAsync(stop);
        }
        // Après une coupure de l'écoute : les notes des comptes disparus entre-temps.
        else if (payload == "") await db.Notes.Where(n => !db.Accounts.Any(a => a.Id == n.AccountId)).ExecuteDeleteAsync(stop);
    }
}
