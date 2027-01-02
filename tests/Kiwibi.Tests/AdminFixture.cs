using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using NSubstitute;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>
/// L'administration, sur sa propre base d'essai. La base est d'abord mise à jour comme le fait Kiwibi.Cloud (ses
/// migrations, le mot de passe du rôle de l'administration), puis l'administration démarre avec son propre rôle.
/// </summary>
public sealed class AdminFixture : WebApplicationFactory<Kiwibi.Admin.Program>, IAsyncLifetime
{
    private const string Database = "kiwibi_admin_tests";
    public const string Password = "Mot-de-passe-2-test";

    private readonly IConfiguration _settings = new ConfigurationBuilder()
        .AddUserSecrets(typeof(Program).Assembly).AddEnvironmentVariables().Build();

    /// <summary>Celui des secrets du développement s'il y en a un : la base de développement partage ce rôle.</summary>
    public string RolePassword => _settings["Kiwibi:AdminDatabasePassword"] is { Length: > 0 } password ? password : "Role-admin-2-essais";

    public string Connection(string user, string? password) => new NpgsqlConnectionStringBuilder(
        $"Host=127.0.0.1;Port=5430;Database={Database};Username={user}") { Password = password, Pooling = false }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Admin", $"Host=127.0.0.1;Port=5430;Database={Database};Username=kiwibi_admin");
        builder.UseSetting("Kiwibi:AdminDatabasePassword", RolePassword);
        builder.UseSetting("Kiwibi:PublicUrl", "https://admin.kiwibi.example");
        builder.UseSetting("Kiwibi:Admin:AppUrl", "https://app.kiwibi.example/");
        builder.UseSetting("Kiwibi:KeysDirectory", "");
        builder.UseSetting("Kiwibi:Monitoring:LokiUrl", "");
        builder.UseSetting("Kiwibi:Monitoring:PrometheusUrl", "");
        // Le serveur d'essai n'a pas d'adresse : toutes les questions des essais compteraient ensemble.
        builder.UseSetting("Kiwibi:Ai:QuestionsPerMinute", "100000");
        // Les e-mails ne partent pas : ils sont gardés pour que les essais suivent leurs liens.
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(new OperatorMails(Mailer, new Uri("https://admin.kiwibi.example/")));
            services.AddSingleton(Mailer);
            services.AddSingleton<Kiwibi.Application.Ai.IAiKeyChecker>(AiKeys);
            services.AddSingleton<Kiwibi.Application.Ai.IAiClients>(Brain);
            // « État du service » ne se vérifie pas seul : les essais l'appellent, à l'heure qu'ils veulent.
            services.AddSingleton<IServiceProbes>(Machine);
            services.AddSingleton<Kiwibi.Admin.Compatibility.IZigbeeLibrary>(Zigbee);
            services.Remove(services.Single(d => d.ImplementationFactory is Func<IServiceProvider, ServiceWatcher> && d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)));
            services.Remove(services.Single(d => d.ImplementationFactory is Func<IServiceProvider, PublicStatusBoard> && d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)));
        });
    }

    /// <summary>À la place des services d'IA, comme pour Kiwibi.</summary>
    public CloudFixture.KeyDesk AiKeys { get; } = new();
    public Brain Brain { get; } = new();

    public FakeServer Machine { get; } = new();

    /// <summary>À la place du registre npm.</summary>
    public FakeZigbeeLibrary Zigbee { get; } = new();

    public sealed class FakeZigbeeLibrary : Kiwibi.Admin.Compatibility.IZigbeeLibrary
    {
        public string Version { get; set; } = "";
        public string[] Lines { get; set; } = [];
        public Exception? Failure { get; set; }
        public int Read { get; private set; }
        public bool Enabled => true;
        public Task<string> LatestAsync(CancellationToken stop) => Failure is { } e ? Task.FromException<string>(e) : Task.FromResult(Version);
        public Task<string[]> ReadAsync(string version, CancellationToken stop)
        {
            Read++;
            return Task.FromResult(Lines);
        }
    }

    /// <summary>Un serveur imaginaire, que les essais mettent en panne.</summary>
    public sealed class FakeServer : IServiceProbes
    {
        public HashSet<string> Down { get; } = [];
        public long Free { get; set; } = 700;
        public IReadOnlyList<ServiceTarget> Targets { get; } = [new("mosquitto", "", true), new("video", "", false), new("kiwibi", "", false)];
        public IReadOnlyList<(string Name, string Host, int Port)> Certificates { get; } = [("app.kiwibi.example", "app.kiwibi.example", 443), ("cards", "cards", 8883)];
        public Task<bool> AnswersAsync(ServiceTarget target, CancellationToken stop) => Task.FromResult(!Down.Contains(target.Name));
        public Task<DateTimeOffset?> CertificateEndAsync(string host, int port, CancellationToken stop) => Task.FromResult<DateTimeOffset?>(Down.Contains(host) ? null : DateTimeOffset.UtcNow.AddYears(1));
        public Task<bool?> MailServerAnswersAsync(CancellationToken stop) => Task.FromResult<bool?>(!Down.Contains("mails"));
        public MachineState Machine(DateTimeOffset now) => new(Free, 1000, 4, 16, now.AddDays(-30));
    }

    /// <summary>Ce que feraient « backup.sh » ou Kiwibi : une écriture avec le propriétaire de la base.</summary>
    public async Task OwnerAsync(FormattableString sql)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Database.ExecuteSqlInterpolatedAsync(sql);
    }

    public IMailer Mailer { get; } = CreateMailer();

    private static IMailer CreateMailer()
    {
        var mailer = Substitute.For<IMailer>();
        mailer.SendAsync(Arg.Any<Mail>(), Arg.Any<CancellationToken>()).Returns(true);
        return mailer;
    }

    /// <summary>Le jeton du dernier lien envoyé à cette adresse.</summary>
    public string LastLink(string email)
    {
        var mail = Mailer.ReceivedCalls().Select(c => c.GetArguments()[0]).OfType<Mail>().Last(m => m.To == email);
        return mail.Content.Button!.Url.Split('#')[1];
    }

    public async Task SetRoleAsync(string email, OperatorRole role)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Users.Where(o => o.Email == email)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.Role, role));
    }

    public async Task InitializeAsync()
    {
        var owner = Connection("kiwibi", _settings["Kiwibi:DatabasePassword"]);
        await using (var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(owner) { Database = "postgres" }.ConnectionString))
        {
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {Database} WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync();
        }
        // Ce que fait Kiwibi.Cloud à son démarrage.
        var services = _kiwibi = new ServiceCollection()
            .AddScoped<Kiwibi.Application.CurrentAccount>()
            // Le schéma d'Identity avec les clés d'accès, comme le règle Kiwibi.Cloud.
            .Configure<Microsoft.AspNetCore.Identity.IdentityOptions>(o => o.Stores.SchemaVersion = Microsoft.AspNetCore.Identity.IdentitySchemaVersions.Version3)
            .AddDbContext<KiwibiDbContext>(options => options.UseNpgsql(owner).AddInterceptors(SupportSignal.Instance))
            .BuildServiceProvider();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Kiwibi:AdminDatabasePassword"] = RolePassword }).Build();
        await services.PrepareKiwibiDatabaseAsync(configuration);
        // Démarre l'administration, qui crée ses propres tables.
        CreateClient().Dispose();
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    private ServiceProvider? _kiwibi;

    public sealed record Client(Guid Account, string Email, Guid User, string Device);

    /// <summary>Un compte client, écrit comme le fait Kiwibi : un super administrateur, un lieu, une carte qui s'est décrite.</summary>
    public async Task<Client> ClientAsync(string name, string placeName, string deviceName, string person = "Cliente",
        Kiwibi.Core.Accounts.AccountKind kind = Kiwibi.Core.Accounts.AccountKind.Customer)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var now = DateTimeOffset.UtcNow;
        var account = new Account { Name = name, CreatedAt = now, Kind = kind };
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new AppUser
        {
            Id = Guid.CreateVersion7(), DisplayName = person, Email = email, UserName = email, NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(), PasswordHash = "x", SecurityStamp = "x", EmailConfirmed = true,
            CreatedAt = now, FirstSignInAt = now.AddDays(-3), LastSignInAt = now.AddHours(-1),
        };
        db.AddRange(account, user, new Membership { AccountId = account.Id, UserId = user.Id, Role = MemberRole.SuperAdministrator, CreatedAt = now });
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account.Id;
        var place = new Place { AccountId = account.Id, Name = placeName, Latitude = 45.75, Longitude = 4.85, CreatedAt = now };
        var device = new Device
        {
            Id = Guid.NewGuid().ToString("N")[..12], AccountId = account.Id, PlaceId = place.Id, Name = deviceName,
            ProtectedSecret = "x", CreatedAt = now, Online = true, Version = "1.2.0", Sdk = "0.7.0",
            FirstSeenAt = now.AddDays(-2), LastSeenAt = now,
            Hardware = new("ESP32-C6", "0.2", 1, 8, "v6.1.1", new DateOnly(2026, 12, 28)),
            Sensors = [new("SONOFF", "SNZB-04P", 2)],
            Elements = [new("24d660fffe000001", "door", "Porte de la chambre")],
            Contract = new Kiwibi.Core.Catalog.DeviceContract("montre-essai", "Montre", "Atelier", [], [], Category: "watch"),
        };
        db.AddRange(place, device);
        await db.SaveChangesAsync();
        return new Client(account.Id, email, user.Id, device.Id);
    }

    /// <summary>Le client ouvre un accès d'assistance, comme depuis « Mon compte ». Rend son identifiant.</summary>
    public async Task<Guid> GrantAsync(Client client, DateTimeOffset endsAt, bool changes = false)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = client.Account;
        var grant = new SupportGrant
        {
            AccountId = client.Account, OpenedBy = client.User, OpenedAt = DateTimeOffset.UtcNow, EndsAt = endsAt, Changes = changes,
        };
        db.Add(grant);
        await db.SaveChangesAsync();
        return grant.Id;
    }

    /// <summary>Lit, avec les droits de Kiwibi, ce que l'administration a déposé.</summary>
    public async Task<T> KiwibiAsync<T>(Guid account, Func<KiwibiDbContext, Task<T>> read)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account;
        return await read(scope.ServiceProvider.GetRequiredService<KiwibiDbContext>());
    }

    /// <summary>Un lieu de plus dans un compte client, placé ou non.</summary>
    public async Task PlaceAsync(Guid account, string name, double? latitude, double? longitude)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = account;
        db.Add(new Place { AccountId = account, Name = name, Latitude = latitude, Longitude = longitude, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    /// <summary>L'appareil du client a envoyé cette mesure, et sa personne garde cet ordre en favori.</summary>
    public async Task UseAsync(Client client, string? metric = null, string? order = null)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = client.Account;
        if (metric is not null)
            db.Add(new LatestValue { AccountId = client.Account, DeviceId = client.Device, Metric = metric, Value = 1, At = DateTimeOffset.UtcNow });
        if (order is not null)
            db.Add(new Favorite { AccountId = client.Account, UserId = client.User, DeviceId = client.Device, Type = order, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    /// <summary>L'assistant de Kiwibi a noté ces besoins, comme son outil note_unanswered.</summary>
    public async Task UnansweredAsync(params (Kiwibi.Core.Ai.QuestionTopic Topic, string Need, string Language)[] needs)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        foreach (var (topic, need, language) in needs)
            db.Add(new Kiwibi.Core.Ai.UnansweredQuestion { At = DateTimeOffset.UtcNow, Topic = topic, Need = need, Language = language });
        await db.SaveChangesAsync();
    }

    /// <summary>Le client a fait autant d'appels à un service d'IA ce mois-ci.</summary>
    public async Task AiCallsAsync(Client client, int count)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        scope.ServiceProvider.GetRequiredService<CurrentAccount>().Id = client.Account;
        for (var i = 0; i < count; i++)
            db.Add(new AiCall { AccountId = client.Account, UserId = client.User, At = DateTimeOffset.UtcNow, Model = "essai" });
        await db.SaveChangesAsync();
    }

    /// <summary>Le catalogue tel que Kiwibi le montre dans une langue, relu comme après un signal de l'administration.</summary>
    public async Task<Kiwibi.Core.Catalog.Catalog> KiwibiCatalogAsync(string language)
    {
        var cache = new Kiwibi.Application.Catalogs.CatalogCache(_kiwibi!.GetRequiredService<IServiceScopeFactory>());
        return await cache.GetAsync(language, default);
    }

    /// <summary>Le catalogue tel que Kiwibi le lit.</summary>
    public async Task<Kiwibi.Core.Catalog.Catalog> KiwibiCatalogAsync()
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        return await Kiwibi.Application.Catalogs.CatalogCache.ReadAsync(scope.ServiceProvider.GetRequiredService<KiwibiDbContext>(), default);
    }

    /// <summary>Le lien d'accès, comme la commande lancée sur le serveur.</summary>
    public async Task<string> LinkAsync(string email, string? name = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<Kiwibi.Application.ICommandHandler<CreateLink, string>>()
            .HandleAsync(new CreateLink(email, name), CancellationToken.None);
        return result.Value ?? throw new InvalidOperationException(result.Error!.Message.ToString());
    }

    /// <summary>Ce que Kiwibi écrit lui-même dans sa base, avec ses droits à lui.</summary>
    public async Task AsKiwibiAsync(Func<KiwibiDbContext, Task> work)
    {
        await using var scope = _kiwibi!.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<KiwibiDbContext>());
    }

    /// <summary>Un exploitant qui a ouvert son lien, choisi son mot de passe et réglé sa double authentification : il est connecté.</summary>
    public async Task<(HttpClient Client, string Key)> NewOperatorAsync(string? email = null)
    {
        var client = CreateClient();
        var setup = await ReadAsync<SignInStep>(await client.PostAsJsonAsync("/api/auth/link/accept",
            new PasswordLinkRequest(await LinkAsync(email ?? $"{Guid.NewGuid():N}@example.com"), Password)));
        Assert.Equal(SignInStep.Setup, setup.Next);
        var key = await ReadAsync<TwoFactorSetupView>(await client.PostAsJsonAsync("/api/auth/setup", new TicketRequest(setup.Ticket)));
        var done = await client.PostAsJsonAsync("/api/auth/setup/confirm", new CodeRequest(key.Ticket, AuthTests.Totp(key.Key)));
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        _cookies.AddOrUpdate(client, done.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])
            .Single(c => c.StartsWith(OperatorSessions.Cookie + "=")));
        return (client, key.Key);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<HttpClient, string> _cookies = [];

    /// <summary>La liaison en direct d'un exploitant connecté : chaque compte annoncé est ajouté à <paramref name="accounts"/>.</summary>
    public async Task<HubConnection> LiveAsync(HttpClient client, System.Collections.Concurrent.ConcurrentQueue<string> accounts)
    {
        var connection = new HubConnectionBuilder().WithUrl(new Uri(Server.BaseAddress, Kiwibi.Admin.Live.LiveHub.Path), options =>
        {
            options.Transports = HttpTransportType.LongPolling;   // le serveur de test n'ouvre pas de vrai WebSocket
            options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
            options.Headers["Cookie"] = _cookies.TryGetValue(client, out var cookie) ? cookie : "";
        }).Build();
        connection.On<string>("changed", accounts.Enqueue);
        await connection.StartAsync();
        return connection;
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(CloudJson))!;
    }

    private static readonly System.Text.Json.JsonSerializerOptions CloudJson = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
    };
}

[CollectionDefinition(nameof(AdminCollection))]
public sealed class AdminCollection : ICollectionFixture<AdminFixture>;
