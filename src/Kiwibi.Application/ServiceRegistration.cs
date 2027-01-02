using Kiwibi.Application.Webhooks;
using Kiwibi.Application.Infrastructure.Webhooks;
using Kiwibi.Application.Trash;
using System.Reflection;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Bulletins;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Geocoding;
using Kiwibi.Application.Infrastructure.Geolocation;
using Kiwibi.Application.Infrastructure.Vision;
using Kiwibi.Application.Infrastructure.Push;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Privacy;
using Kiwibi.Application.Push;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Schedules;
using Kiwibi.Application.Infrastructure.Mailing;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Machines;
using Kiwibi.Application.Infrastructure.Radio;
using Kiwibi.Application.Infrastructure.Weather;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Machines;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Maps;
using Kiwibi.Application.Radio;
using Kiwibi.Application.Weather;
using Kiwibi.Application.Users;
using Kiwibi.Core.Messages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Kiwibi.Application.Infrastructure.Live;
using Kiwibi.Application.Live;
using StackExchange.Redis;

namespace Kiwibi.Application;

public static class ServiceRegistration
{
    /// <summary>La base, les utilisateurs et tous les cas d'usage.</summary>
    public static IServiceCollection AddKiwibi(this IServiceCollection services, IConfiguration configuration)
    {
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Kiwibi"));
        if (configuration["Kiwibi:DatabasePassword"] is { Length: > 0 } password) connection.Password = password;
        services.AddScoped<CurrentAccount>();
        services.AddSingleton<WebhookBell>();
        services.AddSingleton<WebhookSignal>();
        services.AddSingleton<WebhookTap>();
        services.AddScoped<Kiwibi.Application.History.SettingTrail>();
        services.AddDbContext<KiwibiDbContext>((provider, options) => options.UseNpgsql(connection.ConnectionString)
            .AddInterceptors(SupportSignal.Instance, provider.GetRequiredService<WebhookTap>(), provider.GetRequiredService<WebhookSignal>(),
                provider.GetRequiredService<Kiwibi.Application.History.SettingTrail>()));
        services.AddSingleton(new DatabaseConnection(connection.ConnectionString));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<CatalogCache>();
        services.AddHostedService<CatalogListener>();
        services.AddSingleton<Fleet.FleetCache>();
        services.AddHostedService<Fleet.FleetListener>();
        services.AddScoped<Fleet.FleetReader>();
        services.AddSingleton<Fleet.BatteryCache>();
        services.AddScoped<Fleet.BatteryReader>();
        services.AddSingleton(configuration.GetSection("Kiwibi:Intake").Get<Sensors.IntakeSettings>() ?? new Sensors.IntakeSettings());
        services.AddHostedService<Sensors.SensorMessageListener>();
        services.AddScoped<Devices.OfflineDiagnoser>();
        services.AddScoped<Readings.GapFinder>();
        services.AddScoped<Readings.MeasureExporter>();
        services.AddScoped<Readings.MeasureReporter>();
        services.AddScoped<Faults.FaultReader>();
        services.AddScoped<Faults.FaultLister>();
        services.AddSingleton<DataAccess.DataGate>();
        services.AddScoped<DataAccess.DataSession>();
        services.AddScoped<DataAccess.DataDoor>();
        services.AddScoped<DataAccess.DataReader>();
        services.AddSingleton<Readings.ExportGate>();
        services.AddScoped<Ai.MeasureFileTool>();
        services.AddScoped<Help.HelpContexts>();
        services.AddScoped<Help.HelpAnswers>();
        services.AddSingleton<Problems>();
        services.AddSingleton<PhotoSafe>();
        services.AddSingleton<AiKeySafe>();
        services.AddSingleton<WebhookSafe>();
        services.AddScoped<WebhookOutbox>();
        services.AddScoped<WebhookMails>();
        services.AddHttpClient(WebhookClient.Name).ConfigurePrimaryHttpMessageHandler(() => WebhookClient.Handler()).RemoveAllLoggers();
        services.AddSingleton<WebhookDispatcher>();
        services.AddHostedService(provider => provider.GetRequiredService<WebhookDispatcher>());
        services.AddSingleton(configuration.GetSection("Kiwibi:Ai").Get<AiSettings>() ?? new AiSettings());
        // Sans journal : rien de ce qui touche à une clé d'IA ne doit s'écrire, même par accident.
        services.AddHttpClient<IAiKeyChecker, AiKeyChecker>(http => http.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
        services.AddHttpClient<IAiClients, AiClients>(http => http.Timeout = TimeSpan.FromMinutes(2)).RemoveAllLoggers();
        services.AddHttpClient(OwnAiChat.Name, http => http.Timeout = TimeSpan.FromMinutes(2))
            .ConfigurePrimaryHttpMessageHandler(provider => WebhookClient.Handler(provider.GetRequiredService<AiSettings>().PrivateAddresses)).RemoveAllLoggers();
        services.AddSingleton<IOwnAiProbe, OwnAiProbe>();
        services.AddScoped<AccountAiKeys>();
        services.AddScoped<PlatformKeys>();
        services.AddScoped<PlatformKeyDesk>();
        services.AddScoped<IAiKeySource, RoutedAiKeys>();
        services.AddScoped<Sandbox.SandboxQuota>();
        services.AddScoped<AiRouter>();
        services.AddScoped<AiCalls>();
        services.AddScoped<IAiCallBook>(provider => provider.GetRequiredService<AiCalls>());
        services.AddScoped<AiCaller>();
        services.AddScoped<AssistantLoop>();
        services.AddScoped<MemberPseudonyms>();
        services.AddScoped<Support.AssistanceMails>();
        services.AddScoped<Support.AssistanceTrail>();
        services.AddScoped<ProposalCards>();
        services.AddScoped<ProposalDrafts>();
        services.AddKiwaOutputs();
        services.AddSingleton(configuration.GetSection("Kiwibi:Contact").Get<ContactSettings>() ?? new ContactSettings());
        services.AddSingleton<MessageQuota>();
        services.AddScoped<MessageTools>();
        services.AddScoped<RuleTools>();
        services.AddScoped<RuleChangeTools>();
        services.AddScoped<BulletinWriter>();
        services.AddScoped<Readings.ReadingMailWriter>();
        services.AddScoped<CommandTools>();
        services.AddScoped<ScenarioTools>();
        services.AddScoped<AlertRuleCheck>();
        services.AddScoped<SilenceCheck>();
        services.AddScoped<ScenarioCheck>();
        services.AddScoped<SunSchedules>();
        services.AddScoped<Scenes.SceneSender>();
        services.AddScoped<Devices.CardSwaps>();
        services.AddScoped<Devices.ElementSwaps>();
        services.AddScoped<Modes.ModeChanger>();
        services.AddScoped<Modes.ModeForecast>();
        services.AddScoped<Places.RoomAutomations>();
        services.AddScoped<ReadingTools>();
        services.AddScoped<ConversationThreads>();
        services.AddSharedMemory(configuration);

        var protection = services.AddDataProtection();
        // Dans un conteneur, tout ce qui n'est pas sur un volume disparaît à chaque nouvelle version. Le nom fixe
        // rend les clés valables quel que soit le dossier du programme.
        if (configuration["Kiwibi:KeysDirectory"] is { Length: > 0 } keys)
            protection.SetApplicationName("kiwibi").PersistKeysToFileSystem(new DirectoryInfo(keys));
        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password = PasswordRules.Create();
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;   // avec les clés d'accès
            })
            .AddEntityFrameworkStores<KiwibiDbContext>()
            .AddTokenProvider<AuthenticatorTokenProvider<AppUser>>(TokenOptions.DefaultAuthenticatorProvider)
            .AddErrorDescriber<IdentityErrors>();
        services.AddPasskeys<AppUser>();

