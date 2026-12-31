using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Kiwibi.Application.Mails;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;

namespace Kiwibi.Tests;

[Collection(nameof(AdminCollection))]
public class AdminTests(AdminFixture admin)
{
    [Theory]
    [InlineData("""SELECT 1 FROM "Photos" LIMIT 1""")]
    [InlineData("""SELECT 1 FROM "Measurements" LIMIT 1""")]
    [InlineData("""SELECT 1 FROM "Events" LIMIT 1""")]
    [InlineData("""SELECT 1 FROM "Devices" LIMIT 1""")]
    [InlineData("""SELECT 1 FROM "AspNetUsers" LIMIT 1""")]
    [InlineData("""SELECT 1 FROM "AiMessages" LIMIT 1""")]
    [InlineData("""UPDATE "OperatorActions" SET "Kind" = 'x'""")]
    [InlineData("""DELETE FROM "OperatorActions" """)]
    [InlineData("""UPDATE "SupportRequests" SET "DoneAt" = now()""")]
    [InlineData("""DELETE FROM "SupportRequests" """)]
    [InlineData("""UPDATE "Signals" SET "Code" = 'x' WHERE false""")]
    [InlineData("""UPDATE "Signals" SET "Kind" = 'Event' WHERE false""")]
    [InlineData("""UPDATE "Orders" SET "Code" = 'x' WHERE false""")]
    [InlineData("""UPDATE "Orders" SET "Internal" = true WHERE false""")]
    [InlineData("""DELETE FROM "Announcements" WHERE false""")]
    [InlineData("""UPDATE "Announcements" SET "Kind" = 'Incident' WHERE false""")]
    [InlineData("""UPDATE "Announcements" SET "StartsAt" = now() WHERE false""")]
    [InlineData("""INSERT INTO "Orders" ("Code", "Name", "LifetimeSeconds", "CanResend", "Parameters", "Internal") VALUES ('x', 'x', 60, false, '[]', true)""")]
    [InlineData("""INSERT INTO "SupportRequests" ("Id", "At", "AccountId", "Kind", "OperatorId", "Operator", "Outcome") VALUES (gen_random_uuid(), now(), gen_random_uuid(), 'Suspend', gen_random_uuid(), 'x', 'Done')""")]
    [InlineData("""SELECT "TokenHash" FROM "SignUpInvitations" LIMIT 1""")]
    [InlineData("""UPDATE "SignUpInvitations" SET "AcceptedAt" = now() WHERE false""")]
    [InlineData("""DELETE FROM "SignUpInvitations" WHERE false""")]
    [InlineData("""INSERT INTO "SignUpInvitations" ("Id", "At", "Email", "Language", "OperatorId", "Operator", "SentAt") VALUES (gen_random_uuid(), now(), 'x@example.com', 'fr', gen_random_uuid(), 'x', now())""")]
    public async Task Le_role_de_l_administration_ne_lit_rien_des_clients_et_n_efface_pas_son_journal(string sql)
    {
        await using var connection = new NpgsqlConnection(admin.Connection("kiwibi_admin", admin.RolePassword));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Le_premier_acces_passe_par_le_lien_puis_la_double_authentification()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var client = admin.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

        var link = await admin.LinkAsync(email, "Camille");
        Assert.Equal(email, (await AdminFixture.ReadAsync<LinkView>(await client.PostAsJsonAsync("/api/auth/link", new TicketRequest(link)))).Email);
        // La règle des mots de passe est celle de Kiwibi.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/link/accept", new PasswordLinkRequest(link, "court"))).StatusCode);
        var setup = await AdminFixture.ReadAsync<SignInStep>(
            await client.PostAsJsonAsync("/api/auth/link/accept", new PasswordLinkRequest(link, AdminFixture.Password)));
        Assert.Equal(SignInStep.Setup, setup.Next);
        // Le lien ne sert qu'une fois.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/link/accept", new PasswordLinkRequest(link, AdminFixture.Password))).StatusCode);

        // Rien n'est ouvert tant que la double authentification n'est pas réglée.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        var key = await AdminFixture.ReadAsync<TwoFactorSetupView>(await client.PostAsJsonAsync("/api/auth/setup", new TicketRequest(setup.Ticket)));
        Assert.StartsWith("otpauth://totp/Kiwibi%20Admin:", key.Uri);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/setup/confirm", new CodeRequest(key.Ticket, "000000"))).StatusCode);
        var done = await AdminFixture.ReadAsync<SetupDone>(
            await client.PostAsJsonAsync("/api/auth/setup/confirm", new CodeRequest(key.Ticket, AuthTests.Totp(key.Key))));
        Assert.Equal(8, done.RecoveryCodes.Length);

        var me = await AdminFixture.ReadAsync<MeView>(await client.GetAsync("/api/me"));
        Assert.Equal(("Camille", true, 8), (me.DisplayName, me.TwoFactorEnabled, me.RecoveryCodesLeft));
        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await client.GetAsync("/api/journal"));
        Assert.Contains(journal.Items, a => a is { Kind: ActionKinds.LinkCreated, Operator: Journal.Server } && a.Target == email);
        Assert.Contains(journal.Items, a => a.Kind == ActionKinds.PasswordSet && a.Operator == email);
        Assert.Contains(journal.Items, a => a.Kind == ActionKinds.SignIn && a.Operator == email);
    }

    [Fact]
    public async Task Un_collaborateur_garde_sa_langue_et_lit_les_messages_dans_celle_de_sa_page()
    {
        var (http, _) = await admin.NewOperatorAsync();
        Assert.Null((await AdminFixture.ReadAsync<MeView>(await http.GetAsync("/api/me"))).Language);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync("/api/me/language", new { language = "de" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync("/api/me/language", new { language = "en" })).StatusCode);
        Assert.Equal("en", (await AdminFixture.ReadAsync<MeView>(await http.GetAsync("/api/me"))).Language);

        using var asked = new HttpRequestMessage(HttpMethod.Put, "/api/me/language") { Content = JsonContent.Create(new { language = "de" }) };
        asked.Headers.AcceptLanguage.ParseAdd("en-US");
        Assert.Contains("This language isn't offered.", await (await http.SendAsync(asked)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Le_premier_exploitant_est_super_administrateur_les_suivants_administrateurs()
    {
        await using var scope = admin.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var (first, second) = ($"{Guid.NewGuid():N}@example.com", $"{Guid.NewGuid():N}@example.com");
        var hadSuper = await db.Users.AnyAsync(o => o.Role == OperatorRole.SuperAdministrator);
        await admin.LinkAsync(first);
        await admin.LinkAsync(second);
        var roles = await db.Users.Where(o => o.Email == first || o.Email == second).ToDictionaryAsync(o => o.Email!, o => o.Role);
        Assert.Equal(hadSuper ? OperatorRole.Administrator : OperatorRole.SuperAdministrator, roles[first]);
        Assert.Equal(OperatorRole.Administrator, roles[second]);
    }

    [Fact]
    public async Task La_connexion_demande_le_second_code_et_note_les_refus()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, key) = await admin.NewOperatorAsync(email);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/me/sign-out", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, "Mauvais-mot-2-passe"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/login", new LogInRequest("personne@example.com", AdminFixture.Password))).StatusCode);
        var step = await AdminFixture.ReadAsync<SignInStep>(
            await client.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, AdminFixture.Password)));
        Assert.Equal(SignInStep.TwoFactor, step.Next);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/two-factor", new CodeRequest(step.Ticket, "000000"))).StatusCode);
        Assert.Equal(SignInStep.Done, (await AdminFixture.ReadAsync<SignInStep>(
            await client.PostAsJsonAsync("/api/auth/two-factor", new CodeRequest(step.Ticket, AuthTests.Totp(key))))).Next);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);

        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await client.GetAsync("/api/journal"));
        Assert.Contains(journal.Items, a => a is { Kind: ActionKinds.SignInRefused, Detail: "mauvais mot de passe" } && a.Operator == email);
        Assert.Contains(journal.Items, a => a is { Kind: ActionKinds.SignInRefused, Operator: "personne@example.com", Detail: "adresse inconnue" });
        Assert.Contains(journal.Items, a => a is { Kind: ActionKinds.SignInRefused, Detail: "mauvais second code" } && a.Operator == email);
    }

    [Fact]
    public async Task Chacun_peut_desactiver_puis_reactiver_sa_double_authentification()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/me/two-factor/disable", new ConfirmRequest("Mauvais-mot-2-passe"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/api/me/two-factor/disable", new ConfirmRequest(AdminFixture.Password))).StatusCode);
        Assert.False((await AdminFixture.ReadAsync<MeView>(await client.GetAsync("/api/me"))).TwoFactorEnabled);

        // Elle a été réglée une fois : la connexion suivante n'en demande plus.
        var other = admin.CreateClient();
        Assert.Equal(SignInStep.Done, (await AdminFixture.ReadAsync<SignInStep>(
            await other.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, AdminFixture.Password)))).Next);

        var key = await AdminFixture.ReadAsync<TwoFactorSetupView>(await client.PostAsync("/api/me/two-factor/prepare", null));
        var codes = await AdminFixture.ReadAsync<RecoveryCodes>(
            await client.PostAsJsonAsync("/api/me/two-factor/enable", new EnableRequest(AuthTests.Totp(key.Key), AdminFixture.Password)));
        Assert.Equal(8, codes.Codes.Length);
        Assert.Equal(SignInStep.TwoFactor, (await AdminFixture.ReadAsync<SignInStep>(
            await admin.CreateClient().PostAsJsonAsync("/api/auth/login", new LogInRequest(email, AdminFixture.Password)))).Next);
    }

    [Fact]
    public async Task Un_nouveau_lien_coupe_les_sessions_et_fait_regler_de_nouveau_la_double_authentification()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        var link = await admin.LinkAsync(email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(SignInStep.Setup, (await AdminFixture.ReadAsync<SignInStep>(
            await client.PostAsJsonAsync("/api/auth/link/accept", new PasswordLinkRequest(link, AdminFixture.Password)))).Next);
    }

    [Fact]
    public async Task Une_session_inactive_depuis_trente_minutes_est_fermee()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        await using var scope = admin.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await db.Sessions.Where(s => s.Operator!.Email == email)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedAt, DateTimeOffset.UtcNow.AddMinutes(-31)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
    }

    /// <summary>Sans super administrateur (toute la base le voit dans la transaction, annulée à la fin).</summary>
    private async Task WithoutSuperAdministratorAsync(Func<AsyncServiceScope, AdminDbContext, Task> test)
    {
        await using var scope = admin.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Users.Where(o => o.Role == OperatorRole.SuperAdministrator)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.Role, OperatorRole.Administrator));
        await test(scope, db);
        await transaction.RollbackAsync();
    }

    private static FirstOperator First(AsyncServiceScope scope, AdminDbContext db, string? email, IMailer mailer) => new(
        db, scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateLink, string>>(),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [FirstOperator.Setting] = email }).Build(),
        NullLogger<FirstOperator>.Instance, new OperatorMails(mailer, new Uri("https://admin.kiwibi.example/")));

    [Fact]
    public Task Sans_super_administrateur_celui_du_reglage_est_cree_et_recoit_son_lien() =>
        WithoutSuperAdministratorAsync(async (scope, db) =>
        {
            var email = $"{Guid.NewGuid():N}@example.com";
            var mailer = Substitute.For<IMailer>();
            mailer.SendAsync(Arg.Any<Mail>(), Arg.Any<CancellationToken>()).Returns(true);
            await First(scope, db, email, mailer).EnsureAsync(CancellationToken.None);
            Assert.Equal(OperatorRole.SuperAdministrator, (await db.Users.SingleAsync(o => o.Email == email)).Role);
            await mailer.Received(1).SendAsync(Arg.Is<Mail>(m => m.To == email && !m.Limited
                && m.Content.Button!.Url.StartsWith("https://admin.kiwibi.example/acces#")), Arg.Any<CancellationToken>());

            // Une fois qu'il existe, le réglage ne fait plus rien.
            mailer.ClearReceivedCalls();
            await First(scope, db, $"{Guid.NewGuid():N}@example.com", mailer).EnsureAsync(CancellationToken.None);
            await mailer.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
        });

    [Fact]
    public Task Sans_super_administrateur_un_lien_promeut_un_exploitant_existant() =>
        WithoutSuperAdministratorAsync(async (scope, db) =>
        {
            var email = (await db.Users.FirstAsync()).Email!;
            await scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateLink, string>>()
                .HandleAsync(new CreateLink(email, null), CancellationToken.None);
            db.ChangeTracker.Clear();
            Assert.Equal(OperatorRole.SuperAdministrator, (await db.Users.SingleAsync(o => o.Email == email)).Role);
        });

    private async Task<(HttpClient Client, string Email)> SuperAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        return (client, email);
    }

    [Fact]
    public async Task Seul_un_super_administrateur_voit_la_liste_des_exploitants()
    {
        var plain = $"{Guid.NewGuid():N}@example.com";
        var (client, _) = await admin.NewOperatorAsync(plain);
        await admin.SetRoleAsync(plain, OperatorRole.Administrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operators")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/operators",
            new InviteRequest("x@example.com", "X", OperatorRole.Administrator))).StatusCode);
        var (super, email) = await SuperAsync();
        // Cherchés par l'adresse, page par page.
        var list = await AdminFixture.ReadAsync<Page<OperatorView>>(await super.GetAsync($"/api/operators?search={email}"));
        Assert.Equal(1, list.Total);
        Assert.Contains(list.Items, o => o is { You: true, Role: OperatorRole.SuperAdministrator } && o.Email == email);
        Assert.True((await AdminFixture.ReadAsync<Page<OperatorView>>(await super.GetAsync("/api/operators"))).Items.Count <= Paging.Size);
    }

    [Fact]
    public async Task Un_exploitant_invite_choisit_son_mot_de_passe_et_regle_sa_double_authentification()
    {
        var (super, _) = await SuperAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        var invited = await AdminFixture.ReadAsync<OperatorView>(await super.PostAsJsonAsync("/api/operators",
            new InviteRequest(email, "Dominique", OperatorRole.Administrator)));
        Assert.True(invited.Pending);
        Assert.Equal(HttpStatusCode.Conflict, (await super.PostAsJsonAsync("/api/operators",
            new InviteRequest(email, "Dominique", OperatorRole.Administrator))).StatusCode);

        // Une invitation renvoyée : l'ancien lien ne vaut plus.
        var first = admin.LastLink(email);
        Assert.Equal(HttpStatusCode.NoContent, (await super.PostAsync($"/api/operators/{invited.Id}/invitation", null)).StatusCode);
        var client = admin.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/link/accept", new PasswordLinkRequest(first, AdminFixture.Password))).StatusCode);
        var step = await AdminFixture.ReadAsync<SignInStep>(await client.PostAsJsonAsync("/api/auth/link/accept",
            new PasswordLinkRequest(admin.LastLink(email), AdminFixture.Password)));
        Assert.Equal(SignInStep.Setup, step.Next);

        var view = (await AdminFixture.ReadAsync<Page<OperatorView>>(await super.GetAsync($"/api/operators?search={email}"))).Items.Single();
        Assert.Equal((false, OperatorRole.Administrator), (view.Pending, view.Role));
        Assert.Equal(HttpStatusCode.Conflict, (await super.PostAsync($"/api/operators/{invited.Id}/invitation", null)).StatusCode);
    }

    [Fact]
    public async Task Personne_ne_touche_ici_a_son_propre_acces()
    {
        var (super, email) = await SuperAsync();
        var me = (await AdminFixture.ReadAsync<Page<OperatorView>>(await super.GetAsync($"/api/operators?search={email}"))).Items.Single(o => o.You);
        Assert.Equal(HttpStatusCode.Conflict, (await super.PostAsJsonAsync($"/api/operators/{me.Id}/role",
            new RoleRequest(OperatorRole.Administrator))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await super.PostAsJsonAsync($"/api/operators/{me.Id}/remove",
            new ConfirmRequest(AdminFixture.Password))).StatusCode);
    }

    [Fact]
    public async Task Un_super_administrateur_change_le_role_reinitialise_la_double_authentification_et_retire_un_exploitant()
    {
        var (super, _) = await SuperAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        var (other, _) = await admin.NewOperatorAsync(email);
        var id = (await AdminFixture.ReadAsync<MeView>(await other.GetAsync("/api/me"))).Id;

        Assert.Equal(HttpStatusCode.NoContent, (await super.PostAsJsonAsync($"/api/operators/{id}/role",
            new RoleRequest(OperatorRole.SuperAdministrator))).StatusCode);
        Assert.Equal(OperatorRole.SuperAdministrator, (await AdminFixture.ReadAsync<MeView>(await other.GetAsync("/api/me"))).Role);

        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync($"/api/operators/{id}/two-factor/reset",
            new ConfirmRequest("Mauvais-mot-2-passe"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await super.PostAsJsonAsync($"/api/operators/{id}/two-factor/reset",
            new ConfirmRequest(AdminFixture.Password))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/me")).StatusCode);
        Assert.Equal(SignInStep.Setup, (await AdminFixture.ReadAsync<SignInStep>(
            await other.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, AdminFixture.Password)))).Next);

        Assert.Equal(HttpStatusCode.NoContent, (await super.PostAsJsonAsync($"/api/operators/{id}/remove",
            new ConfirmRequest(AdminFixture.Password))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await other.PostAsJsonAsync("/api/auth/login", new LogInRequest(email, AdminFixture.Password))).StatusCode);
        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await super.GetAsync("/api/journal"));
        foreach (var kind in new[] { ActionKinds.OperatorRoleChanged, ActionKinds.OperatorTwoFactorReset, ActionKinds.OperatorRemoved })
            Assert.Contains(journal.Items, a => a.Kind == kind && a.Target == email);
    }

    [Fact]
    public async Task Un_mot_de_passe_oublie_se_change_par_e_mail_sans_retirer_la_double_authentification()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        await admin.NewOperatorAsync(email);
        var client = admin.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/api/auth/forgotten-password", new EmailRequest("personne@example.com"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/api/auth/forgotten-password", new EmailRequest(email))).StatusCode);
        Assert.Equal(SignInStep.TwoFactor, (await AdminFixture.ReadAsync<SignInStep>(await client.PostAsJsonAsync("/api/auth/link/accept",
            new PasswordLinkRequest(admin.LastLink(email), "Nouveau-mot-2-passe")))).Next);
    }

    [Fact]
    public async Task La_liste_des_comptes_se_trie_par_appareils_en_ligne_ou_par_appels_a_l_ia()
    {
        var client = await admin.ClientAsync($"Client {Guid.NewGuid():N}"[..20], "Maison", "Prise");
        await admin.AiCallsAsync(client, 3);
        var (http, _) = await admin.NewOperatorAsync();

        async Task<List<AccountRow>> ListAsync(string order) =>
            (await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?order={order}"))).Items;
        var ai = await ListAsync("ai");
        Assert.Equal(ai.OrderByDescending(a => a.AiCalls).Select(a => a.AiCalls), ai.Select(a => a.AiCalls));
        Assert.Equal(3, Assert.Single((await AdminFixture.ReadAsync<Page<AccountRow>>(
            await http.GetAsync($"/api/accounts?order=ai&search={client.Email}"))).Items).AiCalls);
        var online = await ListAsync("online");
        Assert.Equal(online.OrderByDescending(a => a.Online).Select(a => a.Online), online.Select(a => a.Online));
        var recent = await ListAsync("recent");
        Assert.Equal(recent.OrderByDescending(a => a.CreatedAt).Select(a => a.CreatedAt), recent.Select(a => a.CreatedAt));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/accounts?order=nimporte")).StatusCode);
    }

    [Fact]
    public async Task Grafana_n_est_ouvert_qu_aux_super_administrateurs_et_recoit_leur_adresse()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/grafana/access")).StatusCode);

        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        var refused = await http.GetAsync("/api/grafana/access");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(refused.Headers.Contains(GrafanaEndpoints.Operator));

        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        var allowed = await http.GetAsync("/api/grafana/access");
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal(email, Assert.Single(allowed.Headers.GetValues(GrafanaEndpoints.Operator)));
    }

    [Fact]
    public async Task La_fiche_d_un_compte_montre_ce_qui_est_permis_et_son_ouverture_est_ecrite_au_journal()
    {
        var name = $"Client {Guid.NewGuid():N}"[..20];
        var client = await admin.ClientAsync(name, "Chalet secret", "Montre de la chambre");
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);

        // Cherché par l'adresse d'un utilisateur, ou par le nom.
        var row = Assert.Single((await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?search={client.Email}"))).Items);
        Assert.Equal((client.Account, name, client.Email, 1, 1, 1, 1, (DateTimeOffset?)null),
            (row.Id, row.Name, row.Owner, row.Places, row.Users, row.Devices, row.Online, row.SuspendedAt));
        Assert.Single((await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?search={name}"))).Items);

        var response = await http.GetAsync($"/api/accounts/{client.Account}");
        var text = await response.Content.ReadAsStringAsync();
        var detail = await AdminFixture.ReadAsync<AccountDetail>(response);
        Assert.Equal((client.Account, 0, 0, 0), (detail.Account.Id, detail.Requests, detail.Webhooks, detail.WebhooksFailing));
        var tabs = $"/api/accounts/{client.Account}";
        async Task<Page<T>> TabAsync<T>(string path)
        {
            var answer = await http.GetAsync(tabs + path);
            text += await answer.Content.ReadAsStringAsync();
            return await AdminFixture.ReadAsync<Page<T>>(answer);
        }
        var member = Assert.Single((await TabAsync<MemberRow>("/members")).Items);
        Assert.Empty((await TabAsync<MemberRow>("/members?search=personne")).Items);
        Assert.Equal((client.User, client.Email, Kiwibi.Application.Domain.MemberRole.SuperAdministrator, false, false),
            (member.Id, member.Email, member.Role, member.TwoFactor, member.Invited));
        Assert.True(member.FirstSignInAt < member.LastSignInAt);
        Assert.Equal(new PlaceRow(1, 45.75, 4.85, 1), Assert.Single((await TabAsync<PlaceRow>("/places")).Items));
        var device = Assert.Single((await TabAsync<DeviceRow>($"/devices?search=montre-ess")).Items);
        Assert.Empty((await TabAsync<DeviceRow>("/devices?search=chambre")).Items);
        Assert.Equal((client.Device, 1, "montre-essai", "Atelier", "Montre et horloge", "1.2.0", "0.7.0", true, true),
            (device.Id, device.Place, device.Model, device.Maker, device.Category, device.Version, device.Sdk, device.Online, device.Linked));
        Assert.True(device.FirstSeenAt < device.LastSeenAt);
        // Sa puce et ses capteurs, sans dire lesquels.
        Assert.Equal(new Kiwibi.Core.Messages.DeviceHardware("ESP32-C6", "0.2", 1, 8, "v6.1.1", new DateOnly(2026, 12, 28)), device.Hardware);
        Assert.Equal([new Kiwibi.Core.Messages.DeviceSensor("SONOFF", "SNZB-04P", 2)], device.Sensors!);
        Assert.DoesNotContain("24d660fffe000001", text);
        // Ni le nom du lieu, ni celui de l'appareil.
        Assert.DoesNotContain("Chalet", text);
        Assert.DoesNotContain("chambre", text);

        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        Assert.Single(journal.Items, a => a.Kind == ActionKinds.AccountOpened && a.Operator == email && a.Target!.StartsWith(name));
        // Relue juste après, elle n'est pas notée deux fois.
        await http.GetAsync($"/api/accounts/{client.Account}");
        journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        Assert.Single(journal.Items, a => a.Kind == ActionKinds.AccountOpened && a.Operator == email);

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/accounts/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/accounts/{Guid.NewGuid()}/devices")).StatusCode);
        var figures = await AdminFixture.ReadAsync<FiguresView>(await http.GetAsync("/api/figures"));
        Assert.True(figures is { Accounts: > 0, NewThisMonth: > 0, Devices: > 0, Online: > 0 });
        // Sans connexion, rien.
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/accounts")).StatusCode);
    }

    [Fact]
    public async Task Une_action_sur_un_compte_est_deposee_pour_Kiwibi_avec_ses_regles_et_au_journal()
    {
        var name = $"Client {Guid.NewGuid():N}"[..20];
        var client = await admin.ClientAsync(name, "Maison", "Sonde");
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        var url = $"/api/accounts/{client.Account}/requests";
        Task<HttpResponseMessage> Ask(SupportKind kind, Guid? user = null, string? reason = null, string? password = null) =>
            http.PostAsJsonAsync(url, new SupportAskRequest(kind, user, reason, password), Json);

        // Le motif est obligatoire pour suspendre.
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(SupportKind.Suspend, reason: "  ")).StatusCode);
        var asked = await AdminFixture.ReadAsync<RequestView>(await Ask(SupportKind.Suspend, reason: "Impayé"));
        Assert.Equal((SupportKind.Suspend, "Impayé", email, (DateTimeOffset?)null), (asked.Kind, asked.Reason, asked.Operator, asked.DoneAt));
        Assert.Equal(HttpStatusCode.Conflict, (await Ask(SupportKind.Suspend, reason: "Encore")).StatusCode);
        // Le compte n'est pas suspendu tant que Kiwibi ne l'a pas fait.
        Assert.Equal(HttpStatusCode.Conflict, (await Ask(SupportKind.Resume)).StatusCode);

        // Sur un utilisateur : selon son état, et le mot de passe du collaborateur pour la double authentification.
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(SupportKind.DisableTwoFactor, client.User, "Téléphone perdu", "Faux-mot-de-passe-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Ask(SupportKind.DisableTwoFactor, client.User, "Téléphone perdu", AdminFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Ask(SupportKind.Invitation, client.User)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Ask(SupportKind.PasswordLink, Guid.NewGuid())).StatusCode);
        var link = await AdminFixture.ReadAsync<RequestView>(await Ask(SupportKind.PasswordLink, client.User));
        Assert.Equal(client.Email, link.User);

        // Supprimer : un super administrateur seulement, avec son mot de passe.
        Assert.Equal(HttpStatusCode.Forbidden, (await Ask(SupportKind.Delete, password: AdminFixture.Password)).StatusCode);
        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(SupportKind.Delete, password: "Faux-mot-de-passe-1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Ask(SupportKind.Delete, password: AdminFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await http.PostAsJsonAsync($"/api/accounts/{Guid.NewGuid()}/requests", new SupportAskRequest(SupportKind.Resume, null, null, null), Json)).StatusCode);

        var requests = await AdminFixture.ReadAsync<Page<RequestView>>(await http.GetAsync(url));
        Assert.Equal([SupportKind.Delete, SupportKind.PasswordLink, SupportKind.Suspend], requests.Items.Select(r => r.Kind));
        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        Assert.Contains(journal.Items, a => a.Kind == "support-suspend" && a.Operator == email && a.Detail == "Impayé" && a.Target!.StartsWith(name));
        Assert.Contains(journal.Items, a => a.Kind == "support-password-link" && a.Target!.StartsWith(client.Email));
    }

    [Fact]
    public async Task Une_invitation_a_creer_un_compte_est_deposee_pour_Kiwibi_et_son_auteur_est_prevenu_quand_elle_sert()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);
        Task<HttpResponseMessage> Invite(string? to, string? language = "fr", string? account = null, string? message = null) =>
            http.PostAsJsonAsync("/api/invitations", new CustomerInvitationRequest(to, language, account, message), Json);

        // Les règles : une vraie adresse, une langue proposée, un message court, une adresse sans compte.
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite("pas-une-adresse")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite("lou@example.com", "de")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite("lou@example.com", message: new string('x', 501))).StatusCode);
        var client = await admin.ClientAsync($"Client {Guid.NewGuid():N}"[..20], "Maison", "Sonde");
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(client.Email.ToUpperInvariant())).StatusCode);

        var guest = $"{Guid.NewGuid():N}@example.com";
        var invited = await AdminFixture.ReadAsync<CustomerInvitationRow>(await Invite($" {guest} ", "en", "Famille Martin", "À bientôt"));
        Assert.Equal((guest, "en", "Famille Martin", "sending"), (invited.Email, invited.Language, invited.AccountName, invited.State));
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(guest)).StatusCode);

        // Kiwibi l'envoie : la liste suit.
        await admin.AsKiwibiAsync(db => db.SignUpInvitations.Where(i => i.Id == invited.Id).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.TriedAt, DateTimeOffset.UtcNow).SetProperty(i => i.SentAt, DateTimeOffset.UtcNow)
            .SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddDays(7))));
        var list = await AdminFixture.ReadAsync<Page<CustomerInvitationRow>>(await http.GetAsync($"/api/invitations?search={guest[..10]}"));
        Assert.Equal("pending", Assert.Single(list.Items).State);

        // Renvoyer : en attente d'un nouveau passage de Kiwibi.
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsync($"/api/invitations/{invited.Id}/resend", null)).StatusCode);
        list = await AdminFixture.ReadAsync<Page<CustomerInvitationRow>>(await http.GetAsync($"/api/invitations?search={guest[..10]}"));
        Assert.Equal("sending", list.Items[0].State);

        // Acceptée par Kiwibi : l'auteur reçoit un e-mail avec le lien de la fiche du compte.
        await admin.AsKiwibiAsync(async db =>
        {
            await db.SignUpInvitations.Where(i => i.Id == invited.Id).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.TriedAt, DateTimeOffset.UtcNow).SetProperty(i => i.AcceptedAt, DateTimeOffset.UtcNow)
                .SetProperty(i => i.AccountId, client.Account));
            await DatabaseSignals.SendAsync(db.Database, Kiwibi.Application.Auth.SignUpInvitationSignals.Changed, [invited.Id.ToString()], CancellationToken.None);
        });
        await CloudFixture.UntilAsync(() => Task.FromResult(admin.Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Mail>()
            .Any(m => m.To == email && m.Content.Button!.Url == $"https://admin.kiwibi.example/accounts/{client.Account}")), "l'e-mail à l'auteur");
        list = await AdminFixture.ReadAsync<Page<CustomerInvitationRow>>(await http.GetAsync($"/api/invitations?search={guest[..10]}"));
        Assert.Equal(("accepted", (Guid?)client.Account), (list.Items[0].State, list.Items[0].AccountId));
        // Ni renvoi ni annulation d'une invitation qui a servi.
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/invitations/{invited.Id}/resend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/invitations/{invited.Id}/cancel", null)).StatusCode);

        // Annuler une autre invitation.
        var other = await AdminFixture.ReadAsync<CustomerInvitationRow>(await Invite($"{Guid.NewGuid():N}@example.com"));
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsync($"/api/invitations/{other.Id}/cancel", null)).StatusCode);
        list = await AdminFixture.ReadAsync<Page<CustomerInvitationRow>>(await http.GetAsync($"/api/invitations?search={other.Email[..10]}"));
        Assert.Equal("cancelled", list.Items[0].State);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync($"/api/invitations/{Guid.NewGuid()}/cancel", null)).StatusCode);

        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        Assert.Contains(journal.Items, a => a.Kind == "customer-invited" && a.Target == guest && a.Detail == "Famille Martin");
        Assert.Contains(journal.Items, a => a.Kind == "customer-invitation-resent" && a.Target == guest);
        Assert.Contains(journal.Items, a => a.Kind == "customer-invitation-cancelled" && a.Target == other.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/invitations")).StatusCode);
    }

    [Fact]
    public async Task Un_compte_qui_change_est_annonce_en_direct_aux_pages_ouvertes()
    {
        var (http, _) = await admin.NewOperatorAsync();
        var accounts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var live = await admin.LiveAsync(http, accounts);
        var client = await admin.ClientAsync($"Client {Guid.NewGuid():N}"[..20], "Maison", "Sonde");
        // Kiwibi l'annonce par PostgreSQL, l'administration le répète à ses pages.
        for (var i = 0; i < 100 && !accounts.Contains(client.Account.ToString()); i++) await Task.Delay(100);
        Assert.Contains(client.Account.ToString(), accounts);
    }

    [Fact]
    public async Task Une_relecture_faite_seule_ne_garde_pas_la_session_ouverte()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        async Task<DateTimeOffset> SetBackAsync()
        {
            await using var scope = admin.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var at = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.Sessions.Where(s => s.Operator!.Email == email).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedAt, at));
            return at;
        }
        async Task<DateTimeOffset> LastUsedAsync()
        {
            await using var scope = admin.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Sessions
                .Where(s => s.Operator!.Email == email).Select(s => s.LastUsedAt).SingleAsync();
        }

        var before = await SetBackAsync();
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/figures"))
        {
            request.Headers.Add(OperatorFilter.Background, "1");
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(request)).StatusCode);
        }
        Assert.Equal(before, await LastUsedAsync(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/figures")).StatusCode);
        Assert.True(await LastUsedAsync() > before.AddMinutes(9));
    }

    [Fact]
    public async Task La_carte_montre_les_lieux_places_sans_leur_nom_et_son_ouverture_est_ecrite_au_journal()
    {
        var name = $"Client {Guid.NewGuid():N}"[..20];
        var client = await admin.ClientAsync(name, "Chalet secret", "Montre de la chambre");
        await admin.PlaceAsync(client.Account, "Grenier sans adresse", null, null);
        await admin.PlaceAsync(client.Account, "Garage caché", 48.85, 2.35);
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);

        var response = await http.GetAsync("/api/map");
        var text = await response.Content.ReadAsStringAsync();
        var map = await AdminFixture.ReadAsync<MapView>(response);
        // Le deuxième lieu n'a pas de position : il compte, mais n'est pas sur la carte. Les numéros restent ceux de la fiche.
        Assert.Equal(
            [new MapPlace(client.Account, name, false, 1, 45.75, 4.85, 1), new MapPlace(client.Account, name, false, 3, 48.85, 2.35, 0)],
            map.Places.Where(p => p.AccountId == client.Account));
        Assert.True(map.Total >= map.Places.Length + 1);
        Assert.False(string.IsNullOrEmpty(map.TileUrl));
        Assert.DoesNotContain("Chalet", text);
        Assert.DoesNotContain("Garage", text);
        Assert.DoesNotContain("chambre", text);

        await http.GetAsync("/api/map");
        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        Assert.Single(journal.Items, a => a.Kind == ActionKinds.MapOpened && a.Operator == email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/map")).StatusCode);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
    };
}
