using System.Collections.Concurrent;
using System.Security.Cryptography;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Demo;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Privacy;
using Kiwibi.Core.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Sandbox;

/// <summary>
/// Les réglages communs avec le bac à sable (Kiwibi.Sandbox). Sans secret, Kiwibi ne crée aucun espace et son adresse
/// interne n'existe pas.
/// </summary>
public sealed class SandboxSettings
{
    /// <summary>Le même des deux côtés : il protège l'adresse interne et donne les clés des cartes (<see cref="DemoCards"/>).</summary>
    public string Secret { get; set; } = "";
    /// <summary>L'adresse du bac à sable, où revient le visiteur qui efface son espace depuis Kiwibi.</summary>
    public string Url { get; set; } = "";

    public bool IsSet => Secret.Length >= DemoCards.MinimumSecret;
}

/// <param name="ExpiresAt">L'heure à laquelle le bac à sable l'effacera.</param>
public sealed record SpaceCreated(Guid Account, DateTimeOffset ExpiresAt);

/// <summary>« Ma carte » d'un espace. <paramref name="Code"/> : null si Kiwibi n'a pas d'adresse pour les cartes (Kiwibi:Mqtt:DeviceUrl).</summary>
public sealed record MyCardView(string Id, string Key, string? Code);

/// <summary>
/// Les espaces du bac à sable, tels que le bac à sable les demande par l'adresse interne : création avec les quatre
/// cartes du compte de démonstration et « Ma carte », contenu de départ une fois les cartes décrites, ticket pour
/// entrer dans Kiwibi, effacement. Chaque espace est un compte « sandbox » à lui seul, avec un seul utilisateur, sans mot de passe.
/// </summary>
public sealed class SandboxSpaces(
    IServiceScopeFactory scopes, SandboxSettings settings, SandboxTickets tickets, TimeProvider clock, ILogger<SandboxSpaces> logger,
    IConfiguration configuration, IDeviceConnections connections, Infrastructure.Messaging.SandboxWatcher watcher)
{
    private string MailDomain => configuration["Kiwibi:Sandbox:MailDomain"] is { Length: > 0 } domain ? domain : AccountKinds.SandboxDomain;

    /// <summary>Null si le bac à sable est complet : autant d'espaces ouverts que la limite réglée dans l'administration.</summary>
    public async Task<SpaceCreated?> CreateAsync(string? language, CancellationToken stop)
    {
        var seed = DemoSeed.Default;
        language = language == "en" ? "en" : "fr";
        var now = clock.GetUtcNow();
        var account = new Account
        {
            Name = T("Mon espace d'essai").In(language), CreatedAt = now, Kind = AccountKind.Sandbox,
            // À la seconde : la base ne garde pas les fractions plus fines que la microseconde, le bac à sable compare.
            ExpiresAt = new DateTimeOffset((now + SandboxSpace.Lifetime).UtcTicks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero),
        };
        // L'adresse n'est celle de personne : rien n'y part (Kiwibi:Sandbox:MailDomain).
        var email = $"s-{account.Id:N}@{MailDomain}";
        var owner = new AppUser
        {
            Id = Guid.CreateVersion7(), DisplayName = T("Visiteur").In(language), Email = email, UserName = email,
            EmailConfirmed = true, CreatedAt = now, Language = language,
        };

        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<KiwibiDbContext>();
        var limits = await db.SandboxLimits.AsNoTracking().SingleAsync(stop);
        var open = await db.Accounts.IgnoreQueryFilters().CountAsync(a => a.Kind == AccountKind.Sandbox && a.ExpiresAt > now, stop);
        if (!limits.Values.Accepts(open)) return null;
        var current = services.GetRequiredService<CurrentAccount>();
        (current.Id, current.UserId, current.Role, current.Places, current.Kind) = (account.Id, owner.Id, MemberRole.SuperAdministrator, null, AccountKind.Sandbox);
        var secrets = services.GetRequiredService<IDeviceSecrets>();
        var cards = seed.Cards.ToDictionary(c => c.Profile, c => DemoCards.Id(settings.Secret, account.Id, c.Profile));
        var mine = MyCard(account.Id);

        await using (var transaction = await db.Database.BeginTransactionAsync(stop))
        {
            var created = await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(owner);
            if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
            db.Accounts.Add(account);
            db.Memberships.Add(new Membership { AccountId = account.Id, UserId = owner.Id, Role = MemberRole.SuperAdministrator, CreatedAt = now });
            var places = seed.Places.ToDictionary(p => p.Name, p => new Place { Name = p.Name, Latitude = p.Latitude, Longitude = p.Longitude, CreatedAt = now });
            db.Places.AddRange(places.Values);
            foreach (var card in seed.Cards)
                db.Devices.Add(new Device
                {
                    Id = cards[card.Profile], Name = card.Name, PlaceId = places[card.Place].Id, CreatedAt = now,
                    ProtectedSecret = secrets.Protect(DemoCards.Key(settings.Secret, account.Id, card.Profile)),
                });
            db.Devices.Add(new Device
            {
                Id = mine.Id, Name = T("Ma carte").In(language), PlaceId = places[seed.Places[0].Name].Id, CreatedAt = now,
                ProtectedSecret = secrets.Protect(mine.Key),
            });
            await db.SaveChangesAsync(stop);
            await transaction.CommitAsync(stop);
        }
        var access = services.GetRequiredService<IDeviceAccess>();
        foreach (var card in seed.Cards) await access.GrantAsync(cards[card.Profile], DemoCards.Key(settings.Secret, account.Id, card.Profile), stop);
        await access.GrantAsync(mine.Id, mine.Key, stop);
        await watcher.WatchAsync(mine.Id, stop);
        logger.LogInformation("Espace du bac à sable créé");
        return new SpaceCreated(account.Id, account.ExpiresAt.Value);
    }

    /// <summary>
    /// Règles, programmations, scénarios et favoris du compte de démonstration, une seule fois. Faux tant que les
    /// cartes ne se sont pas toutes décrites (le bac à sable redemande) ; null si l'espace n'existe pas.
    /// </summary>
    public async Task<bool?> SeedAsync(Guid space, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (await EnterAsync(services, space, stop) is not { } owner) return null;
        var db = services.GetRequiredService<KiwibiDbContext>();
        // « Ma carte » n'est décrite que si le visiteur y relie un programme : elle n'est pas attendue.
        var mine = MyCard(space).Id;
        if (await db.Devices.AnyAsync(d => d.Contract == null && d.Id != mine, stop)) return false;
        // Déjà fait : le bac à sable a pu redemander après une coupure.
        if (await db.AlertRules.AnyAsync(stop) || await db.Favorites.AnyAsync(stop)) return true;

        var seed = DemoSeed.Default;
        await DemoAccount.SeedAsync(services, seed, seed.Cards.ToDictionary(c => c.Profile, c => DemoCards.Id(settings.Secret, space, c.Profile)), logger, stop);
        // Le contenu de départ n'est pas une modification faite par le visiteur.
        await db.SettingChanges.Where(c => c.AccountId == space).ExecuteDeleteAsync(stop);
        return true;
    }

    /// <summary>Un code d'une minute, à usage unique, pour entrer dans Kiwibi au nom du visiteur. Null si l'espace n'existe pas.</summary>
    public async Task<string?> TicketAsync(Guid space, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await EnterAsync(scope.ServiceProvider, space, stop) is { } owner ? tickets.Issue(space, owner) : null;
    }

    /// <summary>Faux si l'espace n'existait déjà plus.</summary>
    public async Task<bool> DeleteAsync(Guid space, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (await EnterAsync(services, space, stop) is null) return false;
        await AccountEraser.EraseAsync(services.GetRequiredService<KiwibiDbContext>(), services.GetRequiredService<IDeviceAccess>(), space, stop);
        await watcher.ForgetAsync(MyCard(space).Id, stop);
        logger.LogInformation("Espace du bac à sable effacé");
        return true;
    }

    /// <summary>« Ma carte » de cet espace ; null si l'espace n'existe pas.</summary>
    public async Task<MyCardView?> MyCardAsync(Guid space, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (await EnterAsync(scope.ServiceProvider, space, stop) is null) return null;
        var (id, key) = MyCard(space);
        return new MyCardView(id, key, connections.CodeFor(id, key));
    }

    private (string Id, string Key) MyCard(Guid space) =>
        (DemoCards.Id(settings.Secret, space, DemoCards.MyCard), DemoCards.Key(settings.Secret, space, DemoCards.MyCard));

    /// <summary>Le compte courant devient l'espace (la base n'écrit que pour lui) ; son utilisateur, ou null.</summary>
    private static async Task<Guid?> EnterAsync(IServiceProvider services, Guid space, CancellationToken stop)
    {
        var db = services.GetRequiredService<KiwibiDbContext>();
        var owner = await db.Memberships.IgnoreQueryFilters()
            .Where(m => m.AccountId == space && m.Account!.Kind == AccountKind.Sandbox && m.Role == MemberRole.SuperAdministrator)
            .Select(m => (Guid?)m.UserId).FirstOrDefaultAsync(stop);
        if (owner is null) return null;
        var current = services.GetRequiredService<CurrentAccount>();
        (current.Id, current.UserId, current.Role, current.Places, current.Kind) = (space, owner.Value, MemberRole.SuperAdministrator, null, AccountKind.Sandbox);
        return owner;
    }
}

