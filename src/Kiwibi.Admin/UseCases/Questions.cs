using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>Un besoin noté par l'assistant de Kiwibi ou par celui de l'administration, avec le nombre de fois où il est revenu. Traité : plus rien depuis.</summary>
public sealed record NeedRow(QuestionTopic Topic, string Need, string Language, QuestionSource Source, int Count, DateTimeOffset FirstAt, DateTimeOffset LastAt, DateTimeOffset? HandledAt);

/// <summary>Les besoins les plus demandés d'abord : ce sont les outils à ajouter en premier.</summary>
/// <param name="Handled">Faux : ceux qui ont encore une question à traiter ; vrai : ceux qui sont tous traités.</param>
public sealed record ListNeeds(bool Handled, QuestionTopic? Topic, int Page);

public sealed class ListNeedsHandler(AdminDbContext db) : IQueryHandler<ListNeeds, Page<NeedRow>>
{
    public async Task<Page<NeedRow>> HandleAsync(ListNeeds query, CancellationToken stop)
    {
        var found = db.UnansweredQuestions.AsNoTracking();
        if (query.Topic is { } topic) found = found.Where(q => q.Topic == topic);
        var needs = found.GroupBy(q => new { q.Topic, q.Need, q.Language, q.Source })
            .Select(g => new
            {
                g.Key.Topic, g.Key.Need, g.Key.Language, g.Key.Source, Count = g.Count(), FirstAt = g.Min(q => q.At), LastAt = g.Max(q => q.At),
                Open = g.Count(q => q.HandledAt == null), HandledAt = g.Max(q => q.HandledAt),
            })
            .Where(n => query.Handled ? n.Open == 0 : n.Open > 0);
        var page = await needs.OrderByDescending(n => n.Count).ThenByDescending(n => n.LastAt).ThenBy(n => n.Need)
            .ToPageAsync(await needs.CountAsync(stop), query.Page, stop);
        return new Page<NeedRow>(
            [.. page.Items.Select(n => new NeedRow(n.Topic, n.Need, n.Language, n.Source, n.Count, n.FirstAt, n.LastAt, query.Handled ? n.HandledAt : null))],
            page.Total, page.Number, page.Size);
    }
}

/// <summary>Marque un besoin comme traité (l'outil existe), ou le rouvre. Toutes ses questions changent ensemble.</summary>
public sealed record MarkNeed(QuestionTopic Topic, string Need, string Language, QuestionSource Source, bool Handled, Visitor Visitor);

public sealed class MarkNeedHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock) : ICommandHandler<MarkNeed, Done>
{
    public async Task<Result<Done>> HandleAsync(MarkNeed command, CancellationToken stop)
    {
        var questions = db.UnansweredQuestions.Where(q => q.Topic == command.Topic && q.Need == command.Need && q.Language == command.Language && q.Source == command.Source);
        if (!await questions.AnyAsync(stop)) return Error.NotFound;
        DateTimeOffset? at = command.Handled ? clock.GetUtcNow() : null;
        await questions.Where(q => command.Handled ? q.HandledAt == null : q.HandledAt != null)
            .ExecuteUpdateAsync(set => set.SetProperty(q => q.HandledAt, at), stop);
        journal.Note(current, command.Handled ? ActionKinds.NeedHandled : ActionKinds.NeedReopened, command.Visitor,
            $"question sans réponse ({command.Topic}, {command.Language})", command.Need);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
