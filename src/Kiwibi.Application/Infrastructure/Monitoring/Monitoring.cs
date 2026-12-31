using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.Grafana.Loki;

namespace Kiwibi.Application.Infrastructure.Monitoring;

/// <summary>Où envoyer les journaux et les mesures techniques. Vide : pas d'envoi, les journaux restent dans la console.</summary>
public sealed record MonitoringSettings
{
    public string LokiUrl { get; init; } = "";
    public string PrometheusUrl { get; init; } = "";
}

public static class Monitoring
{
    /// <param name="application">Le nom qui distingue ce programme des autres dans Grafana.</param>
    public static void AddKiwibiMonitoring(this IHostApplicationBuilder builder, string application)
    {
        var settings = builder.Configuration.GetSection("Kiwibi:Monitoring").Get<MonitoringSettings>() ?? new MonitoringSettings();

        builder.Services.AddSerilog((services, logs) =>
        {
            logs.ReadFrom.Configuration(builder.Configuration).ReadFrom.Services(services).Enrich.FromLogContext()
                .WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss} {Level:u3} {Message:lj}{NewLine}{Exception}");
            // L'envoi se fait en arrière-plan : si Loki est arrêté, Kiwibi continue.
            if (settings.LokiUrl.Trim() is { Length: > 0 } loki)
                logs.WriteTo.GrafanaLoki(loki, [new LokiLabel { Key = "app", Value = application }]);
        }, preserveStaticLogger: true);

        if (settings.PrometheusUrl.Trim() is not { Length: > 0 } prometheus) return;
        builder.Services.AddOpenTelemetry()
            // Le nom de la machine, et non un identifiant tiré au hasard à chaque démarrage : les courbes continuent.
            .ConfigureResource(r => r.AddService(application, serviceInstanceId: Environment.MachineName))
            .WithMetrics(metrics => metrics
                .AddMeter(KiwibiMetrics.MeterName, "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http.Connections",
                    "System.Net.Http", "System.Runtime", "Npgsql")
                .AddOtlpExporter((exporter, reader) =>
                {
                    exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
                    exporter.Endpoint = new Uri(prometheus.TrimEnd('/') + "/api/v1/otlp/v1/metrics");
                    reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 15_000;
                }));
    }

    /// <summary>
    /// Une ligne par demande à l'API : méthode, adresse, résultat, durée. Ce qui suit « ? » n'est jamais écrit :
    /// la liaison en direct y met son jeton, et les listes le texte cherché.
    /// </summary>
    public static void UseKiwibiRequestLogging(this IApplicationBuilder app, string livePath) => app.UseSerilogRequestLogging(options =>
    {
        // Sinon, il écrit dans le journal global de Serilog, qui n'est pas branché.
        options.Logger = app.ApplicationServices.GetRequiredService<Serilog.ILogger>();
        options.MessageTemplate = "{RequestMethod:l} {RequestPath:l} : {StatusCode} en {Elapsed:0} ms";
        options.IncludeQueryInRequestPath = false;
        options.GetLevel = (context, _, error) => Level(context, error, livePath);
    });

    private static LogEventLevel Level(HttpContext context, Exception? error, string livePath)
    {
        var path = context.Request.Path;
        if (error is not null || context.Response.StatusCode >= 500) return LogEventLevel.Error;
        // Une liaison en direct dure des heures ; l'état du serveur est demandé sans arrêt ; une page n'est qu'un fichier.
        return path.StartsWithSegments(livePath) || path.StartsWithSegments("/api/health") || !path.StartsWithSegments("/api")
            ? LogEventLevel.Debug : LogEventLevel.Information;
    }
}