/// <summary>
/// Les codes « Ouvrir Kiwibi » : une minute, une seule fois. En mémoire : un seul serveur Kiwibi, et un code perdu à
/// un redémarrage se redemande d'un clic.
/// </summary>
public sealed class SandboxTickets(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, (Guid Space, Guid User, DateTimeOffset Until)> _open = new();

    public string Issue(Guid space, Guid user)
    {
        var now = clock.GetUtcNow();
        foreach (var (hash, ticket) in _open)
            if (ticket.Until <= now) _open.TryRemove(hash, out _);
        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _open[SessionService.Hash(code)] = (space, user, now + Lifetime);
        return code;
    }

    /// <summary>L'espace et son utilisateur ; null pour un code inconnu, déjà servi ou trop vieux.</summary>
    public (Guid Space, Guid User)? Take(string code) =>
        _open.TryRemove(SessionService.Hash(code), out var ticket) && ticket.Until > clock.GetUtcNow() ? (ticket.Space, ticket.User) : null;
}

/// <summary>Le visiteur arrive du bac à sable avec un code : il reçoit une session sur son espace, jusqu'à la fin de celui-ci.</summary>
[Anonymous]
public sealed record EnterSandbox(string? Code);

public sealed class EnterSandboxHandler(KiwibiDbContext db, SandboxTickets tickets, SessionService sessions, CurrentAccount current, TimeProvider clock)
    : ICommandHandler<EnterSandbox, SignInOutcome>
{
    private static readonly Error Refused =
        new(ErrorKind.Unauthorized, T("Ce lien n'est plus valable : revenez au bac à sable et cliquez de nouveau sur « Ouvrir Kiwibi »."));

    public async Task<Result<SignInOutcome>> HandleAsync(EnterSandbox command, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(command.Code) || tickets.Take(command.Code) is not { } ticket) return Refused;
        var (space, user) = ticket;
        var end = await db.Accounts.IgnoreQueryFilters().Where(a => a.Id == space && a.Kind == AccountKind.Sandbox)
            .Select(a => a.ExpiresAt).FirstOrDefaultAsync(stop);
        if (end is not { } until || until <= clock.GetUtcNow()) return Refused;
        current.Id = space;
        var tokens = await sessions.OpenForSandboxAsync(user, until, stop);
        await db.SaveChangesAsync(stop);
        return new SignInOutcome(tokens, null);
    }
}
