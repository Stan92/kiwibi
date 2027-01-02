using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kiwibi.Intake;

/// <param name="Port">Où les capteurs arrivent.</param>
/// <param name="Certificate">Le certificat public et ses intermédiaires (fullchain.pem).</param>
/// <param name="Key">Sa clé privée (privkey.pem).</param>
/// <param name="HttpPort">L'entrée par le web, en clair : seulement derrière nginx. 0 : fermée.</param>
public sealed record IntakeOptions(string Certificate, string Key, int Port = 8884, int HttpPort = 0);

/// <summary>
/// La porte des capteurs du commerce : le seul programme qui parle avec eux. Elle vérifie leur accès et range leurs
/// messages tels quels ; elle ne connaît ni les comptes, ni les cartes, ni les mesures.
/// </summary>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        var options = builder.Configuration.GetSection("Kiwibi:Intake").Get<IntakeOptions>()
            ?? throw new InvalidOperationException("Réglages manquants : Kiwibi:Intake:Certificate et Kiwibi:Intake:Key.");
        var connection = new NpgsqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Intake"))
        {
            KeepAlive = 30,
            // PostgreSQL en accepte 100 en tout : une rafale de capteurs ne doit pas en priver Kiwibi. Les autres messages attendent leur tour.
            MaxPoolSize = 20,
        };
        if (builder.Configuration["Kiwibi:IntakeDatabasePassword"] is { Length: > 0 } password) connection.Password = password;

        var services = builder.Services;
        services.AddSingleton(NpgsqlDataSource.Create(connection));
        services.AddSingleton<SensorDesk>();
        services.AddSingleton(provider => new CertificateFiles(options.Certificate, options.Key, provider.GetRequiredService<ILogger<CertificateFiles>>()));
        var settings = new DoorSettings { Listen = new IPEndPoint(IPAddress.Any, options.Port) };
        services.AddSingleton(new DoorLimits(settings, TimeProvider.System));
        services.AddSingleton(provider => new SensorDoor(
            settings, provider.GetRequiredService<CertificateFiles>().Current, provider.GetRequiredService<SensorDesk>(), provider.GetRequiredService<SensorDesk>(),
            provider.GetRequiredService<ILogger<SensorDoor>>(), limits: provider.GetRequiredService<DoorLimits>()));
        if (options.HttpPort > 0)
            services.AddSingleton(provider => new HttpDoor(
                new IPEndPoint(IPAddress.Any, options.HttpPort), settings, provider.GetRequiredService<SensorDesk>(), provider.GetRequiredService<SensorDesk>(),
                provider.GetRequiredService<DoorLimits>(), provider.GetRequiredService<ILogger<HttpDoor>>()));
        services.AddSingleton<AccessWatcher>();
        services.AddHostedService<DoorService>();
        await builder.Build().RunAsync();
    }

    private sealed class DoorService(SensorDoor door, AccessWatcher watcher, ILogger<DoorService> logger, HttpDoor? web = null) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            door.Start();
            logger.LogInformation("La porte des capteurs est ouverte sur le port {Port}", door.Port);
            if (web is not null)
            {
                await web.StartAsync(stoppingToken);
                logger.LogInformation("Elle reçoit aussi par le web, à l'adresse {Address}", web.Address);
            }
            await watcher.RunAsync(stoppingToken);
        }
    }
}
