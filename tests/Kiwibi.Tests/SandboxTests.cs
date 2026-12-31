using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Mails;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Accounts;
using Kiwibi.Sandbox;
using Kiwibi.Sandbox.Api;
using Kiwibi.Sandbox.Entry;
using Kiwibi.Sandbox.Persistence;
using Kiwibi.Sandbox.Spaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>
/// Le bac à sable, sur la base d'essai de Kiwibi et avec son rôle à lui ; il joint Kiwibi (<see cref="CloudFixture"/>)
/// par son adresse interne, sans réseau. Ses cartes virtuelles se relient au vrai Mosquitto.
/// </summary>
public sealed class SandboxHost(CloudFixture cloud) : WebApplicationFactory<Kiwibi.Sandbox.Program>
{
    /// <summary>Les liens d'entrée : aucun e-mail ne part.</summary>
    public CloudFixture.Outbox Mails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Sandbox", CloudFixture.Connection("kiwibi_sandbox"));
        builder.UseSetting("Kiwibi:SandboxDatabasePassword", cloud.SandboxRolePassword);
        builder.UseSetting("Kiwibi:Sandbox:Secret", CloudFixture.SandboxSecret);
        builder.UseSetting("Kiwibi:Sandbox:KiwibiUrl", "http://kiwibi.interne");
        builder.UseSetting("Kiwibi:Sandbox:AppUrl", "https://app.kiwibi.example");
        builder.UseSetting("Kiwibi:Sandbox:Broker:Host", "127.0.0.1");
        builder.UseSetting("Kiwibi:Sandbox:Broker:Port", cloud.MqttPort.ToString());
        builder.UseSetting("Kiwibi:Sandbox:Broker:Tls", "false");
        builder.UseSetting("Kiwibi:Sandbox:Broker:Root", CloudFixture.Root);
        builder.UseSetting("Kiwibi:Sandbox:IntervalSeconds", "5");
        builder.UseSetting("Kiwibi:KeysDirectory", "");
        builder.UseSetting("Smtp:Serveur", "");
        builder.UseSetting("Kiwibi:Monitoring:LokiUrl", "");
        builder.UseSetting("Kiwibi:Monitoring:PrometheusUrl", "");
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<KiwibiLink>().ConfigurePrimaryHttpMessageHandler(() => cloud.Server.CreateHandler());
            services.AddSingleton(new EntryMails(Mails, new Uri("https://sandbox.kiwibi.example/")));
        });
    }

    /// <summary>Le jeton du dernier lien d'entrée envoyé à cette adresse.</summary>
    public string LastLink(string email) => Mails.LastTo(email)!.Content.Button!.Url.Split('#')[1];

    public Task<T> QueryAsync<T>(Func<SandboxDbContext, Task<T>> query) => Scoped(scope => query(scope.GetRequiredService<SandboxDbContext>()));

    private async Task<T> Scoped<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }
}

/// <summary>L'adresse interne de Kiwibi, telle que le bac à sable s'en sert.</summary>
[Collection(nameof(CloudCollection))]
public class SandboxSpaceTests(CloudFixture cloud)
{
    private HttpClient Internal(string? secret = CloudFixture.SandboxSecret)
    {
        var client = cloud.CreateClient();
        if (secret is not null) client.DefaultRequestHeaders.Add(SandboxEndpoints.Header, secret);
        return client;
    }

