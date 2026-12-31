using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Welcome;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="Owner">L'adresse de son super administrateur.</param>
/// <param name="AiCalls">Ses appels à un service d'IA depuis le début du mois.</param>
/// <param name="FirstCardAt">Le premier branchement réussi : la première connexion d'une de ses cartes.</param>
/// <param name="Missing">Sans carte vue : la première étape qui manque.</param>
/// <param name="Pinned">Le texte de sa note interne épinglée, s'il y en a une.</param>
public sealed record AccountRow(
    Guid Id, string Name, string? Owner, DateTimeOffset CreatedAt, DateTimeOffset? SuspendedAt,
    int Places, int Users, int Devices, int Online, DateTimeOffset? LastActivityAt, int AiCalls,
    DateTimeOffset? FirstCardAt, FirstStep? Missing, string? Pinned = null,
    Kiwibi.Core.Accounts.AccountKind Kind = default, DateTimeOffset? ExpiresAt = null);

public sealed record MemberRow(
    Guid Id, string Name, string? Email, MemberRole Role, bool TwoFactor, bool Invited, bool Confirmed,
    DateTimeOffset CreatedAt, DateTimeOffset? FirstSignInAt, DateTimeOffset? LastSignInAt);

/// <summary>Un lieu n'est désigné que par son numéro, dans l'ordre de création.</summary>
public sealed record PlaceRow(int Number, double? Latitude, double? Longitude, int Devices);

/// <param name="Category">Son nom dans la langue de la demande.</param>
/// <param name="Offline">Pas en ligne : la cause la plus probable et ce qu'elle veut dire, comme le client la voit.</param>
/// <param name="Hardware">Sa puce et ce qui a compilé son programme. Le client ne le voit pas.</param>
/// <param name="Sensors">Les marques et modèles des capteurs derrière elle. Le client ne les voit pas.</param>
public sealed record DeviceRow(
    string Id, int Place, string? Model, string? Maker, string? Category, string? Version, string? Sdk, bool Online, bool Linked,
    DateTimeOffset CreatedAt, DateTimeOffset? FirstSeenAt, DateTimeOffset? LastSeenAt, OfflineCauseRow? Offline = null,
    DeviceHardware? Hardware = null, DeviceSensor[]? Sensors = null);

/// <param name="Refused">Connexions refusées depuis sa dernière apparition.</param>
public sealed record OfflineCauseRow(string Name, string Explanation, int Refused);

/// <summary>L'en-tête de la fiche ; ses utilisateurs, appareils, lieux et demandes se lisent page par page.</summary>
/// <param name="InTrash">Ses appareils à la corbeille.</param>
/// <param name="WebhooksFailing">Ses webhooks en échec, ou mis en pause par Kiwibi.</param>
/// <param name="HelpMailAt">L'envoi de l'e-mail d'aide, s'il est parti.</param>
/// <param name="Notes">Ses notes internes.</param>
public sealed record AccountDetail(AccountRow Account, int Requests, int InTrash, int Webhooks, int WebhooksFailing, DateTimeOffset? HelpMailAt, int Notes = 0);

internal static class AccountRows
{
    /// <summary>Pour le journal : deux comptes peuvent porter le même nom, le début de l'identifiant les distingue.</summary>
    public static string Label(SupportAccount account) => $"{account.Name} ({account.Id.ToString("N")[..8]})";

    public static IQueryable<AccountRow> Of(AdminDbContext db, IQueryable<SupportAccount> accounts) => accounts.Select(a => new AccountRow(
        a.Id, a.Name,
        db.Members.Where(m => m.AccountId == a.Id && m.Role == MemberRole.SuperAdministrator).Select(m => m.Email).FirstOrDefault(),
        a.CreatedAt, a.SuspendedAt, a.Places, a.Users, a.Devices, a.Online, a.LastActivityAt,
        db.AiThisMonth.Where(c => c.AccountId == a.Id).Select(c => c.Calls).FirstOrDefault(),
        a.FirstCardAt, a.FirstCardAt == null ? WelcomeRules.StepOf(a.Places > 0, a.Devices > 0) : null,
        db.Notes.Where(n => n.AccountId == a.Id && n.Pinned).Select(n => n.Text).FirstOrDefault(), a.Kind, a.ExpiresAt));

    /// <summary>
    /// « À accompagner » : inscrits depuis plus que le délai de l'e-mail d'aide, sans carte jamais vue, non suspendus.
    /// La même règle que l'envoi de l'e-mail (Kiwibi), le même délai.
    /// </summary>
    public static async Task<IQueryable<SupportAccount>> ToWelcomeAsync(AdminDbContext db, DateTimeOffset now, CancellationToken stop)
    {
        var days = await db.WelcomeSettings.AsNoTracking().Select(w => w.HelpAfterDays).SingleAsync(stop);
        var limit = now.AddDays(-days);
        return db.Customers.Where(a => a.FirstCardAt == null && a.SuspendedAt == null && a.CreatedAt <= limit);
    }
}

