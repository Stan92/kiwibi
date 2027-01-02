using Kiwibi.Application.Alerts;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Favorites;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Schedules;
using Kiwibi.Application.Users;
using Kiwibi.Core.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Demo;

/// <summary>Les réglages du compte de démonstration. Sans propriétaire ni secret, il n'y en a pas.</summary>
public sealed class DemoSettings
{
    /// <summary>L'adresse de la personne qui présente Kiwibi : une adresse à part, qui n'a pas déjà un compte.</summary>
    public string Owner { get; set; } = "";
    /// <summary>Commun avec le conteneur des cartes de démonstration (<see cref="DemoCards"/>).</summary>
    public string Secret { get; set; } = "";
    /// <summary>L'heure de la remise à zéro, heure de Paris.</summary>
    public TimeOnly ResetAt { get; set; } = new(4, 0);

    public bool IsSet => Owner.Length > 0 && Secret.Length >= DemoCards.MinimumSecret;
}

/// <summary>
/// Le compte de démonstration : créé une fois, puis remis dans son état de départ (<see cref="DemoSeed"/>). Les cartes
/// gardent leur identifiant, leur clé et ce qu'elles ont annoncé d'elles-mêmes : celles qui tournent ne voient rien.
/// </summary>
public sealed class DemoAccount(IServiceScopeFactory scopes, DemoSettings settings, TimeProvider clock, ILogger<DemoAccount> logger)
{
    private readonly SemaphoreSlim _running = new(1, 1);

    /// <summary>Le compte, créé s'il n'existe pas encore. Null si l'adresse du propriétaire sert déjà ailleurs.</summary>
    public async Task<Guid?> EnsureAsync(CancellationToken stop)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
            if (await db.Accounts.IgnoreQueryFilters().Where(a => a.Kind == AccountKind.Demo).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(stop) is { } found)
                return found;
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            if (await users.FindByEmailAsync(settings.Owner) is not null)
            {
                logger.LogError("Compte de démonstration non créé : l'adresse de Kiwibi:Demo:Owner a déjà un compte. Choisissez-en une autre.");
                return null;
            }
            var now = clock.GetUtcNow();
            var owner = new AppUser
            {
                Id = Guid.CreateVersion7(), DisplayName = DemoSeed.Default.Name, Email = settings.Owner, UserName = settings.Owner,
                EmailConfirmed = true, CreatedAt = now, Language = "fr",
            };
            var account = new Account { Name = DemoSeed.Default.Name, CreatedAt = now, Kind = AccountKind.Demo };
            await using var transaction = await db.Database.BeginTransactionAsync(stop);
            var created = await users.CreateAsync(owner);
            if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
            db.Accounts.Add(account);
            db.Memberships.Add(new Membership { AccountId = account.Id, UserId = owner.Id, Role = MemberRole.SuperAdministrator, CreatedAt = now });
            await db.SaveChangesAsync(stop);
            await transaction.CommitAsync(stop);
            logger.LogInformation("Compte de démonstration créé");

