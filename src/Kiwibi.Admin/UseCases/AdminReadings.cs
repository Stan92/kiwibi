using System.ComponentModel;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Announcements;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Admin.UseCases;

public enum CatalogPart { Measures, Events, Orders }

/// <summary>
/// Ce que l'assistant de l'administration peut lire : ce que montrent ses pages, par leurs cas d'usage. Rien ici ne
/// modifie quoi que ce soit, sauf la note d'une question sans réponse. N'en sortent jamais : nom ou adresse d'une
/// personne (son pseudonyme à la place), position d'un lieu, adresse IP.
/// </summary>
public sealed partial class AdminReadings(
    AdminDbContext db, CurrentOperator current, TimeProvider clock, OperatorPseudonyms people,
    IQueryHandler<GetFigures, FiguresView> figures,
    IQueryHandler<ListAccounts, Page<AccountRow>> accounts,
    IQueryHandler<GetAccount, AccountDetail?> accountDetail,
    IQueryHandler<GetAccountMembers, Page<MemberRow>?> members,
    IQueryHandler<GetAccountDevices, Page<DeviceRow>?> devices,
    IQueryHandler<ListSignals, Page<SignalRow>> signalList,
    IQueryHandler<ListOrders, Page<OrderRow>> orders,
    IQueryHandler<ListAnnouncements, Page<AnnouncementRow>> announcements,
    IQueryHandler<ListNeeds, Page<NeedRow>> needs,
    IQueryHandler<GetFleetHealth, FleetHealthView> fleet, ServiceWatcher service)
{
    private const int MaxNotes = 2;
    private int _notes;

    /// <summary>Le fuseau du collaborateur : les dates rendues sont à son heure.</summary>
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;

    /// <summary>Pour le journal : ouvrir la fiche d'un compte y est noté, par la page comme par l'assistant.</summary>
    public Visitor Visitor { get; set; } = new(null, null);

    public List<AIFunction> All() =>
    [
        Tool(GetFiguresAsync, "get_figures"), Tool(ListAccountsAsync, "list_accounts"), Tool(GetAccountAsync, "get_account"),
        Tool(ListMembersAsync, "list_account_members"), Tool(ListDevicesAsync, "list_account_devices"), Tool(ListRequestsAsync, "list_requests"),
        Tool(ListHelpAsync, "list_help_requests"), Tool(ListNotesAsync, "list_account_notes"),
        Tool(ListInvitationsAsync, "list_sign_up_invitations"),
        Tool(ListJournalAsync, "list_journal"), Tool(ListCatalogAsync, "list_catalog"), Tool(ListAnnouncementsAsync, "list_announcements"),
        Tool(ListNeedsAsync, "list_needs"), Tool(CountDevicesAsync, "count_devices"), Tool(CountAccountsAsync, "count_accounts"),
        Tool(CountAiCallsAsync, "count_ai_calls"), Tool(GetFleetHealthAsync, "get_fleet_health"), .. current.Role == OperatorRole.SuperAdministrator ? [Tool(ListOperatorsAsync, "list_operators"), Tool(GetServiceHealthAsync, "get_service_health")] : Array.Empty<AIFunction>(),
        Tool(NoteUnansweredAsync, "note_unanswered"),
    ];

    private static AIFunction Tool(Delegate method, string name) => ReadingTools.Tool(method, name);

    private string? Local(DateTimeOffset? at) => at is { } value ? TimeZoneInfo.ConvertTime(value, Zone).ToString("yyyy-MM-dd HH:mm") : null;

    private static object PageOf<T>(Page<T> page, IEnumerable<object> items) =>
        new { total = page.Total, page = page.Number, pages = Math.Max(1, (int)Math.Ceiling(page.Total / (double)page.Size)), items };

    private static string RoleWords(MemberRole role) => role switch
    {
        MemberRole.SuperAdministrator => "super administrateur", MemberRole.Administrator => "administrateur", _ => "utilisateur",
    };

    [Description("L'état du parc par modèle, version de l'application et SDK, tous comptes confondus : cartes, comptes, en ligne maintenant, coupures par carte et par jour sur 7 jours, plantages sur 7 jours (« crashes », toutes cartes de la ligne ensemble, SDK 0.9.0 et suivants). « cutsMore » : cette version se coupe au moins deux fois plus que « previous », la précédente du même modèle et du même SDK, avec au moins 5 cartes de chaque côté. « thresholds » : les seuils que voient les clients.")]
    private async Task<object> GetFleetHealthAsync(CancellationToken stop = default) => await fleet.HandleAsync(new GetFleetHealth(), stop);

    [Description("L'état du serveur de Kiwibi (page « État du service ») : sauvegardes, disque, e-mails, certificats, services, et ce qui s'est passé. Niveaux : good, unknown (rien ne permet de le dire), warning, problem. « at » : quand cela a été vérifié. Tailles en octets.")]
    private async Task<object> GetServiceHealthAsync(CancellationToken stop = default) => await service.LatestAsync(stop);

    [Description("Les chiffres du parc : comptes, suspendus, créés ce mois-ci, appareils, en ligne, appels des clients à l'IA ce mois-ci, comptes « à accompagner » (« toWelcome » : sans carte jamais connectée après le délai de l'e-mail d'aide).")]
    private async Task<object> GetFiguresAsync(CancellationToken stop = default) => await figures.HandleAsync(new GetFigures(), stop);

    [Description("Les comptes clients, 10 par page : identifiant, nom, pseudonyme du super administrateur, création, suspension, nombre de lieux, d'utilisateurs, d'appareils, en ligne, dernière activité, appels à l'IA ce mois-ci, premier branchement (« firstCardAt » : première connexion d'une carte ; sinon « missing » : place = pas de lieu, device = pas d'appareil, link = appareil jamais connecté).")]
    private async Task<object> ListAccountsAsync(
        [Description("Une partie du nom du compte, ou le pseudonyme d'un de ses utilisateurs.")] string? search = null,
        [Description("recent : les plus récents d'abord ; online : le plus d'appareils en ligne ; ai : le plus d'appels à l'IA ce mois-ci ; welcome : seulement les comptes « à accompagner » (inscrits depuis plus que le délai de l'e-mail d'aide, aucune carte jamais connectée, non suspendus), les plus anciens d'abord.")] AccountOrder order = AccountOrder.Recent,
        int page = 1, CancellationToken stop = default)
    {
        var found = await accounts.HandleAsync(new ListAccounts(search, page, order), stop);
        var owners = await OwnersAsync(found.Items.Select(a => a.Id), stop);
        return PageOf(found, found.Items.Select(a => AccountOf(a, owners)));
    }

    [Description("Un compte client : ses chiffres, son nombre de demandes et l'envoi de l'e-mail d'aide (« helpMailAt », null s'il n'est pas parti). Son ouverture est notée au journal, comme depuis la page.")]
    private async Task<object> GetAccountAsync([Description("L'identifiant du compte, lu dans list_accounts.")] Guid account, CancellationToken stop = default)
    {
        if (await accountDetail.HandleAsync(new GetAccount(account, Visitor), stop) is not { } detail) return new { error = "Ce compte n'existe pas." };
        return new { account = AccountOf(detail.Account, await OwnersAsync([account], stop)), requests = detail.Requests, helpMailAt = Local(detail.HelpMailAt) };
    }

    [Description("Les utilisateurs d'un compte, 10 par page, super administrateurs d'abord : pseudonyme, rôle, double authentification, invitation en attente, adresse confirmée, création, première et dernière connexion.")]
    private async Task<object> ListMembersAsync(Guid account, int page = 1, CancellationToken stop = default)
    {
        if (await members.HandleAsync(new GetAccountMembers(account, null, page), stop) is not { } found) return new { error = "Ce compte n'existe pas." };
        var ids = found.Items.Select(m => m.Id).ToList();
        var pseudonyms = await db.Members.Where(m => m.AccountId == account && ids.Contains(m.UserId)).ToDictionaryAsync(m => m.UserId, m => m.Pseudonym, stop);
        return PageOf(found, found.Items.Select(m => (object)new
        {
            person = pseudonyms.GetValueOrDefault(m.Id), role = RoleWords(m.Role), twoFactor = m.TwoFactor, invited = m.Invited, confirmed = m.Confirmed,
            createdAt = Local(m.CreatedAt), firstSignInAt = Local(m.FirstSignInAt), lastSignInAt = Local(m.LastSignInAt),
        }));
    }

    [Description("Les appareils d'un compte, 10 par page, dans l'ordre de création : identifiant, lieu (par son numéro), modèle, fabricant, catégorie, version, SDK, en ligne, relié, création, première et dernière connexion.")]
    private async Task<object> ListDevicesAsync(
        Guid account, [Description("Une partie de l'identifiant, du modèle ou du fabricant.")] string? search = null, int page = 1, CancellationToken stop = default)
    {
        if (await devices.HandleAsync(new GetAccountDevices(account, search, page), stop) is not { } found) return new { error = "Ce compte n'existe pas." };
        return PageOf(found, found.Items.Select(d => (object)new
        {
            d.Id, place = d.Place, d.Model, d.Maker, d.Category, d.Version, d.Sdk, d.Online, d.Linked,
            createdAt = Local(d.CreatedAt), firstSeenAt = Local(d.FirstSeenAt), lastSeenAt = Local(d.LastSeenAt),
        }));
    }

    [Description("Les demandes faites par les collaborateurs pour un compte (suspendre, reprendre, désactiver une double authentification, inviter, lien de mot de passe, supprimer), 10 par page, les plus récentes d'abord, avec leur résultat.")]
    private async Task<object> ListRequestsAsync(Guid account, int page = 1, CancellationToken stop = default)
    {
        var found = db.SupportRequests.Where(r => r.AccountId == account);
        var rows = await found.OrderByDescending(r => r.At).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.At, r.Kind, r.Reason, r.DoneAt, r.Outcome, r.Error,
                Person = db.Members.Where(m => m.AccountId == r.AccountId && m.UserId == r.UserId).Select(m => m.Pseudonym).FirstOrDefault(),
                By = db.Users.Where(o => o.Id == r.OperatorId).Select(o => o.Pseudonym).FirstOrDefault(),
            })
            .ToPageAsync(await found.CountAsync(stop), page, stop);
        return PageOf(rows, rows.Items.Select(r => (object)new
        {
            at = Local(r.At), r.Kind, person = r.Person, by = r.By ?? "collaborateur retiré", r.Reason,
            doneAt = Local(r.DoneAt), r.Outcome, r.Error,
        }));
    }

    [Description("Les demandes d'aide écrites par les clients depuis « Aide et support », 10 par page, celles qui attendent une réponse d'abord : sujet, état, auteur (pseudonyme), contexte (version, navigateur, page, appareil et cause de sa coupure), messages échangés, collaborateur qui l'a prise. Les noms écrits dans les messages sont remplacés par des pseudonymes.")]
    private async Task<object> ListHelpAsync(
        [Description("Les demandes d'un seul compte, lu dans list_accounts. Absent : tous les comptes.")] Guid? account = null,
        [Description("« open » (pas fermées, par défaut), « waiting » (attendent une réponse), « answered », « closed » ou « all ».")] string state = "open",
        int page = 1, CancellationToken stop = default)
    {
        var found = db.HelpThreads.AsQueryable();
        if (account is { } only) found = found.Where(t => t.AccountId == only);
        found = state switch
        {
            "waiting" => found.Where(t => t.State == HelpState.Waiting),
            "answered" => found.Where(t => t.State == HelpState.Answered),
            "closed" => found.Where(t => t.State == HelpState.Closed),
            "all" => found,
            _ => found.Where(t => t.State != HelpState.Closed),
        };
        var rows = await found
            .OrderBy(t => t.State == HelpState.Waiting ? 0 : t.State == HelpState.Answered ? 1 : 2).ThenByDescending(t => t.LastAt)
            .Select(t => new
            {
                t.Id, t.AccountId, t.Subject, t.State, t.Context, t.CreatedAt, t.LastAt,
                Author = db.Members.Where(m => m.AccountId == t.AccountId && m.DisplayName == t.AuthorName).Select(m => m.Pseudonym).FirstOrDefault(),
                TakenBy = db.HelpAssignments.Where(a => a.ThreadId == t.Id).Join(db.Users, a => a.OperatorId, o => o.Id, (a, o) => o.Pseudonym).FirstOrDefault(),
                Messages = db.HelpMessages.Where(m => m.ThreadId == t.Id).OrderBy(m => m.At)
                    .Select(m => new { m.At, m.FromSupport, m.Text, m.HasImage }).ToList(),
            })
            .ToPageAsync(await found.CountAsync(stop), page, stop);
        var items = new List<object>();
        foreach (var t in rows.Items)
        {
            var messages = new List<object>();
            foreach (var m in t.Messages)
                messages.Add(new { at = Local(m.At), from = m.FromSupport ? "équipe" : "client", text = await people.HideAsync(m.Text, stop), screenshot = m.HasImage });
            var d = t.Context.Device;
            items.Add(new
            {
                t.Id, t.AccountId, subject = t.Subject, state = t.State, author = t.Author ?? "utilisateur retiré", takenBy = t.TakenBy,
                createdAt = Local(t.CreatedAt), lastAt = Local(t.LastAt),
                context = new
                {
                    t.Context.App, browser = t.Context.Browser is { } b ? Kiwibi.Core.Security.Origins.BrowserName(b) : null, t.Context.Page, t.Context.Role, t.Context.Language,
                    device = d is null ? null : new { d.Id, d.Model, d.Category, d.Version, d.Sdk, d.Online, lastSeenAt = Local(d.LastSeenAt), d.Cause, d.CardError, d.Wifi },
                },
                messages,
            });
        }
        return PageOf(rows, items);
    }

    [Description("Les notes internes des collaborateurs sur les comptes (jamais vues des clients), 10 par page, les plus récentes d'abord : sorte (Call, Email, Remark, Todo), texte (noms remplacés par des pseudonymes), épinglée, rappel et « fait » pour Todo, auteur (pseudonyme). Pour « mes rappels », mine=true et todo=true.")]
    private async Task<object> ListNotesAsync(
        [Description("Les notes d'un seul compte, lu dans list_accounts. Absent : tous les comptes.")] Guid? account = null,
        [Description("Seulement les « À faire » pas encore faits.")] bool todo = false,
        [Description("Seulement celles écrites par le collaborateur qui pose la question.")] bool mine = false,
        int page = 1, CancellationToken stop = default)
    {
        var found = db.Notes.AsNoTracking();
        if (account is { } only) found = found.Where(n => n.AccountId == only);
        if (todo) found = found.Where(n => n.Kind == NoteKind.Todo && !n.Done);
        if (mine) found = found.Where(n => n.AuthorId == current.Id);
        var rows = await found.OrderByDescending(n => n.CreatedAt)
            .Select(n => new
            {
                n.AccountId, Account = db.Accounts.Where(a => a.Id == n.AccountId).Select(a => a.Name).FirstOrDefault(),
                n.Kind, n.Text, n.Pinned, n.RemindOn, n.Done, n.CreatedAt, n.EditedAt,
                Author = db.Users.Where(o => o.Id == n.AuthorId).Select(o => o.Pseudonym).FirstOrDefault(),
            })
            .ToPageAsync(await found.CountAsync(stop), page, stop);
        var items = new List<object>();
        foreach (var n in rows.Items)
            items.Add(new
            {
                n.AccountId, n.Account, n.Kind, text = await people.HideAsync(n.Text, stop), n.Pinned, remindOn = n.RemindOn?.ToString("yyyy-MM-dd"), n.Done,
                author = n.Author ?? Notes.Removed, createdAt = Local(n.CreatedAt), editedAt = Local(n.EditedAt),
            });
        return PageOf(rows, items);
    }

    [Description("Les invitations à créer son propre compte, 10 par page, les plus récentes d'abord : date, nom de compte proposé, pseudonyme de l'auteur, état (« sending » : pas encore envoyée ; « pending » : en attente, jusqu'à « expiresAt » ; « accepted » : le compte « accountId » est créé ; « expired », « cancelled », « failed » : pas partie, raison dans « error »). Jamais l'adresse de l'invité.")]
    private async Task<object> ListInvitationsAsync(
        [Description("Un seul état parmi ceux-là. Absent : tous.")] string? state = null,
        int page = 1, CancellationToken stop = default)
    {
        var now = clock.GetUtcNow();
        var invitations = db.CustomerInvitations.AsNoTracking();
        if (state is { Length: > 0 }) invitations = CustomerInvitations.InState(invitations, state, now);
        var found = await CustomerInvitations.Rows(db, invitations.OrderByDescending(i => i.At), now)
            .ToPageAsync(await invitations.CountAsync(stop), page, stop);
        var authors = await db.CustomerInvitations.AsNoTracking().Where(i => found.Items.Select(r => r.Id).Contains(i.Id))
            .Select(i => new { i.Id, Pseudonym = db.Users.Where(o => o.Id == i.OperatorId).Select(o => o.Pseudonym).FirstOrDefault() })
            .ToDictionaryAsync(i => i.Id, i => i.Pseudonym, stop);
        return PageOf(found, found.Items.Select(i => (object)new
        {
            at = Local(i.At), i.AccountName, author = authors.GetValueOrDefault(i.Id) ?? "collaborateur retiré", i.State,
            expiresAt = Local(i.ExpiresAt), acceptedAt = Local(i.AcceptedAt), i.AccountId, i.Error,
        }));
    }

    [Description("Le journal des collaborateurs, 20 par page, les plus récents d'abord : date, pseudonyme du collaborateur, geste (code), cible et détail. Sans adresse IP.")]
    private async Task<object> ListJournalAsync(
        [Description("Le code d'un geste : « sign-in », « account-opened », « support-request », « assistant-question »… Absent : tous.")] string? kind = null,
        int page = 1, CancellationToken stop = default)
    {
        var found = db.Actions.AsNoTracking();
        if (kind is { Length: > 0 }) found = found.Where(a => a.Kind == kind);
        var rows = await found.OrderByDescending(a => a.At)
            .Select(a => new { a.At, a.Kind, a.Target, a.Detail, By = db.Users.Where(o => o.Id == a.OperatorId).Select(o => o.Pseudonym).FirstOrDefault() })
            .ToPageAsync(await found.CountAsync(stop), page, stop, size: 20);
        return PageOf(rows, rows.Items.Select(a => (object)new { at = Local(a.At), by = a.By ?? "inconnu", a.Kind, a.Target, a.Detail }));
    }

    [Description("Le catalogue commun, 10 par page : mesures, événements ou ordres, avec leur code, leur nom et ce qui les utilise.")]
    private async Task<object> ListCatalogAsync(CatalogPart part, string? search = null, int page = 1, CancellationToken stop = default)
    {
        if (part == CatalogPart.Orders)
        {
            var found = await orders.HandleAsync(new ListOrders(search, page), stop);
            return PageOf(found, found.Items.Select(o => (object)new
            {
                o.Order.Code, o.Order.Name, o.Order.Group, o.Order.Internal, parameters = o.Order.Parameters.Select(p => new { p.Code, p.Name, p.Kind }),
                uses = o.Uses.Select(u => new { u.Source, u.Uses }),
            }));
        }
        var signals = await signalList.HandleAsync(new ListSignals(part == CatalogPart.Events ? SignalKind.Event : SignalKind.Measure, search, page), stop);
        return PageOf(signals, signals.Items.Select(s => (object)new
        {
            s.Signal.Code, s.Signal.Name, s.Signal.Unit, uses = s.Uses.Select(u => new { u.Source, u.Uses }),
        }));
    }

    [Description("Les annonces montrées en haut de Kiwibi, 10 par page, les plus récentes d'abord : sorte, texte, début, fin, état (à venir, en cours, terminée).")]
    private async Task<object> ListAnnouncementsAsync(int page = 1, CancellationToken stop = default)
    {
        var found = await announcements.HandleAsync(new ListAnnouncements(page), stop);
        return PageOf(found, found.Items.Select(a => (object)new
        {
            a.Announcement.Kind, a.Announcement.Text, startsAt = Local(a.Announcement.StartsAt), endsAt = Local(a.Announcement.EndsAt), a.State,
        }));
    }

    [Description("Les besoins notés par les assistants faute d'outil, 10 par page, les plus demandés d'abord : thème, besoin, langue, assistant (kiwibi ou administration), nombre de fois, dernière fois.")]
    private async Task<object> ListNeedsAsync(
        [Description("Vrai : ceux qui sont traités ; faux : ceux qui restent à traiter.")] bool handled = false, QuestionTopic? topic = null,
        int page = 1, CancellationToken stop = default)
    {
        var found = await needs.HandleAsync(new ListNeeds(handled, topic, page), stop);
        return PageOf(found, found.Items.Select(n => (object)new { n.Topic, n.Need, n.Language, n.Source, n.Count, lastAt = Local(n.LastAt) }));
    }

    [Description("Les collaborateurs de l'administration, 10 par page : pseudonyme, rôle, double authentification, invitation en attente, création, dernière connexion, et « you » pour celui qui pose la question.")]
    private async Task<object> ListOperatorsAsync(int page = 1, CancellationToken stop = default)
    {
        IQueryable<Operator> found = db.Users.AsNoTracking();
        var rows = await found.OrderBy(o => o.CreatedAt).ThenBy(o => o.Id)
            .Select(o => new
            {
                o.Pseudonym, o.Role, o.TwoFactorEnabled, Pending = o.PasswordHash == null, o.CreatedAt,
                LastSignInAt = db.Sessions.Where(s => s.OperatorId == o.Id).Max(s => (DateTimeOffset?)s.CreatedAt), You = o.Id == current.Id,
            })
            .ToPageAsync(await found.CountAsync(stop), page, stop);
        return PageOf(rows, rows.Items.Select(o => (object)new
        {
            person = o.Pseudonym, role = o.Role == OperatorRole.SuperAdministrator ? "super administrateur" : "administrateur",
            twoFactor = o.TwoFactorEnabled, pending = o.Pending, createdAt = Local(o.CreatedAt), lastSignInAt = Local(o.LastSignInAt),
            you = o.You ? true : (bool?)null,
        }));
    }

    [Description("À appeler quand aucun outil ne permet de répondre à une question sur le parc ou l'administration. Note le besoin, sans la question ni aucun nom, pour ajouter un outil.")]
    private async Task<object> NoteUnansweredAsync(
        QuestionTopic topic,
        [Description("Le besoin, en une phrase générale, sans aucun nom de compte ou de personne, ni pseudonyme, ni valeur : « nombre de comptes créés par semaine ».")] string need,
        CancellationToken stop = default)
    {
        if (UnansweredRules.Clean(need) is not { } clean) return new { error = "Décris le besoin." };
        if (++_notes > MaxNotes) return new { noted = false };
        db.UnansweredQuestions.Add(new UnansweredQuestion
        {
            At = clock.GetUtcNow(), Topic = topic, Need = clean, Language = Language.Current, Source = QuestionSource.Administration,
        });
        await db.SaveChangesAsync(stop);
        return new
        {
            noted = true,
            say = "Dis au collaborateur que tu ne sais pas encore répondre à cela, que le besoin est noté dans « Questions sans réponse », et propose ce que tu peux faire d'approchant.",
        };
    }

    /// <summary>Le pseudonyme du super administrateur de chaque compte, à la place de son adresse.</summary>
    private async Task<Dictionary<Guid, string>> OwnersAsync(IEnumerable<Guid> ids, CancellationToken stop)
    {
        var wanted = ids.ToList();
        return (await db.Members.Where(m => wanted.Contains(m.AccountId) && m.Role == MemberRole.SuperAdministrator)
                .Select(m => new { m.AccountId, m.Pseudonym }).ToListAsync(stop))
            .GroupBy(m => m.AccountId).ToDictionary(g => g.Key, g => g.First().Pseudonym);
    }

    private object AccountOf(AccountRow a, Dictionary<Guid, string> owners) => new
    {
        a.Id, a.Name, owner = owners.GetValueOrDefault(a.Id), createdAt = Local(a.CreatedAt), suspendedAt = Local(a.SuspendedAt),
        a.Places, a.Users, a.Devices, a.Online, lastActivityAt = Local(a.LastActivityAt), aiCallsThisMonth = a.AiCalls,
        firstCardAt = Local(a.FirstCardAt), missing = a.Missing?.ToString().ToLowerInvariant(),
    };
}
