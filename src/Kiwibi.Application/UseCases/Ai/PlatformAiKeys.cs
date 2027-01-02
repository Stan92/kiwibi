using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Les clés de la plateforme, confiées par l'administration.</summary>
public sealed class PlatformKeys(KiwibiDbContext db, TimeProvider clock) : IAiKeySource
{
    public Task<Dictionary<AiProvider, byte[]>> UsableAsync(CancellationToken stop) =>
        db.PlatformAiKeys.AsNoTracking().Where(k => k.RefusedAt == null).ToDictionaryAsync(k => k.Provider, k => k.Content, stop);

    public async Task RefusedAsync(AiProvider provider, DateTimeOffset askedAt, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        await db.PlatformAiKeys.Where(k => k.Provider == provider && k.SetAt < askedAt)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.RefusedAt, now), stop);
    }
}

/// <summary>
/// Les clés d'un compte client sont les siennes. Un espace d'essai n'a que celles de la plateforme ; le compte de
/// démonstration les siennes s'il en a, sinon celles de la plateforme. Choisi à chaque appel : le compte courant n'est
/// connu qu'une fois la demande ouverte.
/// </summary>
public sealed class RoutedAiKeys(CurrentAccount current, AccountAiKeys account, PlatformKeys platform) : IAiKeySource
{
    public async Task<Dictionary<AiProvider, byte[]>> UsableAsync(CancellationToken stop) => current.Kind switch
    {
        AccountKind.Sandbox => await platform.UsableAsync(stop),
        AccountKind.Demo when await account.UsableAsync(stop) is { Count: > 0 } own => own,
        AccountKind.Demo => await platform.UsableAsync(stop),
        _ => await account.UsableAsync(stop),
    };

    public async Task<OwnAiAccess?> OwnAsync(CancellationToken stop) => current.Kind == AccountKind.Sandbox ? null : await account.OwnAsync(stop);

    public async Task RefusedAsync(AiProvider provider, DateTimeOffset askedAt, CancellationToken stop)
    {
        if (provider == AiProvider.Own || current.Kind == AccountKind.Customer || (await account.UsableAsync(stop)).ContainsKey(provider))
            await account.RefusedAsync(provider, askedAt, stop);
        else await platform.RefusedAsync(provider, askedAt, stop);
    }
}

/// <summary>L'administration confie sa clé d'un service (ou la retire) : Kiwibi la chiffre avec ses propres clés.</summary>
public sealed class PlatformKeyDesk(KiwibiDbContext db, AiKeySafe safe, TimeProvider clock)
{
    public async Task KeepAsync(AiProvider provider, string key, CancellationToken stop)
    {
        var known = await db.PlatformAiKeys.SingleOrDefaultAsync(k => k.Provider == provider, stop);
        if (known is null) db.PlatformAiKeys.Add(known = new PlatformAiKey { Provider = provider, Content = [], Hint = "" });
        (known.Content, known.Hint, known.SetAt, known.RefusedAt) = (safe.Close(key), AiKeys.Hint(key), clock.GetUtcNow(), null);
        await db.SaveChangesAsync(stop);
    }

    public Task DropAsync(AiProvider provider, CancellationToken stop) =>
        db.PlatformAiKeys.Where(k => k.Provider == provider).ExecuteDeleteAsync(stop);
}
