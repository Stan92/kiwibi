using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Kiwibi.Cloud.Api;
using Kiwibi.Application;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Notices;
using Kiwibi.Simulator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Serilog.Core;
using Serilog.Events;

namespace Kiwibi.Tests;

/// <summary>
/// Démarre Kiwibi.Cloud avec les vrais PostgreSQL et Mosquitto de compose.infrastructure.yaml, mais une
/// base et des adresses MQTT à part : les données de développement ne sont pas touchées.
/// </summary>
public sealed class CloudFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string Database = "kiwibi_tests";
    public const string Root = "kiwibi-tests";
    public const string Password = "Mot-de-passe-2-test";

    private readonly IConfiguration _settings = new ConfigurationBuilder()
        .AddUserSecrets(typeof(Program).Assembly).AddEnvironmentVariables().Build();

    public int MqttPort => 1885;

    public const string ContactEmail = "createur@contact.example";
    public const string SandboxSecret = "secret-commun-du-bac-a-sable-pour-les-essais";
    /// <summary>Celui de l'adresse où l'administration confie ses clés d'IA.</summary>
    public const string InternalSecret = "secret-interne-de-l-administration-pour-les-essais";

    /// <summary>Celui des secrets du développement s'il y en a un : la base de développement partage ce rôle.</summary>
    public string SandboxRolePassword => _settings["Kiwibi:SandboxDatabasePassword"] is { Length: > 0 } password ? password : "Role-bac-a-sable-2-essais";

    /// <summary>De même pour le rôle de la porte des capteurs.</summary>
    public string IntakeRolePassword => _settings["Kiwibi:IntakeDatabasePassword"] is { Length: > 0 } password ? password : "Role-porte-3-essais";

    public static string Connection(string user) => $"Host=127.0.0.1;Port=5430;Database={Database};Username={user}";

    /// <summary>Tout ce que le programme a écrit dans ses journaux, avec ses détails.</summary>
    public ConcurrentQueue<string> Logs { get; } = [];

    /// <summary>Les e-mails écrits par le programme : aucun ne part vraiment.</summary>
    public Outbox Mails { get; } = new();

    public sealed class Outbox : IMailer
    {
        private readonly ConcurrentQueue<Written> _mails = [];
        private readonly ConcurrentDictionary<Written, bool> _forgotten = new(ReferenceEqualityComparer.Instance);

        public Written? LastTo(string address) => _mails.LastOrDefault(m => m.To == address && !_forgotten.ContainsKey(m));

        public List<Written> AllTo(string address) => [.. _mails.Where(m => m.To == address && !_forgotten.ContainsKey(m))];

        /// <summary>Les essais qui attendent qu'aucun e-mail n'arrive ne voient plus celui-ci.</summary>
        public void Forget(Written mail) => _forgotten[mail] = true;

        public Task<bool> SendAsync(Mail mail, CancellationToken stop)
        {
            _mails.Enqueue(Written.Of(mail));
            return Task.FromResult(true);
        }

        public void Enqueue(Mail mail) => _mails.Enqueue(Written.Of(mail));
    }

    private sealed class Collector(ConcurrentQueue<string> lines) : ILogEventSink
    {
        public void Emit(LogEvent line) => lines.Enqueue(
            $"{line.RenderMessage()} {string.Join(' ', line.Properties.Select(p => $"{p.Key}={p.Value}"))} {line.Exception}");
    }

    /// <summary>À la place des services de notification : rien ne sort, et chaque demande reçue est gardée.</summary>
    public PushService Pushes { get; } = new();

    public sealed class PushService : HttpMessageHandler
    {
        public sealed record Received(string Endpoint, string? Identity, string? Encoding, int Length);

        private readonly ConcurrentQueue<Received> _received = [];

        public List<Received> To(string endpoint) => [.. _received.Where(r => r.Endpoint == endpoint)];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var endpoint = request.RequestUri!.AbsoluteUri;
            _received.Enqueue(new Received(
                endpoint, request.Headers.Authorization?.Scheme, request.Content?.Headers.ContentEncoding.SingleOrDefault(),
                (await request.Content!.ReadAsByteArrayAsync(stop)).Length));
            // Un navigateur qui s'est désabonné : le service répond que l'adresse n'existe plus.
            return new HttpResponseMessage(endpoint.Contains("parti") ? System.Net.HttpStatusCode.Gone : System.Net.HttpStatusCode.Created);
        }

        protected override void Dispose(bool disposing) { }   // partagé par tous les essais
    }

    /// <summary>À la place des outils des clients : rien ne sort, chaque webhook reçu est gardé, et la réponse se choisit par adresse.</summary>
    public HookService Hooks { get; } = new();

    public sealed class HookService : HttpMessageHandler
    {
        public sealed record Received(string Url, Dictionary<string, string> Headers, string Body);

        private readonly ConcurrentQueue<Received> _received = [];
        private readonly ConcurrentDictionary<string, (System.Net.HttpStatusCode Status, TimeSpan? RetryAfter)> _answers = [];

        public List<Received> To(string url) => [.. _received.Where(r => r.Url == url)];

        public void Answer(string url, System.Net.HttpStatusCode status, TimeSpan? retryAfter = null) => _answers[url] = (status, retryAfter);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var url = request.RequestUri!.AbsoluteUri;
            var headers = request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
            _received.Enqueue(new Received(url, headers, await request.Content!.ReadAsStringAsync(stop)));
            var (status, retryAfter) = _answers.GetValueOrDefault(url, (System.Net.HttpStatusCode.OK, null));
            var response = new HttpResponseMessage(status);
            if (retryAfter is { } delay) response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(delay);
            return response;
        }

        protected override void Dispose(bool disposing) { }   // partagé par tous les essais
    }

    /// <summary>À la place de la base des adresses IP : deux adresses seulement ont un lieu.</summary>
    /// <summary>Le second avis sur les photos. Sans score annoncé pour une photo, il n'en a pas : rien ne change.</summary>
    public sealed class Eyes : Kiwibi.Application.Infrastructure.Vision.IPersonDetector
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _scores = [];

        public int Threshold => 15;
        public void Sees(byte[] jpeg, int score) => _scores[Convert.ToHexString(jpeg)] = score;
        public int? Score(ReadOnlyMemory<byte> jpeg) => _scores.TryGetValue(Convert.ToHexString(jpeg.Span), out var score) ? score : null;
    }

    public Eyes Vision { get; } = new();

    /// <summary>À la place des services d'IA : la clé dit elle-même ce qu'ils en pensent. Aucun n'est interrogé.</summary>
    public sealed class KeyDesk : Kiwibi.Application.Ai.IAiKeyChecker
    {
        public System.Collections.Concurrent.ConcurrentBag<string> Asked { get; } = [];

        public Task<Kiwibi.Application.Ai.AiKeyCheck> CheckAsync(Kiwibi.Core.Ai.AiProvider provider, string key, CancellationToken stop)
        {
            Asked.Add(key);
            return Task.FromResult(key.Contains("refusee") ? Kiwibi.Application.Ai.AiKeyCheck.Refused
                : key.Contains("muette") ? Kiwibi.Application.Ai.AiKeyCheck.Unreachable : Kiwibi.Application.Ai.AiKeyCheck.Valid);
        }
    }

    public KeyDesk AiKeys { get; } = new();

    /// <summary>À la place du serveur d'un compte : le nom du modèle dit ce qui lui arrive, et aucun n'est appelé.</summary>
    public sealed class OwnDesk : Kiwibi.Application.Ai.IOwnAiProbe
    {
        public System.Collections.Concurrent.ConcurrentBag<(string Url, string? Key)> Asked { get; } = [];

        public Task<Kiwibi.Application.Ai.OwnAiModels> ListAsync(string url, string? key, CancellationToken stop)
        {
            Asked.Add((url, key));
            var found = Kiwibi.Core.Ai.OwnAi.Candidates(url)[^1];
            return Task.FromResult(key == "refusee" ? new Kiwibi.Application.Ai.OwnAiModels(found, [], Kiwibi.Application.Ai.OwnAiProblem.Key)
                : new(found, ["granite", "petit"], null));
        }

        public Task<Kiwibi.Application.Ai.OwnAiProblem?> TryAsync(string url, string? key, string model, CancellationToken stop) =>
            Task.FromResult<Kiwibi.Application.Ai.OwnAiProblem?>(model == "petit" ? Kiwibi.Application.Ai.OwnAiProblem.Memory : null);
    }

    public OwnDesk OwnAis { get; } = new();

    /// <summary>Les réponses des services d'IA, écrites d'avance par chaque essai.</summary>
    public Brain Brain { get; } = new();

    /// <summary>À la place d'Open-Meteo : il retient les positions demandées et répond toujours pareil.</summary>
    public sealed class Skies : Kiwibi.Application.Weather.IWeather
    {
        public System.Collections.Concurrent.ConcurrentBag<(double Latitude, double Longitude)> Asked { get; } = [];

        public Task<Kiwibi.Application.Weather.Forecast> ForecastAsync(double latitude, double longitude, CancellationToken stop)
        {
            Asked.Add((latitude, longitude));
            return Task.FromResult(new Kiwibi.Application.Weather.Forecast(
                new("2026-12-23 18:00", 63, 7.5, 88, 12),
                [new("2026-12-23", 63, 4.1, 8.2, 6.3, 90, 25), new("2026-12-24", 0, -2.5, 5, 0, 5, 10)]));
        }
    }

    public Skies Weather { get; } = new();

    /// <summary>À la place du serveur vidéo : la vidéo d'une caméra est là dès que l'essai le dit.</summary>
    public sealed class Videos : Kiwibi.Application.Live.IVideoServer
    {
        public sealed record Asked(string Path, string User, string Key);

        public ConcurrentDictionary<string, bool> Sending { get; } = [];
        public ConcurrentQueue<Asked> Offers { get; } = [];
        public ConcurrentBag<string> Closed { get; } = [];

        public Task<Kiwibi.Application.Live.VideoAnswer?> OfferAsync(string path, string user, string key, string offer, CancellationToken stop)
        {
            Offers.Enqueue(new Asked(path, user, key));
            return Task.FromResult(Sending.ContainsKey(path) ? new Kiwibi.Application.Live.VideoAnswer("v=0 réponse", $"lecture-{user}") : null);
        }

        public Task CloseAsync(string session, CancellationToken stop)
        {
            Closed.Add(session);
            return Task.CompletedTask;
        }
    }

    public Videos Video { get; } = new();

    public Microsoft.Extensions.Caching.Distributed.IDistributedCache Cache =>
        Services.GetRequiredService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>();

    private sealed class KnownPlaces : IIpLocator
    {
        public string? Locate(string? address) => address switch
        {
            "203.0.113.50" => "Testville, France", "198.51.100.7" => "Ailleurs, Allemagne", _ => null,
        };
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Kiwibi", $"Host=127.0.0.1;Port=5430;Database={Database};Username=kiwibi");
        builder.UseSetting("ConnectionStrings:Redis", "127.0.0.1:6381,defaultDatabase=1");   // à part des données de développement
        builder.UseSetting("Kiwibi:OpenRegistration", "true");
        builder.UseSetting("Kiwibi:PublicUrl", "https://kiwibi.example");
        builder.UseSetting("ForwardedHeaders_Enabled", "true");   // comme en ligne, derrière nginx : l'adresse du visiteur est transmise
        builder.UseSetting("Kiwibi:Mqtt:Port", MqttPort.ToString());
        builder.UseSetting("Kiwibi:Mqtt:Root", Root);
        builder.UseSetting("Kiwibi:Mqtt:DeviceUrl", "mqtts://127.0.0.1:8885");
        builder.UseSetting("Kiwibi:Mqtt:DeviceCertificate", Path.Combine(
            AppContext.BaseDirectory, "../../../../../docker/mosquitto/certificates/ca.crt"));
        builder.UseSetting("Kiwibi:MeasurementRetentionMonths", "24");
        builder.UseSetting("Kiwibi:EventRetentionMonths", "36");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Debug");
        builder.UseSetting("Kiwibi:Security:SignUpMinimumSeconds", "0");   // le délai du formulaire a son propre essai
        builder.UseSetting("Smtp:Serveur", "");   // sinon, celui des réglages servirait à envoyer de vrais e-mails
        // Le bac à sable (SandboxHost) : le secret commun, et le mot de passe de son rôle dans la base.
        builder.UseSetting("Kiwibi:Sandbox:Secret", SandboxSecret);
        builder.UseSetting("Kiwibi:InternalSecret", InternalSecret);
        builder.UseSetting("Kiwibi:Sandbox:Url", "https://sandbox.kiwibi.example");
        builder.UseSetting("Kiwibi:SandboxDatabasePassword", SandboxRolePassword);
        builder.UseSetting("Kiwibi:IntakeDatabasePassword", IntakeRolePassword);
        builder.UseSetting("Kiwibi:Intake:Host", "capteurs.kiwibi.example");
        builder.UseSetting("Kiwibi:Intake:Url", "https://capteurs.kiwibi.example");
        builder.UseSetting("Kiwibi:Intake:MaxSensors", "5");
        builder.ConfigureServices(services =>
        {
            // Les essais font passer le guetteur des alertes eux-mêmes, à l'heure qu'ils veulent : un passage de plus, à l'heure
            // réelle, commencerait un décompte trop tôt.
            services.Remove(services.Single(d => d.ImplementationFactory is Func<IServiceProvider, AlertWatcher> && d.ServiceType == typeof(IHostedService)));
            services.Remove(services.Single(d => d.ImplementationFactory is Func<IServiceProvider, Kiwibi.Application.Faults.FaultWatcher> && d.ServiceType == typeof(IHostedService)));
            // L'envoi des messages aussi : il efface ce qu'il a envoyé, parfois avant que l'essai l'ait compté.
            services.Remove(services.Single(d => d.ImplementationFactory is Func<IServiceProvider, NoticeSender> && d.ServiceType == typeof(IHostedService)));
            services.AddSingleton<ILogEventSink>(new Collector(Logs));
            services.AddSingleton<IIpLocator>(new KnownPlaces());
            services.AddSingleton<Kiwibi.Application.Infrastructure.Vision.IPersonDetector>(Vision);
            services.AddSingleton<Kiwibi.Application.Ai.IAiKeyChecker>(AiKeys);
            services.AddSingleton<Kiwibi.Application.Ai.IOwnAiProbe>(OwnAis);
            services.AddSingleton<Kiwibi.Application.Ai.IAiClients>(Brain);
            services.AddSingleton<Kiwibi.Application.Weather.IWeather>(Weather);
            services.AddSingleton<Kiwibi.Application.Live.IVideoServer>(Video);
            services.AddHttpClient(nameof(Kiwibi.Application.Infrastructure.Push.WebPushSender)).ConfigurePrimaryHttpMessageHandler(() => Pushes);
            services.AddHttpClient(Kiwibi.Application.Infrastructure.Webhooks.WebhookClient.Name).ConfigurePrimaryHttpMessageHandler(() => Hooks);
            services.AddSingleton(provider => new AccountMails(Mails, new Uri("https://kiwibi.example/"), provider.GetRequiredService<Kiwibi.Application.Notifications.UnsubscribeTokens>()));
            services.AddSingleton<IMailer>(Mails);
        });
        builder.UseSetting("Kiwibi:Monitoring:LokiUrl", "");
        builder.UseSetting("Kiwibi:Monitoring:PrometheusUrl", "");
        builder.UseSetting("Kiwibi:Geocoding:Url", "");   // les tests n'interrogent aucun serveur extérieur
        builder.UseSetting("Kiwibi:Radio:DirectoryUrl", "");
        builder.UseSetting("Kiwibi:Live:VideoUrl", "http://video.example");   // jamais appelé : voir Videos
        builder.UseSetting("Kiwibi:Weather:Url", "");
        builder.UseSetting("Kiwibi:Machines:ModelsUrl", "");
        builder.UseSetting("Kiwibi:Unusual:Shown", "true");
        builder.UseSetting("Kiwibi:Contact:Email", ContactEmail);
        builder.UseSetting("Kiwibi:Contact:Phone", "01 02 03 04 05");
        builder.UseSetting("Kiwibi:Geolocation:Directory", "");
        builder.UseSetting("Kiwibi:Vision:Directory", "");   // le vrai modèle fait 36 Mo : les tests ont le leur
    }

    public async Task InitializeAsync()
    {
        var admin = new NpgsqlConnectionStringBuilder("Host=127.0.0.1;Port=5430;Database=postgres;Username=kiwibi")
        {
            Password = _settings["Kiwibi:DatabasePassword"], Pooling = false,
        };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {Database} WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
        // Les appareils de la série précédente disparaissent avec la base : leurs accès à Mosquitto aussi.
        await Kiwibi.Simulator.TestRoot.ClearAsync("127.0.0.1", MqttPort, "kiwibi-cloud", _settings["Kiwibi:Mqtt:Password"] ?? "", Root);
        // Démarre le programme, qui recrée la base.
        var mqtt = Services.GetRequiredService<MqttConnection>();
        await UntilAsync(() => Task.FromResult(mqtt.IsReady), "la liaison avec Mosquitto");
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    /// <summary>Un membre invité par <paramref name="by"/>, avec ce rôle et ces lieux, connecté.</summary>
    public async Task<HttpClient> MemberAsync(HttpClient by, string email, Kiwibi.Application.Domain.MemberRole role, params Guid[] places)
    {
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
        };
        var sent = await by.PostAsJsonAsync("/api/users", new AddUserRequest("Membre", email, role, places), json);
        sent.EnsureSuccessStatusCode();
        var invitation = (await sent.Content.ReadFromJsonAsync<Kiwibi.Application.Users.InvitationView>(json))!;
        var client = CreateClient();
        await UseTokenAsync(client, await client.PostAsJsonAsync(
            "/api/auth/invitation/accept", new AcceptInvitationRequest(invitation.Token, Password)));
        return client;
    }

    /// <summary>Un collaborateur de Kiwibi entré dans ce compte par un accès d'assistance, modifications permises.</summary>
    public async Task<HttpClient> AssistanceAsync(HttpClient owner)
    {
        var opened = await owner.PostAsJsonAsync("/api/me/assistance", new OpenAssistanceRequest(24, null, false, true, Password));
        opened.EnsureSuccessStatusCode();
        var grant = (await opened.Content.ReadFromJsonAsync<Kiwibi.Application.Support.AssistanceView>())!.Id;
        var code = Guid.NewGuid().ToString("N");
        await QueryAsync(async db =>
        {
            db.SupportTickets.Add(new Kiwibi.Application.Domain.SupportTicket
            {
                Hash = Kiwibi.Application.Infrastructure.Security.SessionService.Hash(code), GrantId = grant,
                OperatorId = Guid.NewGuid(), Operator = "Camille", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2),
            });
            return await db.SaveChangesAsync();
        });
        var client = CreateClient();
        await UseTokenAsync(client, await client.PostAsJsonAsync("/api/auth/assistance", new CodeRequest(code)));
        return client;
    }

    /// <summary>Un nouvel utilisateur connecté, avec son propre compte.</summary>
    public async Task<HttpClient> NewUserAsync(string? email = null)
    {
        var client = CreateClient();
        await UseTokenAsync(client, await SignUpAsync(client, email ?? $"{Guid.NewGuid():N}@example.com"));
        return client;
    }

    /// <summary>S'inscrit, puis ouvre le lien de l'e-mail reçu : la réponse est celle de la connexion qui suit.</summary>
    public async Task<HttpResponseMessage> SignUpAsync(HttpClient client, string email, string account = "Compte de test")
    {
        var registered = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("Test", account, email, Password, await FormAsync(client)));
        Assert.Equal(HttpStatusCode.Accepted, registered.StatusCode);
        var confirmed = await client.PostAsJsonAsync("/api/auth/register/confirm", new ConfirmSignUpRequest(SignUpToken(email)));
        Mails.Forget(Mails.LastTo(email)!);   // il fait partie de l'inscription, pas de ce que l'essai observe
        return confirmed;
    }

    /// <summary>Le ticket du formulaire d'inscription, donné avec les options de la page.</summary>
    public static async Task<string> FormAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/auth/options")).GetProperty("form").GetString()!;

    /// <summary>Le jeton du dernier lien de confirmation d'inscription envoyé à cette adresse.</summary>
    public string SignUpToken(string email) =>
        Mails.LastTo(email) is { Subject: "Confirmez votre inscription à Kiwibi" } mail
            ? mail.Content.Button!.Url.Split('#')[1] : throw new InvalidOperationException("Aucun lien d'inscription reçu");

    /// <summary>Les demandes suivantes de ce client portent le jeton d'accès reçu.</summary>
    public static async Task UseTokenAsync(HttpClient client, HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var signedIn = await response.Content.ReadFromJsonAsync<SignInResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", signedIn!.AccessToken);
    }

    /// <summary>Une liaison MQTT brute, pour envoyer ce qu'une carte normale n'enverrait pas. Refusée : l'exception le dit.</summary>
    public async Task<MQTTnet.IMqttClient> RawAsync(Kiwibi.Application.Devices.DeviceKeyView access)
    {
        var client = new MQTTnet.MqttClientFactory().CreateMqttClient();
        var result = await client.ConnectAsync(new MQTTnet.MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", MqttPort)
            .WithClientId(access.DeviceId).WithCredentials(access.DeviceId, Kiwibi.Core.DeviceKey.Password(access.Key)).Build());
        if (result.ResultCode != MQTTnet.MqttClientConnectResultCode.Success) throw new UnauthorizedAccessException(result.ResultCode.ToString());
        return client;
    }

    public SimulatedDevice Connectable(DeviceKeyView access) =>
        new(access.DeviceId, access.Key, "127.0.0.1", MqttPort, Root) { RebootTime = TimeSpan.FromMilliseconds(300) };

    /// <summary>Accès direct à la base, sans limite de compte : pour vérifier ce qui est vraiment écrit.</summary>
    public async Task<T> QueryAsync<T>(Func<KiwibiDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<KiwibiDbContext>());
    }

    /// <summary>Écrit en base au nom du compte de cet appareil : la base refuse d'écrire pour un autre compte que le courant.</summary>
    public Task AsAccountOfAsync(string device, Func<KiwibiDbContext, Task> write) => InAccountOfAsync(device, async services =>
    {
        var db = services.GetRequiredService<KiwibiDbContext>();
        await write(db);
        await db.SaveChangesAsync();
    });

    /// <summary>Avec les services du serveur, dans le compte de cette carte.</summary>
    public async Task InAccountOfAsync(string device, Func<IServiceProvider, Task> act)
    {
        var account = await QueryAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.IgnoreQueryFilters(db.Devices).Where(d => d.Id == device).Select(d => d.AccountId)));
        await using var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Kiwibi.Application.CurrentAccount>().Id = account;
        await act(scope.ServiceProvider);
    }

    /// <summary>Ce que la personne de cette adresse veut recevoir d'une catégorie.</summary>
    public Task<int> ChooseAsync(string email, Kiwibi.Core.Notifications.Topic topic, bool mail, bool push) => QueryAsync(async db =>
    {
        var id = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.Users.Where(u => u.Email == email).Select(u => u.Id));
        await Kiwibi.Application.Notifications.NotificationChoices.SetChoiceAsync(db, id, topic, new(mail, push), CancellationToken.None);
        return await db.SaveChangesAsync();
    });

    public static async Task UntilAsync(Func<Task<bool>> condition, string what, int seconds = 15)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; await Task.Delay(50))
            if (await condition()) return;
        Assert.Fail($"Attendu en vain : {what}");
    }
}

