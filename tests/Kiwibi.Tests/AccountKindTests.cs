using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Auth;
using Kiwibi.Core.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les types de comptes : la règle, sans réseau ni base.</summary>
public class AccountKindRuleTests
{
    [Theory]
    [InlineData(AccountKind.Customer, "customer")]
    [InlineData(AccountKind.Demo, "demo")]
    [InlineData(AccountKind.Sandbox, "sandbox")]
    public void Un_type_s_ecrit_en_mots_et_se_relit(AccountKind kind, string code)
    {
        Assert.Equal(code, kind.Code());
        Assert.Equal(kind, AccountKinds.Parse(code));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("inconnu")]
    public void Un_code_inconnu_se_lit_comme_un_client(string code) => Assert.Equal(AccountKind.Customer, AccountKinds.Parse(code));

    [Theory]
    [InlineData("s-12@sandbox.invalid", false)]
    [InlineData("quelqu.un@SANDBOX.INVALID", false)]
    [InlineData("a@invalid", false)]
    [InlineData("a@exemple.fr", true)]
    [InlineData("pas-une-adresse", false)]
    public void Aucun_e_mail_ne_part_vers_un_domaine_invalid(string address, bool sent) =>
        Assert.Equal(sent, AccountKinds.CanReceiveMail(address));

    [Theory]
    [InlineData("s-12@sandbox.exemple.com", false)]
    [InlineData("s-12@SANDBOX.EXEMPLE.COM", false)]
    [InlineData("s-12@x.sandbox.exemple.com", false)]
    [InlineData("s-12@sandbox.invalid", false)]
    [InlineData("quelqu.un@exemple.com", true)]
    [InlineData("quelqu.un@monsandbox.exemple.com", true)]
    public void Aucun_e_mail_ne_part_vers_le_domaine_du_bac_a_sable_regle(string address, bool sent) =>
        Assert.Equal(sent, AccountKinds.CanReceiveMail(address, "sandbox.exemple.com"));
}

/// <summary>Un espace du bac à sable : rien ne sort de Kiwibi, pas d'IA payée, pas d'accès qui lui survivrait.</summary>
[Collection(nameof(CloudCollection))]
public class SandboxAccountTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private async Task<HttpClient> SandboxAsync(DateTimeOffset expires)
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        var account = await cloud.QueryAsync(db => db.Memberships.IgnoreQueryFilters().Where(m => m.User!.Email == email).Select(m => m.AccountId).SingleAsync());
        await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().Where(a => a.Id == account)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Kind, AccountKind.Sandbox).SetProperty(a => a.ExpiresAt, expires)));
        // Une clé d'IA, comme si le compte en avait une : Kiwa ne doit pas s'ouvrir pour autant.
        await using var scope = cloud.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account;
        var db = scope.ServiceProvider.GetRequiredService<Kiwibi.Application.Infrastructure.Persistence.KiwibiDbContext>();
        db.AiKeys.Add(new Kiwibi.Application.Domain.AiKey { AccountId = account, Provider = Kiwibi.Core.Ai.AiProvider.OpenAi, Content = [1], Hint = "x", SetAt = expires });
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task Un_compte_cree_est_un_client_et_le_profil_le_dit()
    {
        var user = await cloud.NewUserAsync();
        var me = (await user.GetFromJsonAsync<ProfileView>("/api/me", Json))!;
        Assert.Equal(AccountKind.Customer, me.Kind);
        Assert.Null(me.ExpiresAt);
    }

    [Fact]
    public async Task Un_espace_d_essai_le_dit_et_refuse_ce_qui_sortirait_de_Kiwibi()
    {
        var expires = DateTimeOffset.UtcNow.AddHours(24);
        var user = await SandboxAsync(expires);

        var me = (await user.GetFromJsonAsync<ProfileView>("/api/me", Json))!;
        Assert.Equal(AccountKind.Sandbox, me.Kind);
        Assert.Equal(expires.ToUnixTimeSeconds(), me.ExpiresAt!.Value.ToUnixTimeSeconds());
        Assert.Contains("\"kind\":\"sandbox\"", await user.GetStringAsync("/api/me"));

        var refused = new[]
        {
            await user.PostAsJsonAsync("/api/webhooks", new { name = "n8n", url = "https://hooks.example.com/x", kinds = new[] { "device.event" } }),
            await user.PostAsJsonAsync("/api/users", new { displayName = "Invitée", email = $"{Guid.NewGuid():N}@example.com", role = "user" }),
            await user.PutAsJsonAsync("/api/ai/keys/openai", new { key = "sk-essai", password = "x" }),
            await user.PutAsJsonAsync("/api/me/push", new { endpoint = "https://fcm.googleapis.com/fcm/send/x", p256dh = "x", auth = "x" }),
        };
        foreach (var response in refused)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{response.RequestMessage!.RequestUri} : {(int)response.StatusCode} {text}");
            Assert.Contains("espace d'essai", text);
        }

        // Kiwa n'y est pas proposé avec la clé du compte : seulement avec celle de la plateforme (essais du bac à sable).
        Assert.False((await user.GetFromJsonAsync<AiStatus>("/api/ai", Json))!.Available);
        // Ce qui ne sort pas de Kiwibi reste permis : on y essaie Kiwibi comme un client.
        Assert.True((await user.PostAsJsonAsync("/api/places", new { name = "Maison d'essai" })).IsSuccessStatusCode);
    }
}

/// <summary>L'administration : les comptes des démonstrations et du bac à sable ne comptent pas parmi les clients.</summary>
[Collection(nameof(AdminCollection))]
public class AdminAccountKindTests(AdminFixture admin)
{
    [Fact]
    public async Task La_liste_montre_les_clients_et_chaque_type_a_la_demande()
    {
        var name = $"Essai {Guid.NewGuid():N}"[..20];
        var sandbox = await admin.ClientAsync(name, "Maison d'essai", "Montre d'essai", kind: AccountKind.Sandbox);
        var (http, _) = await admin.NewOperatorAsync();

        Assert.Empty((await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?search={name}"))).Items);
        var row = Assert.Single((await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?search={name}&kind=sandbox"))).Items);
        Assert.Equal((sandbox.Account, AccountKind.Sandbox), (row.Id, row.Kind));
        Assert.Empty((await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?search={name}&kind=demo"))).Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/api/accounts?kind=inconnu")).StatusCode);
        // La fiche reste ouverte, avec son type.
        var detail = await AdminFixture.ReadAsync<AccountDetail>(await http.GetAsync($"/api/accounts/{sandbox.Account}"));
        Assert.Equal(AccountKind.Sandbox, detail.Account.Kind);
        Assert.Contains("\"kind\":\"sandbox\"", await (await http.GetAsync($"/api/accounts/{sandbox.Account}")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task La_carte_et_les_comptes_a_accompagner_ne_montrent_que_les_clients()
    {
        var name = $"Demo {Guid.NewGuid():N}"[..20];
        var demo = await admin.ClientAsync(name, "Maison de démonstration", "Montre", kind: AccountKind.Demo);
        var (http, _) = await admin.NewOperatorAsync();

        var map = await AdminFixture.ReadAsync<Kiwibi.Admin.UseCases.MapView>(await http.GetAsync("/api/map"));
        Assert.DoesNotContain(map.Places, p => p.AccountId == demo.Account);
        var welcome = await AdminFixture.ReadAsync<Page<AccountRow>>(await http.GetAsync($"/api/accounts?search={name}&order=welcome"));
        Assert.Empty(welcome.Items);
    }
}
