using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Demo;

/// <param name="Card">Son profil : « compagnon », « ronde »…</param>
/// <param name="Measures">Ses dernières mesures, par code ; vide si elle est hors ligne.</param>
public sealed record ShowcaseCard(string Card, bool Online, IReadOnlyDictionary<string, double> Measures);

/// <summary>
/// Ce que chacun peut voir du compte de démonstration : l'état et les mesures de ses cartes de départ, et
/// rien de ce qu'un visiteur a pu y écrire (noms, autres cartes). Gardé en mémoire : dix visiteurs ne font qu'une lecture.
/// </summary>
public sealed class DemoShowcase(IServiceScopeFactory scopes, DemoSettings settings, TimeProvider clock)
{
    private static readonly TimeSpan Kept = TimeSpan.FromSeconds(20);
    private readonly SemaphoreSlim _reading = new(1);
    private (DateTimeOffset At, IReadOnlyList<ShowcaseCard> Cards)? _last;

    public async Task<IReadOnlyList<ShowcaseCard>> ReadAsync(CancellationToken stop)
    {
        if (Fresh() is { } kept) return kept;
        await _reading.WaitAsync(stop);
        try
        {
            if (Fresh() is { } justRead) return justRead;
            var cards = DemoSeed.Default.Cards.ToDictionary(c => DemoCards.Id(settings.Secret, c.Profile), c => c.Profile);
            await using var scope = scopes.CreateAsyncScope();
            var ids = cards.Keys.ToArray();
            // Personne n'est connecté : le filtre du compte courant est levé, pour ces cartes seulement.
            var devices = await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Devices.IgnoreQueryFilters().AsNoTracking()
                .Where(d => ids.Contains(d.Id) && d.DeletedAt == null)
                .Select(d => new { d.Id, d.Online, Latest = d.Latest.Select(l => new { l.Metric, l.Value }).ToList() }).ToListAsync(stop);
            IReadOnlyList<ShowcaseCard> read = [.. devices.Select(d => new ShowcaseCard(cards[d.Id], d.Online,
                d.Online ? d.Latest.ToDictionary(l => l.Metric, l => l.Value) : [])).OrderBy(c => c.Card)];
            _last = (clock.GetUtcNow(), read);
            return read;
        }
        finally { _reading.Release(); }
    }

    private IReadOnlyList<ShowcaseCard>? Fresh() => _last is { } last && clock.GetUtcNow() - last.At < Kept ? last.Cards : null;
}
