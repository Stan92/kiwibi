using System.Net.Http.Json;
using Kiwibi.Application;
using Kiwibi.Application.Demo;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Le compte de démonstration : son contenu de départ et les clés de ses cartes, sans réseau ni base.</summary>
public class DemoSeedTests
{
    private const string Secret = "un-secret-d-essai-assez-long-pour-les-cartes";

    private static DemoProfile Profile(string name) => DemoProfile.Read(Path.Combine(AppContext.BaseDirectory, "profiles", $"{name}.json"));
    private static DeviceContract Contract(string name) => DeviceContract.FromJson(Profile(name).Contract.GetRawText());

    [Fact]
    public void Les_cartes_ont_toujours_le_meme_identifiant_et_la_meme_cle_pour_un_meme_secret()
    {
        var ids = DemoSeed.Default.Cards.Select(c => DemoCards.Id(Secret, c.Profile)).ToList();
        Assert.All(ids, id => Assert.True(DeviceId.IsValid(id), id));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(ids, DemoSeed.Default.Cards.Select(c => DemoCards.Id(Secret, c.Profile)));
        var key = DemoCards.Key(Secret, "ronde");
        Assert.Equal(DeviceKey.Length, key.Length);
        Assert.Equal(key, DemoCards.Key(Secret, "ronde"));
        Assert.NotEqual(key, DemoCards.Key(Secret + "!", "ronde"));
        Assert.NotEqual(DemoCards.Id(Secret, "ronde"), DemoCards.Id(Secret + "!", "ronde"));
        Assert.Throws<ArgumentException>(() => DemoCards.Id("trop-court", "ronde"));
    }

    [Fact]
    public void Le_contenu_de_depart_ne_parle_que_de_ce_que_les_cartes_annoncent()
    {
        var seed = DemoSeed.Default;
        var places = seed.Places.Select(p => p.Name).ToHashSet();
        Assert.All(seed.Cards, c => Assert.Contains(c.Place, places));
        var contracts = seed.Cards.ToDictionary(c => c.Profile, c => Contract(c.Profile));
        bool Orders(string card, string type) => contracts[card].Orders.Any(o => o.Code == type);
        bool Signals(string card, string? signal) => contracts[card].Signals.Any(s => s.Code == signal);

        Assert.All(seed.Rules, r =>
        {
            Assert.True((r.Place is null) != (r.Card is null), r.Name);
            if (r.Place is not null) Assert.Contains(r.Place, places);
            if (r.Card is not null && r.Signal is not null) Assert.True(Signals(r.Card, r.Signal), r.Name);
        });
        Assert.All(seed.Schedules, s => Assert.True(Orders(s.Card, s.Type), s.Type));
        Assert.All(seed.Scenarios, s =>
        {
            Assert.True(Signals(s.Card, s.Signal), s.Name);
            Assert.All(s.Steps, step => Assert.True(step.Message is not null || Orders(step.Card!, step.Type!), step.Type));
        });
        Assert.All(seed.Favorites, f => Assert.True(Orders(f.Card, f.Type), f.Type));
    }

    [Theory]
    // Avant 4 h : le jour même ; après : le lendemain. Hiver UTC+1, été UTC+2.
    [InlineData("2026-12-26T02:00:00Z", "2026-12-26T03:00:00Z")]
    [InlineData("2026-12-26T03:00:00Z", "2026-12-27T03:00:00Z")]
    [InlineData("2026-07-01T12:00:00Z", "2026-07-02T02:00:00Z")]
    // Nuit du passage à l'heure d'été (29/03/2026) et à l'heure d'hiver (25/10/2026).
    [InlineData("2026-03-28T12:00:00Z", "2026-03-29T02:00:00Z")]
    [InlineData("2026-10-24T12:00:00Z", "2026-10-25T03:00:00Z")]
    public void La_remise_a_zero_suit_l_heure_de_Paris(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), DemoKeeper.NextReset(DateTimeOffset.Parse(now), new TimeOnly(4, 0)));
}

/// <summary>Une remise à zéro dans la vraie base : tout revient à l'état de départ, les cartes gardent leur identifiant et leur clé.</summary>
[Collection(nameof(CloudCollection))]
public class DemoAccountTests(CloudFixture cloud)
{
    private readonly Notes _log = new();