    [Fact]
    public async Task L_adresse_interne_n_existe_pas_pour_qui_n_a_pas_le_secret()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Internal(null).PostAsJsonAsync("/internal/sandbox/spaces", new { language = "fr" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Internal(CloudFixture.SandboxSecret + "x").PostAsJsonAsync("/internal/sandbox/spaces", new { language = "fr" })).StatusCode);
    }

    [Fact]
    public async Task Un_espace_a_les_quatre_cartes_de_la_demonstration_et_s_ouvre_par_un_code_qui_ne_sert_qu_une_fois()
    {
        var created = await (await Internal().PostAsJsonAsync("/internal/sandbox/spaces", new { language = "en" })).Content.ReadFromJsonAsync<SpaceCreated>();
        var space = created!.Account;
        Assert.InRange(created.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24));
        var account = await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().SingleAsync(a => a.Id == space));
        Assert.Equal((AccountKind.Sandbox, "My trial space"), (account.Kind, account.Name));
        var devices = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.AccountId == space).Select(d => d.Id).ToListAsync());
        // Les quatre cartes, et « Ma carte », qui attend le programme du visiteur.
        Assert.Equal(DemoSeed.Default.Cards.Select(c => c.Profile).Append(DemoCards.MyCard)
            .Select(profile => DemoCards.Id(CloudFixture.SandboxSecret, space, profile)).Order(), devices.Order());
        // Les cartes ne se sont pas décrites : le contenu de départ attend.
        Assert.Equal(HttpStatusCode.Conflict, (await Internal().PostAsync($"/internal/sandbox/spaces/{space}/seed", null)).StatusCode);

        var code = (await Internal().PostAsync($"/internal/sandbox/spaces/{space}/ticket", null).ContinueWith(t => t.Result.Content.ReadFromJsonAsync<JsonElement>()).Unwrap())
            .GetProperty("code").GetString();
        var visitor = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(visitor, await visitor.PostAsJsonAsync("/api/auth/sandbox", new CodeRequest(code)));
        var me = (await visitor.GetFromJsonAsync<JsonElement>("/api/me"));
        Assert.Equal("sandbox", me.GetProperty("kind").GetString());
        Assert.Equal("https://sandbox.kiwibi.example", me.GetProperty("sandboxUrl").GetString());
        Assert.Equal("en", me.GetProperty("language").GetString());
        Assert.EndsWith("@" + AccountKinds.SandboxDomain, me.GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().PostAsJsonAsync("/api/auth/sandbox", new CodeRequest(code))).StatusCode);
        // Le visiteur n'a pas de mot de passe : il efface son espace sans en donner.
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.PostAsJsonAsync("/api/me/delete", new { password = (string?)null })).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.Id == space)));
        Assert.Equal(HttpStatusCode.NotFound, (await Internal().PostAsync($"/internal/sandbox/spaces/{space}/ticket", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Internal().DeleteAsync($"/internal/sandbox/spaces/{space}")).StatusCode);
    }

    [Fact]
    public async Task Un_client_garde_son_mot_de_passe_pour_effacer_son_compte()
    {
        var user = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/me/delete", new { password = (string?)null })).StatusCode);
    }
}

/// <summary>Le parcours d'un visiteur dans le bac à sable : lien, espace, cartes, Kiwibi, effacement.</summary>
[Collection(nameof(CloudCollection))]
public class SandboxTests(CloudFixture cloud) : IAsyncLifetime
{
    private SandboxHost _host = null!;

    /// <summary>Les essais ouvrent plus d'espaces que la limite par défaut : elle est relevée, sauf pour l'essai du bac à sable complet.</summary>
    private const int Plenty = 500;

    private Task<int> LimitAsync(int spaces) =>
        cloud.QueryAsync(db => db.SandboxLimits.ExecuteUpdateAsync(s => s.SetProperty(x => x.MaxSpaces, spaces)));

    public async Task InitializeAsync()
    {
        _host = new SandboxHost(cloud);
        _host.CreateClient().Dispose();   // démarre le bac à sable, qui crée sa table
        await LimitAsync(Plenty);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    /// <summary>Comme la page : les états des cartes s'écrivent en mots.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<SpaceView> SpaceAsync(HttpClient browser) => (await browser.GetFromJsonAsync<SpaceView>("/api/space", Json))!;

    private static async Task<CardView> SheetAsync(HttpClient browser, string profile) => (await SpaceAsync(browser)).Cards.Single(c => c.Profile == profile);

    /// <summary>Un nouveau visiteur : il demande un lien, l'ouvre, et garde le cookie de son espace.</summary>
    private async Task<(HttpClient Browser, string Email, SpaceView Space)> VisitAsync()
    {
        var email = $"visiteur-{Guid.NewGuid():N}@example.com";
        var browser = _host.CreateClient();
        var sent = await browser.PostAsJsonAsync("/api/entry", new EntryRequest($"  {email.ToUpperInvariant()} "));
        Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync());
        var entered = await browser.PostAsJsonAsync("/api/enter", new EnterRequest(_host.LastLink(email)));
        Assert.True(entered.IsSuccessStatusCode, await entered.Content.ReadAsStringAsync());
        return (browser, email, (await entered.Content.ReadFromJsonAsync<SpaceView>(Json))!);
    }

    private Task<Guid> SpaceOfAsync(string email) => _host.QueryAsync(db => db.Spaces.Where(s => s.Email == email).Select(s => s.Id).SingleAsync());

