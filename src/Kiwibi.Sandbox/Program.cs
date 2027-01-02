using Kiwibi.Application.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Sandbox.Api;
using Kiwibi.Sandbox.Entry;
using Kiwibi.Sandbox.Persistence;
using Kiwibi.Sandbox.Spaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kiwibi.Sandbox;

/// <summary>
/// Le bac à sable : un visiteur donne son adresse, reçoit un lien, et entre dans un espace d'essai de 24 heures où
/// vivent quatre cartes virtuelles. Kiwibi crée et efface les comptes (adresse interne) ; le bac à sable garde qui a
/// quel espace, fait vivre les cartes et efface chaque espace à son heure.
/// </summary>
public class Program
{
    public static async Task Main(string[] args)
    {
        var app = Build(args);
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SandboxDbContext>().Database.MigrateAsync();
        await app.RunAsync();
    }

    private static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddKiwibiMonitoring("kiwibi-sandbox");
        var services = builder.Services;
        var configuration = builder.Configuration;
        var options = configuration.GetSection("Kiwibi:Sandbox").Get<SandboxOptions>() ?? new SandboxOptions();
        options.Check();
        services.AddSingleton(options);
        services.AddSingleton(TimeProvider.System);

        // Son propre rôle dans la base : il ne lit rien des tables des clients.
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Sandbox"));
        if (configuration["Kiwibi:SandboxDatabasePassword"] is { Length: > 0 } password) connection.Password = password;
        services.AddDbContext<SandboxDbContext>(db => db.UseNpgsql(connection.ConnectionString, SandboxDbContext.Options));
        services.AddSingleton(new DatabaseConnection(connection.ConnectionString));

        // Ses propres clés : elles ne chiffrent que les liens d'entrée et le cookie du visiteur.
        var protection = services.AddDataProtection().SetApplicationName("kiwibi-sandbox");
        if (configuration["Kiwibi:KeysDirectory"] is { Length: > 0 } keys) protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
        services.AddSingleton<EntryLinks>();
        services.AddSingleton<SpaceCookie>();
        if (services.AddMailer(configuration) is { } site)
            services.AddSingleton(provider => new EntryMails(provider.GetRequiredService<Kiwibi.Application.Mails.IMailer>(), site));

        services.AddHttpClient<KiwibiLink>(http =>
        {
            http.BaseAddress = new Uri(options.KiwibiUrl.TrimEnd('/') + "/");
            http.DefaultRequestHeaders.Add(KiwibiLink.Header, options.Secret);
            http.Timeout = TimeSpan.FromSeconds(30);
        }).RemoveAllLoggers();
        services.AddScoped<SpaceKeeper>();
        services.AddSingleton<MyCards>();
        services.AddHostedService(provider => provider.GetRequiredService<MyCards>());
        services.AddSingleton<SpaceCards>();
        services.AddHostedService(provider => provider.GetRequiredService<SpaceCards>());
        services.AddSingleton<SpaceReaper>();
        services.AddHostedService(provider => provider.GetRequiredService<SpaceReaper>());
        services.AddHostedService<SpaceListener>();

        services.AddSignalR();
        services.AddProblemDetails();
        services.AddKiwibiProtection(configuration);
        services.AddKiwibiCompression();
        services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

        var app = builder.Build();
        app.UseKiwibiRequestLogging("/-");
        app.UseResponseCompression();
        app.UseExceptionHandler();
        app.UseKiwibiProtection();
        app.UseRequestLanguage();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseRateLimiter();

        app.MapGet("/api/health", () => new { name = "Kiwibi Sandbox", version = typeof(Program).Assembly.GetName().Version?.ToString(3) })
            .DisableHttpMetrics();
        app.MapSandbox();
        app.MapHub<SpaceHub>(SpaceHub.Path);
        app.Map("/api/{**path}", () => Results.NotFound());
        app.MapFallbackToFile("index.html");
        return app;
    }
}
