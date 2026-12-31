using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sandbox;

/// <summary>
/// Les questions à Kiwa d'un espace d'essai, payées avec la clé de l'administration : au plus tant par espace, et tant
/// pour tous les espaces dans le mois (limites réglées dans l'administration). Un dessin composé par l'IA compte comme
/// une question. Rien pour un autre compte.
/// </summary>
public sealed class SandboxQuota(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
{
    public static readonly Error SpaceDone = new(ErrorKind.TooManyAttempts,
        T("Votre espace d'essai a posé toutes ses questions à Kiwa. Dans un vrai compte, Kiwa répond avec votre propre clé d'IA."));
    public static readonly Error MonthDone = new(ErrorKind.TooManyAttempts,
        T("Kiwa a beaucoup répondu dans le bac à sable ce mois-ci : il revient le mois prochain."));

    /// <summary>Compte une question de plus ; l'erreur à montrer si une limite est atteinte.</summary>
    public async Task<Error?> TakeAsync(CancellationToken stop)
    {
        if (current.Kind != AccountKind.Sandbox) return null;
        var limits = (await db.SandboxLimits.AsNoTracking().SingleAsync(stop)).Values;
        // Les questions sont les messages sans service (l'espace n'a qu'une personne), et les dessins des appels à part.
        var asked = await db.AiMessages.CountAsync(m => m.Provider == null, stop)
            + await db.AiCalls.CountAsync(c => c.Need == Kiwibi.Application.Domain.AiNeed.Drawing && c.Outcome != Kiwibi.Application.Domain.AiOutcome.Refused, stop);
        if (!limits.Answers(asked, 0)) return SpaceDone;
        var now = clock.GetUtcNow().UtcDateTime;
        var month = new DateOnly(now.Year, now.Month, 1);
        // Réservé d'un seul geste : deux espaces en même temps ne dépassent pas la limite ensemble.
        var taken = await db.Database.SqlQuery<int>($"""
            INSERT INTO "SandboxUsage" ("Month", "Questions") VALUES ({month}, 1)
            ON CONFLICT ("Month") DO UPDATE SET "Questions" = "SandboxUsage"."Questions" + 1
            WHERE "SandboxUsage"."Questions" < {limits.MonthlyQuestions}
            RETURNING "Questions" AS "Value"
            """).ToListAsync(stop);
        return taken.Count == 1 && taken[0] <= limits.MonthlyQuestions ? null : MonthDone;
    }
}
