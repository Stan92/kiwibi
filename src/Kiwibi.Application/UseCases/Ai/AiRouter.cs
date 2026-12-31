using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>Un refus net, avant toute réponse : rien n'est facturé, un autre service peut être essayé.</summary>
public enum AiRefusal
{
    /// <summary>La clé ne vaut plus rien.</summary>
    Key,
    /// <summary>Plus de crédit, trop de demandes, panne…</summary>
    Service,
}

/// <summary>Ouvre un service d'IA avec la clé d'un compte.</summary>
public interface IAiClients
{
    IChatClient Open(AiProvider provider, string key, string model);
}

/// <summary>Un modèle que ce compte, ou l'administration, peut employer.</summary>
public sealed record AiModel(AiProvider Provider, string Name, IChatClient Client);

/// <summary>Où sont rangées les clés : celles d'un compte client, ou celles de l'administration.</summary>
public interface IAiKeySource
{
    /// <summary>Les clés que le service n'a pas refusées, encore chiffrées.</summary>
    Task<Dictionary<AiProvider, byte[]>> UsableAsync(CancellationToken stop);

    /// <summary>Elle ne sert plus, et le super administrateur le voit. Sauf si elle vient d'être remplacée.</summary>
    Task RefusedAsync(AiProvider provider, DateTimeOffset askedAt, CancellationToken stop);
}

/// <summary>Les clés du compte courant.</summary>
public sealed class AccountAiKeys(KiwibiDbContext db, TimeProvider clock) : IAiKeySource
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

/// <summary>Choisit les modèles d'un besoin, d'après les réglages et les clés confiées.</summary>
public sealed class AiRouter(IAiKeySource keys, AiSettings settings, AiKeySafe safe, IAiClients clients)
{
    /// <summary>Le préféré d'abord. Vide : ce besoin n'est couvert par aucune clé valable.</summary>
    public async Task<List<AiModel>> ModelsAsync(AiNeed need, CancellationToken stop)
    {
        var usable = await keys.UsableAsync(stop);
        return
        [
            .. from route in settings.Routes.GetValueOrDefault(need) ?? []
               let key = usable.TryGetValue(route.Provider, out var content) ? safe.Open(content) : null
               where key is not null && route.Model.Length > 0
               select new AiModel(route.Provider, route.Model, clients.Open(route.Provider, key, route.Model)),
        ];
    }

    public Task KeyRefusedAsync(AiProvider provider, DateTimeOffset askedAt, CancellationToken stop) => keys.RefusedAsync(provider, askedAt, stop);
}