    /// <summary>Ce que la remise à zéro a sauté, pour le dire si un essai échoue.</summary>
    private sealed class Notes : Microsoft.Extensions.Logging.ILogger<DemoAccount>
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Lines = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) =>
            Lines.Enqueue(format(state, e));
        public override string ToString() => string.Join(" | ", Lines);
    }

    [Fact]
    public async Task Sans_connexion_on_ne_voit_que_l_etat_et_les_mesures_des_cartes_de_depart()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        await cloud.NewUserAsync(email);
        var account = await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.User!.Email == email).Select(m => m.AccountId).SingleAsync());
        var settings = new DemoSettings { Owner = email, Secret = $"secret-d-essai-{Guid.NewGuid():N}" };
        var scopes = cloud.Services.GetRequiredService<IServiceScopeFactory>();
        await new DemoAccount(scopes, settings, TimeProvider.System, _log).ResetAsync(account, CancellationToken.None);
        async Task MeasureAsync(string profile, string metric, double value, bool online)
        {
            var id = DemoCards.Id(settings.Secret, profile);
            await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "LatestValues" ("AccountId", "DeviceId", "Metric", "Value", "At") VALUES ({account}, {id}, {metric}, {value}, now())"""));
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Online, online)));
        }
        await MeasureAsync("compagnon", "temperature", 21.4, online: true);
        await MeasureAsync("ronde", "battery", 80, online: false);

        var cards = (await new DemoShowcase(scopes, settings, TimeProvider.System).ReadAsync(CancellationToken.None)).ToDictionary(c => c.Card);
        Assert.Equal(DemoSeed.Default.Cards.Select(c => c.Profile).Order(), cards.Keys.Order());
        Assert.True(cards["compagnon"].Online);
        Assert.Equal(21.4, cards["compagnon"].Measures["temperature"]);
        Assert.Empty(cards["ronde"].Measures);   // une carte hors ligne ne mesure plus rien
        // Sans compte de démonstration réglé, il n'y a rien à montrer.
        Assert.Equal(System.Net.HttpStatusCode.NoContent, (await cloud.CreateClient().GetAsync("/api/showcase")).StatusCode);
    }

    [Fact]
    public async Task Une_remise_a_zero_efface_ce_qui_a_ete_fait_et_recree_le_contenu_de_depart()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var account = await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.User!.Email == email).Select(m => m.AccountId).SingleAsync());
        await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().Where(a => a.Id == account)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Kind, AccountKind.Demo)));
        var settings = new DemoSettings { Owner = email, Secret = $"secret-d-essai-{Guid.NewGuid():N}" };
        var demo = new DemoAccount(cloud.Services.GetRequiredService<IServiceScopeFactory>(), settings, TimeProvider.System, _log);
        var ids = DemoSeed.Default.Cards.ToDictionary(c => c.Profile, c => DemoCards.Id(settings.Secret, c.Profile));

        await demo.ResetAsync(account, CancellationToken.None);
        var (places, devices) = await ContentAsync(account);
        Assert.Equal(["Bureau", "Maison"], places);
        Assert.Equal(ids.Values.Order(), devices.Select(d => d.Id).Order());
        var secrets = devices.ToDictionary(d => d.Id, d => d.ProtectedSecret);

        // Les cartes se relient et se décrivent (contrat, ordres annoncés) : le reste du contenu de départ (règles, programmation, scénario, favoris) devient possible.
        foreach (var (profile, id) in ids)
        {
            var contract = DeviceContract.FromJson(DemoProfile.Read(Path.Combine(AppContext.BaseDirectory, "profiles", $"{profile}.json")).Contract.GetRawText());
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Contract, contract).SetProperty(d => d.ContractAt, DateTimeOffset.UtcNow)
                    .SetProperty(d => d.Capabilities, contract.Orders.Select(o => o.Code).ToArray())));
        }
        // Un visiteur passe : il renomme une carte, ajoute un lieu et une carte.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == ids["ronde"]).ExecuteUpdateAsync(s => s.SetProperty(d => d.Name, "Renommée")));
        var extra = await (await user.PostAsJsonAsync("/api/places", new { name = "Garage" })).Content.ReadFromJsonAsync<IdView>();
        Assert.True((await user.PostAsJsonAsync("/api/devices", new { name = "En plus", placeId = extra!.Id, position = (object?)null })).IsSuccessStatusCode);

        await demo.ResetAsync(account, CancellationToken.None);
        (places, devices) = await ContentAsync(account);
        Assert.Equal(["Bureau", "Maison"], places);
        Assert.Equal(ids.Values.Order(), devices.Select(d => d.Id).Order());
        Assert.Equal("Montre", devices.Single(d => d.Id == ids["ronde"]).Name);
        Assert.All(devices, d => Assert.Equal(secrets[d.Id], d.ProtectedSecret));
        Assert.All(devices, d => Assert.NotNull(d.Contract));

        var seed = DemoSeed.Default;
        Assert.True(!_log.Lines.Skip(seed.Schedules.Length + seed.Scenarios.Length + seed.Favorites.Length).Any(l => l.Contains("sauté")), string.Join("\n", _log.Lines));
        Assert.Equal(seed.Rules.Length, await Count(db => db.AlertRules.IgnoreQueryFilters().CountAsync(r => r.AccountId == account)));
        Assert.Equal(seed.Schedules.Length, await Count(db => db.Schedules.IgnoreQueryFilters().CountAsync(r => r.AccountId == account)));
        Assert.Equal(seed.Scenarios.Length, await Count(db => db.Scenarios.IgnoreQueryFilters().CountAsync(r => r.AccountId == account)));
        Assert.Equal(seed.Favorites.Length, await Count(db => db.Favorites.IgnoreQueryFilters().CountAsync(r => r.AccountId == account)));
        // Le contenu de départ n'est pas noté dans l'historique des réglages.
        Assert.Equal(0, await Count(db => db.SettingChanges.IgnoreQueryFilters().CountAsync(c => c.AccountId == account)));
        // Une seconde remise ne double rien.
        await demo.ResetAsync(account, CancellationToken.None);
        Assert.Equal(seed.Rules.Length, await Count(db => db.AlertRules.IgnoreQueryFilters().CountAsync(r => r.AccountId == account)));
    }

    private sealed record IdView(Guid Id);

    private Task<int> Count(Func<KiwibiDbContext, Task<int>> query) => cloud.QueryAsync(query);

    private async Task<(List<string> Places, List<Kiwibi.Application.Domain.Device> Devices)> ContentAsync(Guid account) => (
        await cloud.QueryAsync(db => db.Places.IgnoreQueryFilters().Where(p => p.AccountId == account).Select(p => p.Name).OrderBy(n => n).ToListAsync()),
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().AsNoTracking().Where(d => d.AccountId == account).ToListAsync()));
}