        var jwt = configuration.GetSection("Kiwibi:Jwt").Get<JwtSettings>() ?? new JwtSettings();
        _ = jwt.Key;   // sans clé, mieux vaut s'arrêter au démarrage qu'à la première connexion
        services.AddSingleton(jwt);
        services.AddScoped<SessionService>();
        var apps = configuration.GetSection("Kiwibi:Mcp").Get<AppSettings>() ?? new AppSettings();
        // L'adresse vient des réglages, jamais de la demande reçue : les jetons ne valent que pour elle.
        if (Uri.TryCreate(configuration["Kiwibi:PublicUrl"], UriKind.Absolute, out var address) && address.Scheme is "http" or "https") apps.Site = address;
        services.AddSingleton(apps);
        // Les services de notification veulent une adresse « https » où joindre le responsable : sur un poste de
        // développement, il n'y en a pas.
        services.AddSingleton(new PushSettings(
            configuration["Kiwibi:PublicUrl"] is { } site && site.StartsWith("https://", StringComparison.Ordinal) ? site : "https://kiwibi.invalid"));
        services.AddHttpClient(nameof(WebPushSender), http => http.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<PushKeys>();
        services.AddScoped<IPushSender, WebPushSender>();
        services.AddSingleton<TwoFactorTickets>();
        services.AddSingleton<InvitationTickets>();
        services.AddSingleton<PasswordTickets>();
        services.AddSingleton<AddressTickets>();
        services.AddSingleton<Kiwibi.Application.Notifications.UnsubscribeTokens>();
        services.AddSingleton<SignUpTickets>();
        services.AddSingleton<SignUpForms>();
        services.AddScoped<Invitations>();
        services.AddMails(configuration);
        services.AddScoped<TrashBin>();
        services.AddScoped<Machines.MachineQuestions>();
        services.AddScoped<Machines.MachineBoxes>();
        services.AddScoped<Machines.MachineKeeper>();
        services.AddScoped<TrashReader>();
        services.AddHostedService<Cleaner>();
        services.AddSingleton<Support.SupportDesk>();
        services.AddHostedService<Support.SupportRequestListener>();
        services.AddSingleton<SignUpInvitationDesk>();
        services.AddHostedService<SignUpInvitationListener>();
        // Le compte de démonstration, seulement si son propriétaire et le secret de ses cartes sont réglés.
        if (configuration.GetSection("Kiwibi:Demo").Get<Demo.DemoSettings>() is { IsSet: true } demo)
        {
            services.AddSingleton(demo);
            services.AddSingleton<Demo.DemoAccount>();
            services.AddSingleton<Demo.DemoShowcase>();
            services.AddSingleton<Demo.DemoKeeper>();
            services.AddHostedService(provider => provider.GetRequiredService<Demo.DemoKeeper>());
        }
        // Les espaces du bac à sable, seulement si le secret commun avec lui est réglé. Les codes « Ouvrir Kiwibi » existent
        // toujours : sans espace, il n'y en a aucun à donner.
        services.AddSingleton<Sandbox.SandboxTickets>();
        if (configuration.GetSection("Kiwibi:Sandbox").Get<Sandbox.SandboxSettings>() is { IsSet: true } sandbox)
        {
            services.AddSingleton(sandbox);
            services.AddSingleton<Sandbox.SandboxSpaces>();
            services.AddSingleton<SandboxWatcher>();
        }
        services.AddSingleton<Welcome.WelcomeHelp>();
        services.AddHostedService(provider => provider.GetRequiredService<Welcome.WelcomeHelp>());
        services.AddSingleton<UnconfirmedSignUps>();
        services.AddHostedService(provider => provider.GetRequiredService<UnconfirmedSignUps>());

        if (configuration.GetSection("Kiwibi:Geolocation").Get<GeolocationSettings>() is { IsSet: true } geolocation)
        {
            services.AddSingleton(geolocation);
            services.AddHttpClient(nameof(GeolocationUpdater), http => http.Timeout = TimeSpan.FromMinutes(10));
            services.AddSingleton<IpLocator>();
            services.AddSingleton<IIpLocator>(provider => provider.GetRequiredService<IpLocator>());
            services.AddSingleton<GeolocationUpdater>();
            services.AddHostedService(provider => provider.GetRequiredService<GeolocationUpdater>());
        }
        if (configuration.GetSection("Kiwibi:Vision").Get<VisionSettings>() is { IsSet: true } vision)
        {
            services.AddSingleton(vision);
            services.AddHttpClient(nameof(VisionModelLoader), http => http.Timeout = TimeSpan.FromMinutes(10));
            services.AddSingleton<YoloxPersonDetector>();
            services.AddSingleton<IPersonDetector>(provider => provider.GetRequiredService<YoloxPersonDetector>());
            services.AddHostedService<VisionModelLoader>();
        }
        if (configuration["Kiwibi:Geocoding:Url"] is { } geocoding && !string.IsNullOrWhiteSpace(geocoding))
        {
            services.AddSingleton<NominatimGeocoder.Guard>();
            services.AddHttpClient<IGeocoder, NominatimGeocoder>(http =>
                {
                    // Sans « / » à la fin, un sous-dossier serait perdu.
                    http.BaseAddress = new Uri(geocoding.Trim().TrimEnd('/') + "/");
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Kiwibi");
                })
                .RemoveAllLoggers();   // ils écriraient les adresses cherchées
        }

        var live = configuration.GetSection("Kiwibi:Live").Get<LiveSettings>() ?? new LiveSettings();
        services.AddSingleton(live);
        services.AddSingleton<LiveDesk>();
        services.AddScoped<LiveOpening>();
        services.AddScoped<Walls.WallLiveAccess>();
        // Sans adresse, il n'est jamais appelé : le direct ne se propose pas.
        services.AddHttpClient<IVideoServer, MediaMtxServer>(http =>
            {
                http.BaseAddress = live.VideoUrl.Length > 0 ? new Uri(live.VideoUrl.TrimEnd('/') + "/") : null;
                http.Timeout = TimeSpan.FromSeconds(10);
            })
            .RemoveAllLoggers();   // une ligne par essai, le temps que la caméra envoie

        if (configuration["Kiwibi:Radio:DirectoryUrl"] is { } directory && !string.IsNullOrWhiteSpace(directory))
        {
            services.AddSingleton<RadioBrowser.Guard>();
            services.AddHttpClient<IRadioDirectory, RadioBrowser>(http =>
            {
                http.BaseAddress = new Uri(directory.Trim().TrimEnd('/') + "/");
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Kiwibi");
            });
        }

        // Une machine que ce serveur ne sait pas ouvrir n'est pas promise par le catalogue.
        var machines = !string.IsNullOrWhiteSpace(configuration["Kiwibi:Machines:ModelsUrl"]);
        services.AddSingleton(_ => new Compatibility.CompatibleList(machines ? ModelLibrary.Known : []));
        if (configuration["Kiwibi:Machines:ModelsUrl"] is { } models && !string.IsNullOrWhiteSpace(models))
        {
            services.AddSingleton<ModelLibrary.Guard>();
            services.AddHttpClient<IModelLibrary, ModelLibrary>(http =>
            {
                http.BaseAddress = new Uri(models.Trim().TrimEnd('/') + "/");
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Kiwibi");
            });
        }

        if (configuration.GetSection("Kiwibi:Weather").Get<WeatherSettings>() is { Url: { Length: > 0 } weather } weatherSettings
            && !string.IsNullOrWhiteSpace(weather))
        {
            services.AddSingleton(weatherSettings);
            services.AddSingleton<OpenMeteoWeather.Guard>();
            services.AddHttpClient<IWeather, OpenMeteoWeather>(http =>
                {
                    http.BaseAddress = new Uri(weather.Trim().TrimEnd('/') + "/");
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Kiwibi");
                })
                .RemoveAllLoggers();   // ils écriraient les positions et la clé
        }

        foreach (var type in typeof(ServiceRegistration).Assembly.GetTypes()
                     .Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }))
            foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType))
            {
                if (contract.GetGenericTypeDefinition() == typeof(IQueryHandler<,>))
                {
                    // Le rôle n'est vérifié que pour les commandes : une lecture réservée le vérifie elle-même.
                    if (contract.GetGenericArguments()[0].IsDefined(typeof(AllowedForAttribute), false))
                        throw new InvalidOperationException($"{contract.GetGenericArguments()[0].Name} : [AllowedFor] ne vaut que pour une commande.");
                    services.AddScoped(contract, type);
                }
                if (contract.GetGenericTypeDefinition() == typeof(ICommandHandler<,>)) services.AddCommand(contract, type);
            }
        services.AddScoped<Sensors.SensorGroup>().AddScoped<Sensors.SensorQualifier>().AddScoped<Sensors.SensorFollower>();
        return services;
    }

    /// <summary>
    /// Redis, commun à tous les serveurs ; sans adresse réglée, la mémoire du programme. Rien d'indispensable n'y est :
    /// s'il s'arrête, Kiwibi continue, et « /api/health/ready » le dit sans se déclarer en panne.
    /// </summary>
    private static void AddSharedMemory(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration.GetConnectionString("Redis") is not { Length: > 0 } address)
        {
            services.AddDistributedMemoryCache();
            return;
        }
        var options = ConfigurationOptions.Parse(address);
        if (configuration["Kiwibi:RedisPassword"] is { Length: > 0 } password) options.Password = password;
        // Arrêté, il ne doit pas faire attendre.
        (options.AbortOnConnectFail, options.ConnectTimeout, options.AsyncTimeout, options.SyncTimeout) = (false, 2000, 1000, 1000);
        options.BacklogPolicy = BacklogPolicy.FailFast;
        services.AddStackExchangeRedisCache(cache => cache.ConfigurationOptions = options);
        services.AddHealthChecks().AddCheck<SharedMemoryCheck>("memory", HealthStatus.Degraded);
    }

    /// <summary>Sans serveur d'envoi réglé, rien n'est enregistré : les cas d'usage savent s'en passer.</summary>
    private static void AddMails(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<MailBook>();
        if (services.AddMailer(configuration) is { } site)
            services.AddSingleton(provider => new AccountMails(provider.GetRequiredService<IMailer>(), site, provider.GetRequiredService<Kiwibi.Application.Notifications.UnsubscribeTokens>()));
    }

    /// <summary>
    /// L'envoi d'e-mails par SMTP, et l'adresse du site qui commence les liens. Null, et rien d'enregistré, sans
    /// serveur d'envoi. Commun à Kiwibi et à son administration : chacun écrit ses propres e-mails.
    /// </summary>
    public static Uri? AddMailer(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration.GetSection("Smtp").Get<SmtpSettings>() is not { IsSet: true } settings) return null;
        // L'adresse vient des réglages, jamais de la demande reçue : un intrus pourrait y mettre la sienne.
        if (!Uri.TryCreate(configuration["Kiwibi:PublicUrl"]?.TrimEnd('/') + "/", UriKind.Absolute, out var site)
            || settings.ExpediteurEmail.Length == 0)
            throw new InvalidOperationException("Pour envoyer des e-mails, il faut aussi régler Kiwibi:PublicUrl et Smtp:ExpediteurEmail.");
        services.AddSingleton<IMailTransport>(new SmtpTransport(settings));
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<SmtpMailer>(provider, settings, site, configuration["Kiwibi:Sandbox:MailDomain"] ?? ""));
        services.AddSingleton<IMailer>(provider => provider.GetRequiredService<SmtpMailer>());
        services.AddHostedService(provider => provider.GetRequiredService<SmtpMailer>());
        return site;
    }

    /// <summary>La commande passe d'abord par la vérification du rôle. Sans rôle déclaré, l'application ne démarre pas.</summary>
    private static void AddCommand(this IServiceCollection services, Type contract, Type handler)
    {
        var command = contract.GetGenericArguments()[0];
        if (command.IsDefined(typeof(AnonymousAttribute), false))
        {
            services.AddScoped(contract, handler);
            return;
        }
        var role = command.GetCustomAttribute<AllowedForAttribute>()?.Role
                   ?? throw new InvalidOperationException($"La commande {command.Name} ne dit pas quel rôle elle demande.");
        var check = typeof(RoleCheck<,>).MakeGenericType(contract.GetGenericArguments());
        var notInSandbox = command.IsDefined(typeof(NotInSandboxAttribute), false);
        services.AddScoped(handler);
        services.AddScoped(contract, provider => Activator.CreateInstance(
            check, provider.GetRequiredService(handler), provider.GetRequiredService<CurrentAccount>(), role, notInSandbox)!);
    }

    /// <summary>
    /// La liaison avec Mosquitto, et les annonces de l'administration. Une seule application doit la démarrer. Demande un
    /// IAccountNotifier et un IAnnouncementNotifier.
    /// </summary>
    public static IServiceCollection AddKiwibiMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var mqtt = configuration.GetSection("Kiwibi:Mqtt").Get<MqttSettings>() ?? new MqttSettings();
        services.AddSingleton(mqtt);
        services.AddSingleton(new Topics(mqtt.Root));
        services.AddMetrics();
        services.AddSingleton<KiwibiMetrics>();
        services.AddHostedService<DeviceCounter>();
        services.AddSingleton<Machines.OpenQuestions>();
        services.AddSingleton<MessageStore>();
        services.AddSingleton<ConnectionRefusals>();
        services.AddHostedService(provider => provider.GetRequiredService<ConnectionRefusals>());
        services.AddSingleton<MqttConnection>();
        services.AddSingleton<CommandSender>();
        services.AddSingleton<IDeviceCommandSender>(provider => provider.GetRequiredService<CommandSender>());
        services.AddSingleton<DeviceSecrets>();
        services.AddSingleton<IDeviceSecrets>(provider => provider.GetRequiredService<DeviceSecrets>());
        services.AddSingleton<IDeviceAccess, DeviceAccess>();
        services.AddSingleton<IDeviceConnections>(new DeviceConnections(mqtt));
        services.AddHostedService(provider => provider.GetRequiredService<MqttConnection>());
        services.AddSingleton<DeviceRights>();
        services.AddHostedService(provider => provider.GetRequiredService<DeviceRights>());
        services.AddSingleton<QuietDigestSender>();
        services.AddSingleton<AlertWatcher>();
        services.AddSingleton<Faults.FaultWatcher>();
        services.AddHostedService(provider => provider.GetRequiredService<Faults.FaultWatcher>());
        services.AddHostedService(provider => provider.GetRequiredService<AlertWatcher>());
        services.AddSingleton(configuration.GetSection("Kiwibi:Unusual").Get<UnusualSettings>() ?? new UnusualSettings());
        services.AddSingleton<UsualWatcher>();
        services.AddHostedService(provider => provider.GetRequiredService<UsualWatcher>());
        services.AddSingleton<Support.AssistanceEnder>();
        services.AddHostedService(provider => provider.GetRequiredService<Support.AssistanceEnder>());
        services.AddSingleton<LiveKeeper>();
        services.AddHostedService(provider => provider.GetRequiredService<LiveKeeper>());
        services.AddSingleton<Cameras.SurveillanceClock>();
        services.AddHostedService(provider => provider.GetRequiredService<Cameras.SurveillanceClock>());
        services.AddSingleton<Modes.ModeClock>();
        services.AddHostedService(provider => provider.GetRequiredService<Modes.ModeClock>());
        services.AddSingleton<ScheduleRunner>();
        services.AddHostedService(provider => provider.GetRequiredService<ScheduleRunner>());
        services.AddSingleton<ScenarioRunner>();
        services.AddHostedService(provider => provider.GetRequiredService<ScenarioRunner>());
        services.AddSingleton<Sensors.HomeReader>();
        services.AddHostedService(provider => provider.GetRequiredService<Sensors.HomeReader>());
        services.AddSingleton<Sensors.SensorReader>();
        services.AddHostedService(provider => provider.GetRequiredService<Sensors.SensorReader>());
        services.AddSingleton<NoticeSender>();
        services.AddHostedService(provider => provider.GetRequiredService<NoticeSender>());
        services.AddSingleton<BulletinSender>();
        services.AddHostedService(provider => provider.GetRequiredService<BulletinSender>());
        services.AddSingleton<Readings.ReadingMailSender>();
        services.AddHostedService(provider => provider.GetRequiredService<Readings.ReadingMailSender>());
        services.AddSingleton<Announcements.AnnouncementBoard>();
        services.AddHostedService<Announcements.AnnouncementListener>();
        services.AddHostedService<Compatibility.CompatibleListener>();
        services.AddHealthChecks().AddCheck<Readiness>("ready");
        services.AddHostedService(provider => provider.GetRequiredService<CommandSender>());
        return services;
    }

    /// <summary>Met la base à jour et applique les durées de conservation des mesures, des journaux et des conversations.</summary>
    public static async Task PrepareKiwibiDatabaseAsync(this IServiceProvider services, IConfiguration configuration)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        await db.Database.MigrateAsync();

        // pg_partman efface lui-même les mois plus anciens. Vide : tout est gardé.
        foreach (var (table, setting) in new[]
                 {
                     ("public.Measurements", "Kiwibi:MeasurementRetentionMonths"), ("public.SignIns", "Kiwibi:SignInRetentionMonths"),
                     ("public.Events", "Kiwibi:EventRetentionMonths"),
                     ("public.AiMessages", "Kiwibi:Ai:ConversationRetentionMonths"), ("public.AiCalls", "Kiwibi:Ai:CallRetentionMonths"),
                     ("public.ScenarioRuns", "Kiwibi:ScenarioRunRetentionMonths"),
                     ("public.Questions", "Kiwibi:ScenarioRunRetentionMonths"),
                     ("public.ScheduleRuns", "Kiwibi:ScheduleRunRetentionMonths"),
                     ("public.ModeChanges", "Kiwibi:ModeChangeRetentionMonths"),
                     ("public.ElementChanges", "Kiwibi:ElementChangeRetentionMonths"),
                     ("public.ReadingHours", "Kiwibi:ReadingHourRetentionMonths"),
                     ("public.Faults", "Kiwibi:FaultRetentionMonths"),
                     ("public.OperatorActions", "Kiwibi:OperatorActionRetentionMonths"),
                     ("public.OperatorAiCalls", "Kiwibi:OperatorAiCallRetentionMonths"),
                     ("public.OperatorAiMessages", "Kiwibi:OperatorAiMessageRetentionMonths"),
                     ("public.UnansweredQuestions", "Kiwibi:Ai:UnansweredRetentionMonths"),
                     ("public.SupportGrantEvents", "Kiwibi:SupportGrantEventRetentionMonths"),
                     ("public.SettingChanges", "Kiwibi:SettingChangeRetentionMonths"),
                     ("public.ConnectionRefusals", "Kiwibi:ConnectionRefusalRetentionMonths"),
                 })
        {
            // Le journal des exploitants est gardé deux ans, sauf réglage contraire.
            // Les questions sans réponse, les appels et les messages de l'assistant de l'administration, les traces des
            // accès d'assistance, l'historique des réglages, les mesures en retard ou écartées, les pannes : un an. Les fois des programmations : trois mois. Les connexions refusées, les portes ouvertes et fermées : un mois.
            var months = configuration.GetValue<int?>(setting) ?? table switch
            {
                "public.OperatorActions" => 24, "public.UnansweredQuestions" or "public.OperatorAiCalls" or "public.OperatorAiMessages" or "public.SupportGrantEvents" or "public.SettingChanges" or "public.ModeChanges" or "public.ReadingHours" or "public.Faults" => 12,
                "public.ConnectionRefusals" or "public.ElementChanges" => 1, "public.ScheduleRuns" => 3, _ => (int?)null,
            };
            var retention = months is > 0 ? $"{months} months" : null;
            await db.Database.ExecuteSqlAsync($"""
                UPDATE partman.part_config SET retention = {retention}, retention_keep_table = false
                WHERE parent_table = {table}
                """);
        }

        // Le journal des webhooks est découpé par jour et gardé 30 jours, sauf réglage contraire.
        var days = configuration.GetValue<int?>("Kiwibi:WebhookAttemptRetentionDays") ?? 30;
        var kept = days > 0 ? $"{days} days" : null;
        await db.Database.ExecuteSqlAsync($"""
            UPDATE partman.part_config SET retention = {kept}, retention_keep_table = false
            WHERE parent_table = 'public.WebhookAttempts'
            """);
        // Les messages bruts des capteurs du commerce : 7 jours, par jour aussi.
        await db.Database.ExecuteSqlAsync($"""
            UPDATE partman.part_config SET retention = '7 days', retention_keep_table = false
            WHERE parent_table = 'public.SensorMessages'
            """);

        // L'administration se connecte avec son propre rôle, ouvert seulement si son mot de passe est réglé. Seule
        // l'empreinte part vers la base : la commande peut finir dans un journal. PostgreSQL n'accepte pas de
        // paramètre dans ALTER ROLE : l'empreinte est écrite dans la commande. Elle ne contient que des chiffres, des
        // lettres et « + / = $ : », jamais d'apostrophe, et pas un caractère du mot de passe lui-même.
        // Le bac à sable et la porte des capteurs de même, avec le leur.
        foreach (var (role, setting) in new[] { ("kiwibi_admin", "Kiwibi:AdminDatabasePassword"), ("kiwibi_sandbox", "Kiwibi:SandboxDatabasePassword"),
                     ("kiwibi_intake", "Kiwibi:IntakeDatabasePassword") })
            if (configuration[setting] is { Length: > 0 } rolePassword)
#pragma warning disable EF1002
                await db.Database.ExecuteSqlRawAsync(
                    $"ALTER ROLE {role} WITH LOGIN PASSWORD '{Kiwibi.Core.Security.Scram.Verifier(rolePassword)}'");
#pragma warning restore EF1002
    }
}