/// <summary>Une seule application démarrée pour toutes les classes de tests.</summary>
[CollectionDefinition(nameof(CloudCollection))]
public sealed class CloudCollection : ICollectionFixture<CloudFixture>;

/// <summary>Un e-mail tel que son destinataire le lit, dans sa langue.</summary>
public sealed record Written(string To, string ToName, string Subject, WrittenContent Content, bool Limited, string? Language,
    IReadOnlyList<MailAttachment> Attachments, MailPerson? ReplyTo = null)
{
    public static Written Of(Mail mail)
    {
        string In(Text text) => text.In(mail.Language);
        var c = mail.Content;
        return new(mail.To, mail.ToName, In(mail.Subject), new WrittenContent(In(c.Title), [.. c.Paragraphs.Select(In)], In(c.Note),
            c.Button is { } button ? new WrittenButton(In(button.Label), button.Url) : null,
            c.Table is { } table ? new WrittenTable([.. table.Headers.Select(In)], table.Rows) : null, c.Unsubscribe), mail.Limited, mail.Language,
            mail.Attachments ?? [], mail.ReplyTo);
    }
}

/// <param name="Unsubscribe">Le jeton du lien « Ne plus recevoir ces e-mails » d'un e-mail facultatif.</param>
public sealed record WrittenContent(string Title, string[] Paragraphs, string Note, WrittenButton? Button, WrittenTable? Table, string? Unsubscribe = null);
public sealed record WrittenButton(string Label, string Url);
public sealed record WrittenTable(string[] Headers, string[][] Rows);
