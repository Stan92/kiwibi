using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>Les clés de l'administration, pour le moteur commun des assistants.</summary>
public sealed class OperatorAiKeys(AdminDbContext db, TimeProvider clock) : IAiKeySource
{
    public Task<Dictionary<AiProvider, byte[]>> UsableAsync(CancellationToken stop) =>
        db.AiKeys.AsNoTracking().Where(k => k.RefusedAt == null).ToDictionaryAsync(k => k.Provider, k => k.Content, stop);

    public async Task RefusedAsync(AiProvider provider, DateTimeOffset askedAt, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        await db.AiKeys.Where(k => k.Provider == provider && k.SetAt < askedAt)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.RefusedAt, now), stop);
    }
}

/// <summary>Le journal des appels de l'assistant de l'administration, et son plafond gardé en base.</summary>
public sealed class OperatorAiCalls(AdminDbContext db, CurrentOperator current, AssistantLimit limit, TimeProvider clock) : IAiCallBook
{
    public static readonly Error Reached = new(ErrorKind.TooManyAttempts,
        T("Le plafond mensuel d'appels de l'assistant de l'administration est atteint. Il reprend le premier jour du mois prochain."));

    public Error LimitReached => Reached;

    public async Task<bool> IsLimitReachedAsync(CancellationToken stop) => await CountAsync(stop) >= await limit.MonthlyCallsAsync(stop);

    public async Task<AiCallTicket?> ReserveAsync(AiNeed need, AiProvider provider, string model, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // Tous les collaborateurs ensemble, jusqu'à la fin de la transaction : le plafond est commun.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('admin-ai-calls', 0))", stop);
        if (await IsLimitReachedAsync(stop)) return null;
        var call = new OperatorAiCall { At = clock.GetUtcNow(), OperatorId = current.Id, Provider = provider, Model = model };
        db.AiCalls.Add(call);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        db.Entry(call).State = EntityState.Detached;
        return new AiCallTicket(call.Id, call.At);
    }

    public async Task CloseAsync(AiCallTicket call, AiOutcome outcome, long input, long output, CancellationToken stop)
    {
        var duration = (int)(clock.GetUtcNow() - call.At).TotalMilliseconds;
        await db.AiCalls.Where(c => c.Id == call.Id && c.At == call.At).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Outcome, outcome).SetProperty(c => c.InputTokens, input)
            .SetProperty(c => c.OutputTokens, output).SetProperty(c => c.DurationMs, duration), stop);
    }

    /// <summary>Les appels du mois en cours, ceux refusés exceptés.</summary>
    public Task<int> CountAsync(CancellationToken stop)
    {
        var month = AiCalls.MonthOf(clock.GetUtcNow());
        return db.AiCalls.CountAsync(c => c.At >= month && c.Outcome != AiOutcome.Refused, stop);
    }
}

/// <summary>
/// Les personnes que l'assistant de l'administration peut nommer : les utilisateurs des clients et les collaborateurs.
/// Trop nombreuses pour être toutes chargées : une question n'est comparée qu'aux noms et adresses qu'elle contient, et
/// une réponse n'est rendue qu'avec les pseudonymes qu'elle cite. Les lectures n'ont que des pseudonymes.
/// </summary>
public sealed class OperatorPseudonyms(AdminDbContext db) : IPseudonyms
{
    private const int ShortestName = 3;
    private readonly Dictionary<string, string> known = [];

    public async Task<string> HideAsync(string text, CancellationToken stop)
    {
        var lower = text.ToLowerInvariant();
        var users = await db.Members
            .Where(m => (m.Email != null && lower.Contains(m.Email.ToLower())) || (m.DisplayName.Length >= ShortestName && lower.Contains(m.DisplayName.ToLower())))
            .Select(m => new Masked(m.Pseudonym, m.DisplayName, m.Email)).Distinct().ToListAsync(stop);
        var operators = await db.Users.AsNoTracking()
            .Where(o => (o.Email != null && lower.Contains(o.Email.ToLower())) || (o.DisplayName.Length >= ShortestName && lower.Contains(o.DisplayName.ToLower())))
            .Select(o => new Masked(o.Pseudonym, o.DisplayName, o.Email)).ToListAsync(stop);
        List<Masked> people = [.. users, .. operators];
        foreach (var person in people) known[person.Pseudonym] = person.Name;
        // Le créateur de Kiwibi reste nommé : ses réponses sont dans les consignes.
        return Creator.Around(text, part => Pseudonyms.Hide(part, people));
    }

    /// <summary>Les lectures n'ont pas de nom : seules les adresses qui s'y glisseraient sont masquées.</summary>
    public Task<string> HideReadingAsync(string json, CancellationToken stop) => Task.FromResult(Pseudonyms.Hide(json, [], json: true));

    public async Task<string> RevealAsync(string text, CancellationToken stop)
    {
        var cited = Pseudonyms.Find(text).Where(p => !known.ContainsKey(p)).ToList();
        if (cited.Count > 0)
        {
            foreach (var user in await db.Members.Where(m => cited.Contains(m.Pseudonym)).Select(m => new { m.Pseudonym, m.DisplayName }).Distinct().ToListAsync(stop))
                known[user.Pseudonym] = user.DisplayName;
            foreach (var person in await db.Users.AsNoTracking().Where(o => cited.Contains(o.Pseudonym)).Select(o => new { o.Pseudonym, o.DisplayName }).ToListAsync(stop))
                known[person.Pseudonym] = person.DisplayName;
        }
        return Pseudonyms.Reveal(text, known);
    }
}