/// <summary>
/// L'ordre de la liste des comptes : les plus récents, ceux qui ont le plus d'appareils en ligne, ou d'appels à l'IA ce mois-ci ;
/// ou seulement ceux « à accompagner », les plus anciens d'abord.
/// </summary>
public enum AccountOrder { Recent, Online, Ai, Welcome }

/// <summary>Cherche dans le nom du compte, et dans le nom et l'adresse de ses utilisateurs. Les clients seulement, sauf autre type demandé.</summary>
public sealed record ListAccounts(string? Search, int Page, AccountOrder Order = AccountOrder.Recent,
    Kiwibi.Core.Accounts.AccountKind Kind = Kiwibi.Core.Accounts.AccountKind.Customer);

public sealed class ListAccountsHandler(AdminDbContext db, TimeProvider clock) : IQueryHandler<ListAccounts, Page<AccountRow>>
{
    public async Task<Page<AccountRow>> HandleAsync(ListAccounts query, CancellationToken stop)
    {
        var found = query.Order == AccountOrder.Welcome
            ? await AccountRows.ToWelcomeAsync(db, clock.GetUtcNow(), stop)
            : db.Accounts.Where(a => a.Kind == query.Kind);
        if (Paging.Containing(query.Search) is { } like)
            found = found.Where(a => EF.Functions.ILike(a.Name, like, Paging.Escape)
                || db.Members.Any(m => m.AccountId == a.Id
                    && (EF.Functions.ILike(m.DisplayName, like, Paging.Escape) || EF.Functions.ILike(m.Email!, like, Paging.Escape))));
        var total = await found.CountAsync(stop);
        var ordered = query.Order switch
        {
            AccountOrder.Online => found.OrderByDescending(a => a.Online).ThenByDescending(a => a.Devices),
            AccountOrder.Ai => found.OrderByDescending(a => db.AiThisMonth.Where(c => c.AccountId == a.Id).Select(c => c.Calls).FirstOrDefault()),
            AccountOrder.Welcome => found.OrderBy(a => a.CreatedAt),
            _ => found.OrderByDescending(a => a.CreatedAt),
        };
        return await AccountRows.Of(db, ordered.ThenByDescending(a => a.CreatedAt).ThenBy(a => a.Id)).ToPageAsync(total, query.Page, stop);
    }
}

/// <summary>L'ouverture de la fiche est écrite au journal.</summary>
public sealed record GetAccount(Guid Id, Visitor Visitor);

public sealed class GetAccountHandler(AdminDbContext db, CurrentOperator current, Journal journal, TimeProvider clock)
    : IQueryHandler<GetAccount, AccountDetail?>
{
    private static readonly TimeSpan Reopened = TimeSpan.FromMinutes(15);

    public async Task<AccountDetail?> HandleAsync(GetAccount query, CancellationToken stop)
    {
        if (await db.Accounts.SingleOrDefaultAsync(a => a.Id == query.Id, stop) is not { } found) return null;
        var account = (await AccountRows.Of(db, db.Accounts.Where(a => a.Id == query.Id)).SingleAsync(stop));

        // Relue après une action, la fiche n'est pas notée de nouveau : une ouverture par quart d'heure suffit au journal.
        var label = AccountRows.Label(found);
        var since = clock.GetUtcNow() - Reopened;
        if (!await db.Actions.AnyAsync(a => a.OperatorId == current.Id && a.Kind == ActionKinds.AccountOpened && a.Target == label && a.At > since, stop))
        {
            journal.Note(current, ActionKinds.AccountOpened, query.Visitor, label);
            await db.SaveChangesAsync(stop);
        }

        return new AccountDetail(account, await db.SupportRequests.CountAsync(r => r.AccountId == query.Id, stop),
            found.InTrash, found.Webhooks, found.WebhooksFailing, found.HelpMailAt, await db.Notes.CountAsync(n => n.AccountId == query.Id, stop));
    }
}

/// <summary>Les utilisateurs d'un compte : super administrateurs d'abord. Null si le compte n'existe plus.</summary>
public sealed record GetAccountMembers(Guid Id, string? Search, int Page);

public sealed class GetAccountMembersHandler(AdminDbContext db) : IQueryHandler<GetAccountMembers, Page<MemberRow>?>
{
    public async Task<Page<MemberRow>?> HandleAsync(GetAccountMembers query, CancellationToken stop)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == query.Id, stop)) return null;
        var found = db.Members.Where(m => m.AccountId == query.Id);
        if (Paging.Containing(query.Search) is { } like)
            found = found.Where(m => EF.Functions.ILike(m.DisplayName, like, Paging.Escape) || EF.Functions.ILike(m.Email!, like, Paging.Escape));
        return await found.OrderBy(m => m.Role).ThenBy(m => m.DisplayName).ThenBy(m => m.UserId)
            .Select(m => new MemberRow(m.UserId, m.DisplayName, m.Email, m.Role, m.TwoFactorEnabled, m.Invited, m.EmailConfirmed,
                m.CreatedAt, m.FirstSignInAt, m.LastSignInAt))
            .ToPageAsync(await found.CountAsync(stop), query.Page, stop);
    }
}

