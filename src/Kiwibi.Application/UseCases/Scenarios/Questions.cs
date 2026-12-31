using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Notifications;
using Kiwibi.Application.Push;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Scenarios;

public enum QuestionState
{
    /// <summary>Elle attend une réponse.</summary>
    Open,
    Yes,
    No,
    /// <summary>Personne n'a répondu à temps.</summary>
    Expired,
    /// <summary>Quelqu'un a arrêté le scénario pendant qu'elle attendait.</summary>
    Stopped,
}

/// <param name="By">Qui a répondu ; null si cette personne n'existe plus.</param>
/// <param name="Next">Ce qui partira si la réponse est Oui, tant que la question est ouverte.</param>
/// <param name="Run">Le départ qui l'a posée : ce que la réponse a donné.</param>
public sealed record QuestionView(
    Guid Id, Guid ScenarioId, string Scenario, string Place, string Text, DateTimeOffset At, DateTimeOffset ExpiresAt,
    QuestionState State, string? By, ScenarioStep[] Next, ScenarioRunView Run);

internal static class Questions
{
    private const string Folder = "questions/";

    /// <summary>La page où répondre. Elle demande d'être connecté : aucun lien ne vaut une réponse.</summary>
    internal static string Page(Guid question) => Folder + question;

    /// <summary>Le repère commun à une question et à sa réponse : sur le téléphone, la seconde remplace la première.</summary>
    internal static string? Tag(string page) => page.StartsWith(Folder, StringComparison.Ordinal) ? page : null;

    /// <summary>Celles posées à cette personne, dans les lieux qu'elle voit encore.</summary>
    internal static async Task<List<QuestionView>> ReadAsync(
        KiwibiDbContext db, IQueryable<Question> questions, Guid person, DateTimeOffset now, CancellationToken stop)
    {
        var rows = await questions.AsNoTracking().OrderBy(q => q.ExpiresAt).Select(q => new
        {
            Question = q,
            Scenario = db.Scenarios.Where(s => s.Id == q.ScenarioId).Select(s => s.Name).FirstOrDefault(),
            Place = db.Places.Where(p => p.Id == q.PlaceId).Select(p => p.Name).FirstOrDefault(),
            Run = db.ScenarioRuns.Where(r => r.Id == q.RunId).FirstOrDefault(),
            By = db.Users.Where(u => u.Id == q.By).Select(u => u.DisplayName).FirstOrDefault(),
        }).ToListAsync(stop);
        return [.. rows.Where(r => r.Question.Texts.ContainsKey(person) && r.Run is not null).Select(r =>
        {
            var state = r.Question.Yes switch
            {
                true => QuestionState.Yes,
                false => QuestionState.No,
                null when r.Question.ExpiresAt <= now => QuestionState.Expired,
                _ => r.Run!.Result == ScenarioResult.Waiting ? QuestionState.Open : QuestionState.Stopped,
            };
            return new QuestionView(r.Question.Id, r.Question.ScenarioId, r.Scenario ?? "", r.Place ?? "", r.Question.Texts[person],
                r.Question.At, r.Question.ExpiresAt, state, r.By,
                state == QuestionState.Open ? [.. r.Run!.Rest?.Steps.TakeWhile(s => !s.Holds) ?? []] : [], ScenarioRunView.Of(r.Run!));
        })];
    }

    /// <summary>
    /// Arrêté à sa question sans avoir rien fait, un scénario n'a rien à défaire : « Et après » ne doit pas partir.
    /// </summary>
    internal static async Task ReleaseAsync(this KiwibiDbContext db, ScenarioRun run, CancellationToken stop)
    {
        if (run.OnlyAsked) await db.Scenarios.Where(s => s.Id == run.ScenarioId).ExecuteUpdateAsync(u => u.SetProperty(s => s.Engaged, false), stop);
    }
}

/// <summary>Les questions qui attendent une réponse de cette personne.</summary>
public sealed record ListQuestions;