    /// <summary>Le visiteur clique sur « Ouvrir Kiwibi » : le code de l'adresse donnée ouvre une session.</summary>
    private async Task<HttpClient> OpenKiwibiAsync(HttpClient browser)
    {
        var url = (await (await browser.PostAsync("/api/space/kiwibi", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.StartsWith("https://app.kiwibi.example/sandbox#", url);
        var kiwibi = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(kiwibi, await kiwibi.PostAsJsonAsync("/api/auth/sandbox", new CodeRequest(url.Split('#')[1])));
        return kiwibi;
    }

    private sealed record MyCardSeen(string Id, string Key, string? Code, JournalLine[] Journal);

    [Fact]
    public async Task Ma_carte_se_relie_avec_son_code_et_son_journal_montre_ce_qu_elle_envoie_et_ce_que_Kiwibi_refuse()
    {
        var (browser, _, _) = await VisitAsync();
        var mine = (await browser.GetFromJsonAsync<MyCardSeen>("/api/space/my-card", Json))!;
        Assert.Equal($"mqtts://{mine.Id}:{mine.Key}@127.0.0.1:8885/{CloudFixture.Root}", mine.Code!.Split('#')[0]);
        Assert.Empty(mine.Journal);

        // Le programme du visiteur, ici un simulateur, avec l'identifiant et la clé donnés.
        await using var device = cloud.Connectable(new Kiwibi.Application.Devices.DeviceKeyView(mine.Id, mine.Key, null));
        device.Contract = """{ "contract": 1, "model": "my_probe", "name": "Ma sonde", "measures": [{ "code": "temperature", "name": "Température", "unit": "°C" }], "orders": [] }""";
        async Task<JournalLine[]> JournalAsync() => (await browser.GetFromJsonAsync<MyCardSeen>("/api/space/my-card", Json))!.Journal;
        // Le compte de lecture vient d'être coupé par Mosquitto (droit ajouté) : il revient en quelques secondes.
        await CloudFixture.UntilAsync(async () =>
        {
            if (!device.IsConnected) await device.ConnectAsync();
            await device.MeasureAsync(new() { ["temperature"] = 21.5 });
            var lines = await JournalAsync();
            return lines.Any(l => l.Kind == "telemetry") && lines.Any(l => l.Kind == "ack");
        }, "la mesure et son accusé dans le journal", 30);
        var journal = await JournalAsync();
        var contract = Assert.Single(journal, l => l.Kind == "contract");
        Assert.Equal(("Ma sonde (my_probe)", null as string), (contract.Text, contract.Problem));
        Assert.Equal([1, 0, 0], contract.Counts!);
        Assert.Contains(journal, l => l.Kind == "telemetry" && l.FromCard && l.Text.Contains("21.5") && l.Problem is null);
        Assert.Contains(journal, l => l.Kind == "ack" && !l.FromCard);

        // Ce que Kiwibi refuse : une mesure sans valeurs, puis un message pas chiffré.
        var raw = await cloud.RawAsync(new Kiwibi.Application.Devices.DeviceKeyView(mine.Id, mine.Key, null));
        var topics = new Kiwibi.Core.Messages.Topics(CloudFixture.Root);
        var secret = Kiwibi.Core.DeviceKey.Secret(mine.Key);
        var bad = topics.Telemetry(mine.Id);
        await raw.PublishAsync(new MQTTnet.MqttApplicationMessageBuilder().WithTopic(bad)
            .WithPayload(Kiwibi.Core.Messages.MessageSeal.Close(secret, bad, System.Text.Encoding.UTF8.GetBytes("""{"id":"x"}"""))).Build());
        await raw.PublishAsync(new MQTTnet.MqttApplicationMessageBuilder().WithTopic(topics.Event(mine.Id)).WithPayload("{}"u8.ToArray()).Build());
        await CloudFixture.UntilAsync(async () => (await JournalAsync()).Any(l => l.Kind == "unreadable"), "le message illisible", 15);
        Assert.Contains(await JournalAsync(), l => l.Kind == "telemetry" && l.Problem is not null);
        raw.Dispose();
    }

    [Fact]
    public async Task Un_visiteur_ouvre_son_espace_par_le_lien_de_son_e_mail_et_entre_dans_Kiwibi()
    {
        var (browser, email, space) = await VisitAsync();
        Assert.InRange(space.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24));
        Assert.Equal(DemoSeed.Default.Cards.Select(c => c.Name), space.Cards.Select(c => c.Name));
        var mail = _host.Mails.LastTo(email)!;
        Assert.Contains("24", string.Join(" ", mail.Content.Paragraphs));

        // Les cartes se relient et se décrivent ; Kiwibi écrit ensuite le contenu de départ.
        var id = await SpaceOfAsync(email);
        await CloudFixture.UntilAsync(async () => (await SpaceAsync(browser)).Cards.All(c => c.State == CardState.Online), "les cartes en ligne", 30);
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.Favorites.IgnoreQueryFilters().AnyAsync(f => f.AccountId == id)), "le contenu de départ", 45);
        Assert.Equal(DemoSeed.Default.Rules.Length, await cloud.QueryAsync(db => db.AlertRules.IgnoreQueryFilters().CountAsync(r => r.AccountId == id)));
        // Le bac à sable note la date juste après la réponse de Kiwibi.
        await CloudFixture.UntilAsync(() => _host.QueryAsync(async db => await db.Spaces.Where(s => s.Id == id).Select(s => s.SeededAt).SingleAsync() is not null), "la date du contenu de départ");

        var kiwibi = await OpenKiwibiAsync(browser);
        // Les cartes virtuelles, et « Ma carte », qui attend le programme du visiteur.
        Assert.Equal(DemoSeed.Default.Cards.Length + 1, (await kiwibi.GetFromJsonAsync<JsonElement>("/api/devices")).GetProperty("page").GetProperty("total").GetInt32());

        // Le même lien, plus tard : le même espace, avec la même fin.
        var again = _host.CreateClient();
        var reopened = await (await again.PostAsJsonAsync("/api/enter", new EnterRequest(_host.LastLink(email)))).Content.ReadFromJsonAsync<SpaceView>(Json);
        Assert.Equal(space.ExpiresAt, reopened!.ExpiresAt);
        Assert.Equal(1, await _host.QueryAsync(db => db.Spaces.CountAsync(s => s.Email == email)));

        // Effacé depuis Kiwibi une fois rempli : tout part, contenu de départ compris.
        var erased = await kiwibi.PostAsJsonAsync("/api/me/delete", new { password = (string?)null });
        Assert.True(erased.StatusCode == HttpStatusCode.NoContent, await erased.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task La_fiche_d_une_carte_montre_ce_qu_elle_recoit_et_se_touche_comme_la_vraie()
    {
        var (browser, email, _) = await VisitAsync();
        var id = await SpaceOfAsync(email);
        await CloudFixture.UntilAsync(async () => (await SpaceAsync(browser)).Cards.All(c => c.State == CardState.Online), "les cartes en ligne", 30);
        var kiwibi = await OpenKiwibiAsync(browser);
        var (ronde, compagnon, camera) = (Device("ronde"), Device("compagnon"), Device("camera"));
        string Device(string profile) => DemoCards.Id(CloudFixture.SandboxSecret, id, profile);

        // Un réglage envoyé depuis Kiwibi s'affiche sur la fiche, et l'ordre est noté. Kiwibi doit d'abord avoir lu le contrat.
        await CloudFixture.UntilAsync(async () => (await kiwibi.GetFromJsonAsync<JsonElement>($"/api/devices/{ronde}"))
            .GetProperty("capabilities").EnumerateArray().Any(c => c.GetString() == "brightness"), "le contrat de la montre", 30);
        var sent = await kiwibi.PostAsJsonAsync($"/api/devices/{ronde}/commands", new CommandRequest("brightness", new() { ["value"] = "40" }));
        Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync());
        await CloudFixture.UntilAsync(async () => (await SheetAsync(browser, "ronde")).Settings.Any(s => s.Code == "brightness" && s.Value.StartsWith("40")), "le réglage sur la fiche", 30);
        var watch = await SheetAsync(browser, "ronde");
        // Le contenu de départ (programmations, scénarios) peut envoyer d'autres ordres en même temps : on cherche le nôtre.
        var brightness = watch.Settings.Single(s => s.Code == "brightness").Name;
        Assert.Contains(watch.Orders, o => o.Name == brightness && o.Ok);

        // Une ampoule de la passerelle, et ses événements ; un événement fait arriver dans Kiwibi.
        await CloudFixture.UntilAsync(async () => (await SheetAsync(browser, "passerelle")).Lamps.Count > 0, "les ampoules de la passerelle", 15);
        var display = await SheetAsync(browser, "compagnon");
        Assert.Contains(display.Events, e => e.Type == "window_open");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsJsonAsync("/api/space/cards/compagnon/events", new EventRequest("window_open"))).StatusCode);
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().AnyAsync(e => e.DeviceId == compagnon && e.Signal == "window_open")), "l'événement dans Kiwibi", 30);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/api/space/cards/compagnon/events", new EventRequest("inconnu"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync("/api/space/cards/inconnue/unplug", null)).StatusCode);

        // Une mesure réglée à la main reste dans ses bornes.
        var temperature = display.Measures.Single(m => m.Code == "temperature");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PutAsJsonAsync("/api/space/cards/compagnon/measures/temperature", new MeasureRequest(999))).StatusCode);
        Assert.Equal(temperature.Max, (await SheetAsync(browser, "compagnon")).Measures.Single(m => m.Code == "temperature").Value);

        // Débranchée, elle passe hors ligne dans Kiwibi et ne redémarre pas ; rebranchée, elle revient.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/api/space/cards/camera/unplug", null)).StatusCode);
        Assert.Equal(CardState.Unplugged, (await SheetAsync(browser, "camera")).State);
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db => !await db.Devices.IgnoreQueryFilters().Where(d => d.Id == camera).Select(d => d.Online).SingleAsync()), "la caméra hors ligne", 30);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/api/space/cards/camera/restart", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/api/space/cards/camera/plug", null)).StatusCode);
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == camera).Select(d => d.Online).SingleAsync()), "la caméra de retour", 30);

        // Un plantage : elle revient d'elle-même et Kiwibi en apprend la raison.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/api/space/cards/ronde/crash", null)).StatusCode);
        Assert.Equal(CardState.Restarting, (await SheetAsync(browser, "ronde")).State);
        await CloudFixture.UntilAsync(async () => (await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters()
            .Where(e => e.DeviceId == ronde && e.Signal == Kiwibi.Core.Fleet.Restarts.Event).Select(e => e.Data).ToListAsync()))
            .Any(d => d.GetValueOrDefault(Kiwibi.Core.Fleet.Restarts.Reason) == "crash"), "le plantage dans Kiwibi", 30);
        await CloudFixture.UntilAsync(async () => (await SheetAsync(browser, "ronde")).State == CardState.Online, "la montre de retour", 30);
    }

    [Fact]
    public async Task Le_visiteur_efface_son_espace_depuis_le_bac_a_sable()
    {
        var (browser, email, _) = await VisitAsync();
        var id = await SpaceOfAsync(email);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/api/space")).StatusCode);
        Assert.False(await cloud.QueryAsync(db => db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.Id == id)));
        Assert.False(await _host.QueryAsync(db => db.Spaces.AnyAsync(s => s.Id == id)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/space")).StatusCode);
    }

    [Fact]
    public async Task Un_espace_efface_depuis_Kiwibi_est_oublie_par_le_bac_a_sable()
    {
        var (browser, email, _) = await VisitAsync();
        var id = await SpaceOfAsync(email);
        var kiwibi = await OpenKiwibiAsync(browser);
        Assert.Equal(HttpStatusCode.NoContent, (await kiwibi.PostAsJsonAsync("/api/me/delete", new { password = (string?)null })).StatusCode);
        await CloudFixture.UntilAsync(() => _host.QueryAsync(async db => !await db.Spaces.AnyAsync(s => s.Id == id)), "l'oubli de l'espace");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/space")).StatusCode);
    }

    [Fact]
    public async Task Un_espace_est_efface_a_son_heure()
    {
        var (_, email, _) = await VisitAsync();
        var id = await SpaceOfAsync(email);
        await _host.QueryAsync(db => db.Spaces.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1))));
        _host.Services.GetRequiredService<SpaceReaper>().Wake();
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(async db => !await db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.Id == id)), "l'effacement");
        // Le bac à sable efface sa ligne une fois que Kiwibi a répondu : un instant après le compte.
        await CloudFixture.UntilAsync(() => _host.QueryAsync(async db => !await db.Spaces.AnyAsync(s => s.Id == id)), "l'oubli de l'espace");
    }

    [Fact]
    public async Task Un_lien_abime_une_adresse_fausse_ou_un_bac_a_sable_complet_n_ouvrent_rien()
    {
        var browser = _host.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/api/entry", new EntryRequest("pas-une-adresse"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/api/enter", new EnterRequest("abime"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/space")).StatusCode);

        var email = $"visiteur-{Guid.NewGuid():N}@example.com";
        await browser.PostAsJsonAsync("/api/entry", new EntryRequest(email));
        await LimitAsync(0);
        try
        {
            var refused = await browser.PostAsJsonAsync("/api/enter", new EnterRequest(_host.LastLink(email)));
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("complet", await refused.Content.ReadAsStringAsync());
        }
        finally { await LimitAsync(Plenty); }
        Assert.False(await _host.QueryAsync(db => db.Spaces.AnyAsync(s => s.Email == email)));
    }
}