/// <summary>Les appareils d'un compte, dans l'ordre de création. Cherche dans l'identifiant, le modèle et le fabricant.</summary>
public sealed record GetAccountDevices(Guid Id, string? Search, int Page);

public sealed class GetAccountDevicesHandler(AdminDbContext db, TimeProvider clock) : IQueryHandler<GetAccountDevices, Page<DeviceRow>?>
{
    public async Task<Page<DeviceRow>?> HandleAsync(GetAccountDevices query, CancellationToken stop)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == query.Id, stop)) return null;
        var found = db.Devices.Where(d => d.AccountId == query.Id);
        if (Paging.Containing(query.Search) is { } like)
            found = found.Where(d => EF.Functions.ILike(d.Id, like, Paging.Escape)
                || EF.Functions.ILike(d.Model!, like, Paging.Escape) || EF.Functions.ILike(d.Maker!, like, Paging.Escape));
        var page = await found.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToPageAsync(await found.CountAsync(stop), query.Page, stop);
        var number = await PlaceNumbers.OfAsync(db, query.Id, stop);
        var offline = page.Items.Where(d => !d.Online).Select(d => d.Id).ToList();
        var facts = await db.OfflineFacts.AsNoTracking().Where(f => f.AccountId == query.Id && offline.Contains(f.Id)).ToListAsync(stop);
        var limits = (await db.FleetLimits.AsNoTracking().SingleOrDefaultAsync(f => f.Id == Kiwibi.Application.Domain.FleetLimits.Single, stop))?.ToThresholds()
            ?? Kiwibi.Core.Fleet.FleetThresholds.Default;
        var causes = facts.ToDictionary(f => f.Id, f =>
        {
            var view = Kiwibi.Application.Devices.OfflineView.Of(f, limits, clock.GetUtcNow(), manager: true);
            return new OfflineCauseRow(view.Name.ToString(), view.Explanation.ToString(), view.Refused);
        });
        return new Page<DeviceRow>([.. page.Items.Select(d => new DeviceRow(d.Id, number.GetValueOrDefault(d.PlaceId), d.Model, d.Maker,
                Kiwibi.Core.Catalog.Categories.Find(d.Category)?.Name.ToString() ?? d.Category,
                d.Version, d.Sdk, d.Online, d.Linked, d.CreatedAt, d.FirstSeenAt, d.LastSeenAt, causes.GetValueOrDefault(d.Id),
                d.Hardware, d.Sensors))],
            page.Total, page.Number, page.Size);
    }
}

/// <summary>Les lieux d'un compte, désignés par leur numéro.</summary>
public sealed record GetAccountPlaces(Guid Id, int Page);

public sealed class GetAccountPlacesHandler(AdminDbContext db) : IQueryHandler<GetAccountPlaces, Page<PlaceRow>?>
{
    public async Task<Page<PlaceRow>?> HandleAsync(GetAccountPlaces query, CancellationToken stop)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == query.Id, stop)) return null;
        var found = db.Places.Where(p => p.AccountId == query.Id);
        var page = await found.OrderBy(p => p.Id).ToPageAsync(await found.CountAsync(stop), query.Page, stop);
        var first = (page.Number - 1) * page.Size + 1;
        return new Page<PlaceRow>([.. page.Items.Select((p, i) => new PlaceRow(first + i, p.Latitude, p.Longitude, p.Devices))],
            page.Total, page.Number, page.Size);
    }
}

internal static class PlaceNumbers
{
    /// <summary>Les identifiants des lieux sont créés dans l'ordre (version 7) : leur rang donne un numéro stable.</summary>
    public static async Task<Dictionary<Guid, int>> OfAsync(AdminDbContext db, Guid account, CancellationToken stop) =>
        (await db.Places.Where(p => p.AccountId == account).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(stop))
            .Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i + 1);
}

/// <param name="ToWelcome">Les comptes « à accompagner ».</param>
public sealed record FiguresView(int Accounts, int Suspended, int NewThisMonth, int Devices, int Online, int AiCalls, int ToWelcome);

public sealed record GetFigures;

public sealed class GetFiguresHandler(AdminDbContext db, TimeProvider clock) : IQueryHandler<GetFigures, FiguresView>
{
    public async Task<FiguresView> HandleAsync(GetFigures query, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var month = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return new FiguresView(
            await db.Customers.CountAsync(stop),
            await db.Customers.CountAsync(a => a.SuspendedAt != null, stop),
            await db.Customers.CountAsync(a => a.CreatedAt >= month, stop),
            await db.Devices.CountAsync(d => db.Customers.Any(a => a.Id == d.AccountId), stop),
            await db.Devices.CountAsync(d => d.Online && db.Customers.Any(a => a.Id == d.AccountId), stop),
            await db.AiThisMonth.Where(c => db.Customers.Any(a => a.Id == c.AccountId)).SumAsync(c => c.Calls, stop),
            await (await AccountRows.ToWelcomeAsync(db, now, stop)).CountAsync(stop));
    }
}