public sealed class ListQuestionsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : IQueryHandler<ListQuestions, List<QuestionView>>
{
    public async Task<List<QuestionView>> HandleAsync(ListQuestions query, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        return (await Questions.ReadAsync(db, db.Questions.Where(q => q.Yes == null && q.ExpiresAt > now), current.UserId, now, stop))
            .FindAll(q => q.State == QuestionState.Open);
    }
}

/// <summary>Null : elle n'existe pas, ou n'a pas été posée à cette personne.</summary>
public sealed record GetQuestion(Guid Id);

public sealed class GetQuestionHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : IQueryHandler<GetQuestion, QuestionView?>
{
    public async Task<QuestionView?> HandleAsync(GetQuestion query, CancellationToken stop) =>
        (await Questions.ReadAsync(db, db.Questions.Where(q => q.Id == query.Id), current.UserId, clock.GetUtcNow(), stop)).SingleOrDefault();
}

/// <summary>Répond à une question. Trop tard, ou après quelqu'un d'autre, rien ne change : la question rendue le dit.</summary>
[AllowedFor(MemberRole.User)]
public sealed record AnswerQuestion(Guid Id, bool Yes);

public sealed class AnswerQuestionHandler(
    KiwibiDbContext db, CurrentAccount current, IQueryHandler<GetQuestion, QuestionView?> read, ScenarioRunner scenarios,
    IPushSender pushes, IAccountNotifier notifier, TimeProvider clock) : ICommandHandler<AnswerQuestion, QuestionView>
{
    public async Task<Result<QuestionView>> HandleAsync(AnswerQuestion command, CancellationToken stop)
    {
        if (current.Assistance is not null || current.Wall is not null) return Error.Forbidden;
        if (await read.HandleAsync(new GetQuestion(command.Id), stop) is not { } asked) return Error.NotFound;
        if (asked.State != QuestionState.Open) return asked;
        var now = clock.GetUtcNow();
        // La première réponse compte : la base départage deux personnes au même instant.
        var first = await db.Questions.Where(q => q.Id == command.Id && q.Yes == null && q.ExpiresAt > now).ExecuteUpdateAsync(u => u
            .SetProperty(q => q.Yes, command.Yes).SetProperty(q => q.By, current.UserId).SetProperty(q => q.AnsweredAt, now), stop) > 0;
        var question = await db.Questions.AsNoTracking().SingleAsync(q => q.Id == command.Id, stop);
        if (first)
        {
            await db.ScenarioRuns.Where(r => r.Id == question.RunId && r.Result == ScenarioResult.Waiting)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.NextAt, now), stop);
            scenarios.Wake();
            await notifier.NotifyAsync(question.AccountId, question.PlaceId, "scenario", "");
            await TellOthersAsync(question, stop);
        }
        return (await read.HandleAsync(new GetQuestion(command.Id), stop))!;
    }

    /// <summary>Sur le téléphone des autres, la réponse prend la place de la question. Pas d'e-mail : il n'y a plus rien à faire.</summary>
    private async Task TellOthersAsync(Question question, CancellationToken stop)
    {
        var name = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(stop);
        var page = Questions.Page(question.Id);
        // Pas encore partie, la question ne doit pas arriver après sa réponse.
        await db.Notices.Where(n => n.Page == page).ExecuteDeleteAsync(stop);
        foreach (var (person, text) in question.Texts)
        {
            if (person == current.UserId || !Topics.Wants(await db.ChoiceAsync(person, Topic.Automations, stop), Topic.Automations, Channel.Push)) continue;
            var language = await db.Users.Where(u => u.Id == person).Select(u => u.Language).SingleOrDefaultAsync(stop);
            var answer = question.Yes == true ? T($"{name} a répondu Oui") : T($"{name} a répondu Non");
            await pushes.SendAsync(person, new PushNote(text, answer.In(language), "/" + page, Questions.Tag(page)!), stop);
        }
    }
}
