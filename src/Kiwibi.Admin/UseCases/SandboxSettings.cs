using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

public sealed record GetSandboxLimits;

public sealed class GetSandboxLimitsHandler(AdminDbContext db) : IQueryHandler<GetSandboxLimits, SandboxLimitValues>
{
    public async Task<SandboxLimitValues> HandleAsync(GetSandboxLimits query, CancellationToken stop) =>
        (await db.SandboxLimits.AsNoTracking().SingleAsync(stop)).Values;
}

public sealed record SetSandboxLimits(SandboxLimitValues Values, Visitor Visitor);

/// <summary>
/// Les limites du bac à sable, les mêmes pour tous. Kiwibi les lit au moment d'ouvrir un espace ou de répondre à une
/// question de Kiwa : rien à prévenir.
/// </summary>
public sealed class SetSandboxLimitsHandler(AdminDbContext db, CurrentOperator current, Journal journal) : ICommandHandler<SetSandboxLimits, Done>
{
    public async Task<Result<Done>> HandleAsync(SetSandboxLimits command, CancellationToken stop)
    {
        var wanted = command.Values;
        if (!wanted.IsValid)
            return Error.Invalid(T($"Espaces : de 0 à {SandboxLimitValues.MaxSpacesCeiling} ; questions par espace : de 0 à {SandboxLimitValues.QuestionsPerSpaceCeiling} ; questions par mois : de 0 à {SandboxLimitValues.MonthlyQuestionsCeiling}."));
        var row = await db.SandboxLimits.SingleAsync(s => s.Id == Kiwibi.Application.Domain.SandboxLimits.Single, stop);
        if (row.Values == wanted) return new Done();
        journal.Note(current, ActionKinds.SandboxLimitsChanged, command.Visitor, detail:
            $"{row.MaxSpaces}/{row.QuestionsPerSpace}/{row.MonthlyQuestions} → {wanted.MaxSpaces}/{wanted.QuestionsPerSpace}/{wanted.MonthlyQuestions}");
        (row.MaxSpaces, row.QuestionsPerSpace, row.MonthlyQuestions) = (wanted.MaxSpaces, wanted.QuestionsPerSpace, wanted.MonthlyQuestions);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