            var current = scope.ServiceProvider.GetRequiredService<CurrentAccount>();
            (current.Id, current.UserId, current.Role, current.Kind) = (account.Id, owner.Id, MemberRole.SuperAdministrator, AccountKind.Demo);
            var invitation = await scope.ServiceProvider.GetRequiredService<Invitations>().CreateAsync(owner, stop);
            if (invitation.Sent) logger.LogInformation("Invitation du compte de démonstration envoyée à son propriétaire");
            else logger.LogWarning("Pas d'e-mail : le propriétaire du compte de démonstration choisira son mot de passe par /invitation#{Token}", invitation.Token);
            await ResetAsync(account.Id, stop);
            return account.Id;
        }
    }

    /// <summary>Efface tout ce qui a été fait dans le compte, puis recrée son contenu de départ. Une remise à la fois.</summary>
    public async Task ResetAsync(Guid account, CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try { await RunAsync(account, stop); }
        finally { _running.Release(); }
    }

    private async Task RunAsync(Guid account, CancellationToken stop)
    {
        var seed = DemoSeed.Default;
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<KiwibiDbContext>();
        var owner = await db.Memberships.IgnoreQueryFilters()
            .Where(m => m.AccountId == account && m.Role == MemberRole.SuperAdministrator).OrderBy(m => m.CreatedAt).Select(m => m.UserId).FirstAsync(stop);
        var current = services.GetRequiredService<CurrentAccount>();
        (current.Id, current.UserId, current.Role, current.Places, current.Kind) = (account, owner, MemberRole.SuperAdministrator, null, AccountKind.Demo);
        db.ShowTrash = true;

        var cards = seed.Cards.ToDictionary(c => c.Profile, c => DemoCards.Id(settings.Secret, c.Profile));
        var kept = cards.Values.ToArray();
        // Les cartes ajoutées pendant une présentation perdent leur accès d'abord : si Mosquitto ne répond pas, rien n'est effacé.
        var access = services.GetRequiredService<IDeviceAccess>();
        foreach (var other in await db.Devices.Where(d => !kept.Contains(d.Id)).Select(d => d.Id).ToListAsync(stop))
            await access.RevokeAsync(other, stop);
        var missing = kept.Except(await db.Devices.Where(d => kept.Contains(d.Id)).Select(d => d.Id).ToListAsync(stop)).ToHashSet();

        var now = clock.GetUtcNow();
        await using (var transaction = await db.Database.BeginTransactionAsync(stop))
        {
            await EraseAsync(db, account, kept, stop);
            var places = seed.Places.ToDictionary(p => p.Name, p => new Place { Name = p.Name, Latitude = p.Latitude, Longitude = p.Longitude, CreatedAt = now });
            db.Places.AddRange(places.Values);
            await db.SaveChangesAsync(stop);

            var secrets = services.GetRequiredService<IDeviceSecrets>();
            foreach (var card in seed.Cards)
            {
                var id = cards[card.Profile];
                var device = await db.Devices.SingleOrDefaultAsync(d => d.Id == id, stop);
                if (device is null)
                {
                    device = new Device
                    {
                        Id = id, Name = card.Name, PlaceId = places[card.Place].Id, CreatedAt = now,
                        ProtectedSecret = secrets.Protect(DemoCards.Key(settings.Secret, card.Profile)),
                    };
                    db.Devices.Add(device);
                }
                // Ce que les visiteurs ont pu changer revient à l'état de départ ; ce que la carte a annoncé reste.
                (device.Name, device.PlaceId, device.Latitude, device.Longitude, device.ForAssistant) = (card.Name, places[card.Place].Id, null, null, true);
                (device.DeletedAt, device.DeletedBy, device.TrashWarnedAt, device.Category) = (null, null, null, null);
                (device.AboutAccepted, device.Closed, device.Abouts) = (null, [], []);
            }
            await db.SaveChangesAsync(stop);
            await db.Places.Where(p => p.AccountId == account && !places.Values.Select(n => n.Id).Contains(p.Id)).ExecuteDeleteAsync(stop);
            await transaction.CommitAsync(stop);
        }
        foreach (var profile in seed.Cards.Select(c => c.Profile).Where(p => missing.Contains(cards[p])))
            await access.GrantAsync(cards[profile], DemoCards.Key(settings.Secret, profile), stop);

        await SeedAsync(services, seed, cards, logger, stop);
        // Le contenu de départ n'est pas une modification faite par quelqu'un.
        await db.SettingChanges.Where(c => c.AccountId == account).ExecuteDeleteAsync(stop);
        await SupportSignal.NotifyAsync(db.Database, [account.ToString()], stop);
        logger.LogInformation("Compte de démonstration remis à zéro");
    }

    /// <summary>
    /// Tout ce que le compte contient, sauf son super administrateur, ses clés d'IA et leur usage du mois (le plafond ne
    /// se remet pas à zéro), et les cartes de départ : les invités sont retirés. Les enfants avant leurs parents.
    /// </summary>
    internal static async Task EraseAsync(KiwibiDbContext db, Guid account, string[] kept, CancellationToken stop)
    {
        // Le filtre du compte courant s'y ajoute : chaque effacement nomme aussi le compte, au cas où une table n'en aurait pas.
        Task<int> Erase<T>(IQueryable<T> rows) where T : class, IAccountOwned => rows.Where(r => r.AccountId == account).ExecuteDeleteAsync(stop);

        await Erase(db.Questions);
        await Erase(db.ScenarioRuns);
        await Erase(db.ScheduleRuns);
        await Erase(db.Favorites);
        await Erase(db.PersonalHomes);
        await Erase(db.ModeChanges);
        await Erase(db.PlaceModes);
        await Erase(db.Scenarios);
        await Erase(db.Schedules);
        await Erase(db.Alerts);
        await Erase(db.Outages);
        await Erase(db.OpenFaults);
        await Erase(db.Faults);
        await Erase(db.FaultCursors);
        await Erase(db.AlertRules);
        await Erase(db.AiProposals);
        await Erase(db.AiMessages);
        await Erase(db.AiConversations);
        await Erase(db.Commands);
        await Erase(db.Photos);
        await Erase(db.Events);
        await Erase(db.ElementChanges);
        await Erase(db.Measurements);
        await Erase(db.LatestValues);
        await Erase(db.LateReadings);
        await Erase(db.ReadingHours);
        await Erase(db.UsualRanges);
        await Erase(db.UnusualValues);
        await Erase(db.HelpMessages);
        await Erase(db.HelpThreads);
        await Erase(db.SupportGrantEvents);
        await Erase(db.SupportGrants);
        await Erase(db.Webhooks);
        await Erase(db.DataKeys);
        var walls = await db.WallScreens.Select(w => w.UserId).ToListAsync(stop);
        await Erase(db.WallScreens);
        await db.Users.Where(u => walls.Contains(u.Id)).ExecuteDeleteAsync(stop);
        var passes = await db.Passes.Select(p => p.UserId).ToListAsync(stop);
        await Erase(db.Passes);
        await db.Users.Where(u => passes.Contains(u.Id)).ExecuteDeleteAsync(stop);
        await Erase(db.SettingChanges);
        await Erase(db.PlaceAccess);
        await Erase(db.Rooms);
        await Erase(db.Devices.Where(d => !kept.Contains(d.Id)));
        await Erase(db.Sensors);
        // Les lieux partent après le déplacement des cartes de départ vers les nouveaux (un lieu occupé ne s'efface pas).
        var members = db.Memberships.Where(m => m.AccountId == account && m.Role != MemberRole.SuperAdministrator);
        var invited = await members.Select(m => m.UserId).ToListAsync(stop);
        await members.ExecuteDeleteAsync(stop);
        await db.Users.Where(u => invited.Contains(u.Id) && !db.Memberships.IgnoreQueryFilters().Any(m => m.UserId == u.Id)).ExecuteDeleteAsync(stop);
    }

    /// <summary>
    /// Règles, programmations, scénarios et favoris, par les mêmes cas d'usage qu'à l'écran : ce qu'une carte n'a pas
    /// encore annoncé (première fois, carte pas encore reliée) est sauté, et le sera jusqu'à la remise suivante. Aussi
    /// pour les espaces du bac à sable, une fois leurs cartes décrites.
    /// </summary>
    internal static async Task SeedAsync(IServiceProvider services, DemoSeed seed, Dictionary<string, string> cards, ILogger logger, CancellationToken stop)
    {
        var db = services.GetRequiredService<KiwibiDbContext>();
        var places = await db.Places.ToDictionaryAsync(p => p.Name, p => p.Id, stop);
        string? Card(string? profile) => profile is null ? null : cards[profile];

        foreach (var r in seed.Rules)
            Note(logger, r.Name, await services.GetRequiredService<ICommandHandler<SaveAlertRule, Done>>().HandleAsync(new SaveAlertRule(
                null, r.Name, r.Place is null ? null : places[r.Place], Card(r.Card), r.Kind, r.Signal, r.Comparison, r.Threshold, r.Minutes, true), stop));
        foreach (var s in seed.Schedules)
            Note(logger, s.Type, await services.GetRequiredService<ICommandHandler<SaveSchedule, Done>>().HandleAsync(new SaveSchedule(
                null, cards[s.Card], s.Type, s.Data, null, s.Days, s.Time, "Europe/Paris", s.Sun, s.SunOffset), stop));
        foreach (var s in seed.Scenarios)
            Note(logger, s.Name, await services.GetRequiredService<ICommandHandler<SaveScenario, Done>>().HandleAsync(new SaveScenario(
                null, s.Name, cards[s.Card], s.Kind, s.Signal, null, null, 0, null,
                [.. s.Steps.Select(step => step.Message is { } text ? new ScenarioStep(null, null, null, new(null, text)) : new ScenarioStep(cards[step.Card!], step.Type, step.Data))], null, true), stop));
        foreach (var f in seed.Favorites)
            Note(logger, f.Type, await services.GetRequiredService<ICommandHandler<AddFavorite, FavoriteAdded>>().HandleAsync(new AddFavorite(cards[f.Card], f.Type, null), stop));
    }

    private static void Note<T>(ILogger logger, string what, Result<T> result)
    {
        if (result.Error is { } error) logger.LogInformation("Démonstration : « {What} » sauté ({Reason})", what, error.Message.ToString());
    }
}
