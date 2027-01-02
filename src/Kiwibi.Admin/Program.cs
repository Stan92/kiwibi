using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.Compatibility;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Live;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Web;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kiwibi.Admin;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        // « lien adresse [nom] » : le lien d'accès d'un exploitant, écrit dans la console (plan, section 4).
        if (args is ["lien", var email, .. var rest]) return await CreateLinkAsync(email, rest.FirstOrDefault());

        // Lancé par l'administration elle-même : lit la bibliothèque d'appareils Zigbee, puis rend sa mémoire en s'arrêtant.
        if (args is [ZigbeeReader.Command, var modules, var target]) return ZigbeeReader.Run(modules, target);

        var app = Build(args);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<FirstOperator>().EnsureAsync(CancellationToken.None);
        }
        await app.RunAsync();
        return 0;
    }

    private static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddKiwibiMonitoring("kiwibi-admin");
        AddAdmin(builder.Services, builder.Configuration);
        builder.Services.AddProblemDetails();
        builder.Services.AddSignalR();
        builder.Services.AddHostedService<SupportListener>();
        builder.Services.AddHostedService<UseCases.HelpListener>();
        builder.Services.AddHostedService<UseCases.CustomerInvitationListener>();
        builder.Services.AddSingleton<UseCases.NoteReminders>();
        builder.Services.AddHostedService(p => p.GetRequiredService<UseCases.NoteReminders>());
        builder.Services.AddHostedService(p => p.GetRequiredService<UseCases.ServiceWatcher>());
        builder.Services.AddHostedService(p => p.GetRequiredService<UseCases.PublicStatusBoard>());
        builder.Services.AddHostedService(p => p.GetRequiredService<UseCases.CompatibleWatcher>());
        builder.Services.AddKiwibiProtection(builder.Configuration);
        builder.Services.AddKiwibiCompression();
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

        var app = builder.Build();
        app.UseKiwibiRequestLogging("/-");
        app.UseResponseCompression();
        app.UseExceptionHandler();
        app.UseKiwibiProtection();
        app.UseRequestLanguage();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseRateLimiter();

        app.MapGet("/api/health", () => new { name = "Kiwibi Admin", version = typeof(Program).Assembly.GetName().Version?.ToString(3) })
            .DisableHttpMetrics();
        app.MapEntry(new OptionsView(app.Services.GetService<OperatorMails>() is not null,
            app.Configuration["Kiwibi:Admin:GrafanaUrl"] is { Length: > 0 } grafana ? grafana : null));
        var api = app.MapGroup("/api").AddEndpointFilter<OperatorFilter>();
        api.MapOperator();
        api.MapAccounts();
        api.MapGroup("/operators").AddEndpointFilter<SuperAdministratorFilter>().MapOperators();
        api.MapGroup("/invitations").MapCustomerInvitations();
        api.MapGroup("/grafana").AddEndpointFilter<SuperAdministratorFilter>().MapGrafana();
        api.MapFleet();
        api.MapGroup("/service").AddEndpointFilter<SuperAdministratorFilter>().MapService();
        api.MapWelcome();
        api.MapGroup("/compatible").AddEndpointFilter<SuperAdministratorFilter>().MapCompatible();
        api.MapSandboxLimits();
        api.MapGroup("/status-rules").AddEndpointFilter<SuperAdministratorFilter>().MapStatusRules();
        var ai = api.MapGroup("/ai");
        ai.MapAssistant();
        ai.MapGroup("").AddEndpointFilter<SuperAdministratorFilter>().MapAiSettings();
        app.MapPublicStatus();
        app.MapHub<LiveHub>(LiveHub.Path);
        app.MapFallbackToFile("index.html");
        return app;
    }

    private static void AddAdmin(IServiceCollection services, IConfiguration configuration)
    {
        // Son propre rôle dans la base : il ne lit rien des tables des clients.
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Admin"));
        if (configuration["Kiwibi:AdminDatabasePassword"] is { Length: > 0 } password) connection.Password = password;
        services.AddDbContext<AdminDbContext>(options => options.UseNpgsql(connection.ConnectionString, AdminDatabase.Options));
        services.AddSingleton(new DatabaseConnection(connection.ConnectionString));
        services.AddSingleton(TimeProvider.System);

        // Ses propres clés, jamais celles de Kiwibi.Cloud : elles protègent les photos et les accès des cartes.
        var protection = services.AddDataProtection().SetApplicationName("kiwibi-admin");
        if (configuration["Kiwibi:KeysDirectory"] is { Length: > 0 } keys) protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
        services.AddIdentityCore<Operator>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password = PasswordRules.Create();
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;   // avec les clés d'accès
            })
            .AddEntityFrameworkStores<AdminDbContext>()
            .AddTokenProvider<AuthenticatorTokenProvider<Operator>>(TokenOptions.DefaultAuthenticatorProvider)
            .AddErrorDescriber<IdentityErrors>();
        services.AddPasskeys<Operator>();

        services.AddScoped<CurrentOperator>();
        services.AddScoped<OperatorSessions>();
        services.AddScoped<Journal>();
        // L'adresse de Kiwibi, où un collaborateur entre avec l'accès d'assistance d'un client.
        services.AddSingleton(new AssistanceSite(configuration["Kiwibi:Admin:AppUrl"]));
        services.AddScoped<SignInSteps>();
        services.AddScoped<FirstOperator>();
        services.AddScoped<OperatorTargets>();
        // L'assistant : ses propres clés, chiffrées avec les clés de DataProtection de l'administration.
        services.AddSingleton(configuration.GetSection("Kiwibi:Ai").Get<AiSettings>() ?? new AiSettings());
        services.AddSingleton<AiKeySafe>();
        services.AddHttpClient<IAiKeyChecker, AiKeyChecker>(http => http.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
        services.AddScoped<AssistantLimit>();
        services.AddHttpClient<IAiClients, AiClients>(http => http.Timeout = TimeSpan.FromMinutes(2)).RemoveAllLoggers();
        services.AddScoped<IAiKeySource, OperatorAiKeys>();
        // Les mêmes clés, confiées à Kiwibi pour Kiwa dans les espaces d'essai et le compte de démonstration.
        var relay = PlatformKeyRelayOptions.From(configuration);
        services.AddSingleton(relay);
        services.AddHttpClient<PlatformKeyRelay>(http =>
        {
            if (!relay.Enabled) return;
            http.BaseAddress = relay.KiwibiUrl;
            http.DefaultRequestHeaders.Add(PlatformKeyRelay.Header, relay.Secret);
            http.Timeout = TimeSpan.FromSeconds(15);
        }).RemoveAllLoggers();
        services.AddHostedService<PlatformKeyStartup>();
        services.AddScoped<OperatorAiCalls>();
        services.AddScoped<IAiCallBook>(provider => provider.GetRequiredService<OperatorAiCalls>());
        services.AddScoped<AiRouter>();
        services.AddScoped<AiCaller>();
        services.AddScoped<AssistantLoop>();
        services.AddScoped<OperatorPseudonyms>();
        services.AddScoped<AdminReadings>();
        services.AddKiwaOutputs();
        // « État du service » : ce que l'administration vérifie elle-même.
        services.AddSingleton<UseCases.IServiceProbes, UseCases.ServiceProbes>();
        services.AddSingleton<UseCases.ServiceWatcher>();
        services.AddSingleton<UseCases.PublicStatusBoard>();
        // La liste des appareils compatibles, cherchée une fois par mois. Sans adresse, rien n'est cherché.
        services.AddHttpClient<IZigbeeLibrary, ZigbeeLibrary>(http =>
        {
            if (configuration["Kiwibi:Admin:ZigbeeLibraryUrl"] is { Length: > 0 } registry) http.BaseAddress = new Uri(registry.TrimEnd('/') + "/");
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Kiwibi");
            http.Timeout = TimeSpan.FromMinutes(2);
        }).RemoveAllLoggers();
        services.AddSingleton<UseCases.CompatibleWatcher>();
        services.AddSingleton<Kiwibi.Application.Infrastructure.Mailing.MailBook>();
        // Un seul serveur d'administration : le fil des conversations reste dans sa mémoire.
        services.AddDistributedMemoryCache();
        services.AddScoped<ConversationThreads>();
        if (services.AddMailer(configuration) is { } site)
            services.AddSingleton(provider => new OperatorMails(provider.GetRequiredService<Kiwibi.Application.Mails.IMailer>(), site));
        services.AddSingleton<OperatorTwoFactorTickets>();
        services.AddSingleton<OperatorSetupTickets>();
        services.AddSingleton<OperatorLinkTickets>();
        foreach (var type in typeof(Program).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
            foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType
                         && (i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>) || i.GetGenericTypeDefinition() == typeof(ICommandHandler<,>))))
                services.AddScoped(contract, type);
    }

    private static async Task<int> CreateLinkAsync(string email, string? name)
    {
        var builder = Host.CreateApplicationBuilder();
        AddAdmin(builder.Services, builder.Configuration);
        builder.Logging.ClearProviders();
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.MigrateAsync();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateLink, string>>()
            .HandleAsync(new CreateLink(email, name), CancellationToken.None);
        if (result.Error is { } error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        var site = builder.Configuration["Kiwibi:PublicUrl"]?.TrimEnd('/') ?? "";
        Console.WriteLine($"Lien valable {OperatorLinkTickets.Lifetime.TotalHours:0} heures, une seule fois :");
        Console.WriteLine($"{site}/acces#{result.Value}");
        return 0;
    }
}
