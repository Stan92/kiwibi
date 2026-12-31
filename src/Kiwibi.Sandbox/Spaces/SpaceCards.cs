using System.Collections.Concurrent;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Demo;
using Kiwibi.Sandbox.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Sandbox.Spaces;

/// <summary>Ce qu'on fait à une carte « comme si on la touchait ».</summary>
public enum Touch { Unplug, Plug, Restart, Crash }

/// <summary>
/// Fait vivre les quatre cartes virtuelles de chaque espace ouvert, en mémoire, comme le conteneur de démonstration le
/// fait pour le compte de démonstration. Au démarrage, reprend les espaces gardés en base. Une fois les cartes
/// décrites, demande à Kiwibi le contenu de départ de l'espace (règles, programmation, scénario, favoris).
/// Chaque changement d'une carte (ordre reçu, mesures, liaison) est annoncé à la page de l'espace, qui relit ses fiches.
/// </summary>
public sealed class SpaceCards(
    SandboxOptions options, IServiceScopeFactory scopes, IHostApplicationLifetime life, IHubContext<SpaceHub> hub, MyCards mine, ILogger<SpaceCards> logger)
    : BackgroundService
{
    private static readonly Dictionary<string, DemoProfile> Profiles = DemoSeed.Default.Cards.ToDictionary(
        c => c.Profile, c => DemoProfile.Read(Path.Combine(AppContext.BaseDirectory, "profiles", $"{c.Profile}.json")));

    /// <summary>Le contenu de départ attend que Kiwibi ait lu le contrat de chaque carte : quelques secondes.</summary>
    private static readonly TimeSpan SeedPause = TimeSpan.FromSeconds(2);
    private const int QuickSeeds = 15;

    private readonly ConcurrentDictionary<Guid, Running> _spaces = new();

    private TimeSpan Every => TimeSpan.FromSeconds(Math.Max(5, options.IntervalSeconds));

    /// <summary>Ses cartes, dans l'ordre du contenu de départ ; vide pour un espace qui ne tourne pas.</summary>
    public IReadOnlyList<CardView> Of(Guid space) => _spaces.TryGetValue(space, out var running)
        ? running.Cards.Select(c => CardSheets.Of(c.Profile, c.Card)).ToList() : [];

    /// <summary>Une carte de l'espace, ou null s'il ne tourne pas ou ne l'a pas.</summary>
    public DemoCard? Find(Guid space, string profile) =>
        _spaces.TryGetValue(space, out var running) ? running.Cards.FirstOrDefault(c => c.Profile == profile).Card : null;

    /// <summary>Fait arriver un événement de son contrat ; faux s'il ne le connaît pas.</summary>
    public async Task<bool> HappenAsync(Guid space, DemoCard card, string type)
    {
        if (!card.IsConnected || !card.Contract.Signals.Any(s => s.Kind == SignalKind.Event && s.Code == type)) return false;
        await card.HappenAsync(type);
        await NotifyAsync(space);
        return true;
    }

    /// <summary>Change une mesure ; faux si la carte ne la mesure pas.</summary>
    public async Task<bool> SetAsync(Guid space, DemoCard card, string code, double value, CancellationToken stop)
    {
        if (!card.Profile.Measures.Any(m => m.Code == code)) return false;
        await card.SetAsync(code, value, stop);
        await NotifyAsync(space);
        return true;
    }

    /// <summary>Débrancher, rebrancher, redémarrer, planter. Un redémarrage prend quelques secondes : il se finit seul.</summary>
    public async Task TouchAsync(Guid space, DemoCard card, Touch touch)
    {
        var stop = life.ApplicationStopping;
        switch (touch)
        {
            case Touch.Unplug: await card.UnplugAsync(); break;
            case Touch.Plug: await card.PlugAsync(stop); break;
            default:
                // Appelé ici, pas dans une autre tâche : la carte se dit « en redémarrage » avant la réponse, et la
                // fiche relue aussitôt le montre. Le retour se finit seul.
                _ = FinishAsync(space, card.RestartAsync(touch == Touch.Crash ? "crash" : "software", stop));
                break;
        }
        await NotifyAsync(space);
    }

    private async Task FinishAsync(Guid space, Task restart)
    {
        try { await restart; }
        catch (Exception e) when (e is not OperationCanceledException) { logger.LogDebug("Retour d'une carte : {Reason}", e.Message); }
        catch (OperationCanceledException) { return; }
        await NotifyAsync(space);
    }

    /// <summary>Dit à la page de l'espace, si elle est ouverte, de relire ses fiches.</summary>
    private Task NotifyAsync(Guid space) => hub.Clients.Group(SpaceHub.Group(space)).SendAsync("changed", life.ApplicationStopping);

    /// <summary>Relie ses cartes tout de suite, sans attendre le tour suivant.</summary>
    public void Start(Space space)
    {
        var stop = life.ApplicationStopping;
        var running = new Running(space.Id, space.SeededAt is not null, [.. DemoSeed.Default.Cards.Select(c => (c.Profile, new DemoCard(
            c.Name, Profiles[c.Profile], DemoCards.Id(options.Secret, space.Id, c.Profile), DemoCards.Key(options.Secret, space.Id, c.Profile),
            options.Broker, text => logger.LogDebug("{Text}", text))))]);
        if (!_spaces.TryAdd(space.Id, running))
        {
            _ = running.DisposeAsync().AsTask();
            return;
        }
        foreach (var (_, card) in running.Cards) card.Changed += () => _ = NotifyAsync(space.Id);
        _ = mine.WatchAsync(space.Id, stop);
        _ = Task.Run(() => FirstStepsAsync(running, stop), stop);
    }

    public async Task StopAsync(Guid space)
    {
        if (_spaces.TryRemove(space, out var running)) await running.DisposeAsync();
        await mine.ForgetAsync(space);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SandboxDbContext>();
            foreach (var space in await db.Spaces.AsNoTracking().ToListAsync(stoppingToken)) Start(space);
        }
        try
        {
            while (true)
            {
                await Task.Delay(Every, stoppingToken);
                await Task.WhenAll(_spaces.Values.Select(r => TickAsync(r, stoppingToken)));
                foreach (var running in _spaces.Values.Where(r => !r.Seeded)) await SeedAsync(running, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            foreach (var running in _spaces.Values) await running.DisposeAsync();
            _spaces.Clear();
        }
    }

    private async Task FirstStepsAsync(Running running, CancellationToken stop)
    {
        try
        {
            await TickAsync(running, stop);
            for (var i = 0; i < QuickSeeds && !running.Seeded && _spaces.ContainsKey(running.Space); i++)
            {
                await Task.Delay(SeedPause, stop);
                await SeedAsync(running, stop);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task TickAsync(Running running, CancellationToken stop)
    {
        if (!await running.Turn.WaitAsync(0, stop)) return;   // le tour précédent n'est pas fini
        try { await Task.WhenAll(running.Cards.Select(c => c.Card.TickAsync(Every, Random.Shared, stop))); }
        finally { running.Turn.Release(); }
        await NotifyAsync(running.Space);
    }

    private async Task SeedAsync(Running running, CancellationToken stop)
    {
        if (!running.Cards.All(c => c.Card.IsConnected)) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (!await scope.ServiceProvider.GetRequiredService<KiwibiLink>().SeedAsync(running.Space, stop)) return;
            await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().Spaces.Where(s => s.Id == running.Space)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.SeededAt, DateTimeOffset.UtcNow), stop);
            running.Seeded = true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning("Contenu de départ d'un espace remis à plus tard : {Reason}", e.Message);
        }
    }

    private sealed class Running(Guid space, bool seeded, List<(string Profile, DemoCard Card)> cards) : IAsyncDisposable
    {
        public Guid Space => space;
        public bool Seeded { get; set; } = seeded;
        public List<(string Profile, DemoCard Card)> Cards => cards;
        /// <summary>Un seul tour à la fois pour les cartes d'un espace.</summary>
        public SemaphoreSlim Turn { get; } = new(1, 1);

        public async ValueTask DisposeAsync()
        {
            // Après le tour en cours, s'il y en a un.
            await Turn.WaitAsync(TimeSpan.FromSeconds(15));
            foreach (var (_, card) in cards) await card.DisposeAsync();
        }
    }
}
