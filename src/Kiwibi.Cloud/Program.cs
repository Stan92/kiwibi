using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Announcements;
using Kiwibi.Application.Demo;
using Kiwibi.Application.Infrastructure.Monitoring;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Web;
using Kiwibi.Cloud;
using Kiwibi.Cloud.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

builder.AddKiwibiMonitoring("kiwibi-cloud");
services.AddKiwibi(builder.Configuration);
services.AddKiwibiMessaging(builder.Configuration);

services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = builder.Configuration.GetSection("Kiwibi:Jwt").Get<JwtSettings>()!.Validation;
    // Un navigateur ne peut pas ajouter d'en-tête à un WebSocket : SignalR met le jeton dans l'adresse.
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Path.StartsWithSegments(LiveHub.Path)) context.Token = context.Request.Query["access_token"];
            return Task.CompletedTask;
        },
    };
});
services.AddKiwibiApps();
services.AddAuthorization();

services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
services.AddSingleton<IAccountNotifier, LiveNotifier>();
services.AddSingleton<IPersonNotifier, LivePerson>();
services.AddSingleton<IAnnouncementNotifier, LiveAnnouncements>();

services.AddProblemDetails();
services.AddKiwibiProtection(builder.Configuration);
services.AddKiwibiCompression();
services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();
await app.Services.PrepareKiwibiDatabaseAsync(app.Configuration);

app.UseKiwibiRequestLogging(LiveHub.Path);
app.UseResponseCompression();
app.UseExceptionHandler();
app.UseRequestLanguage();
app.UseKiwibiProtection();

// En version publiée, le front Angular est servi d'ici. Pendant le développement, il tourne à part
// (« npm start » dans web/) et envoie ici ses demandes « /api ».
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/api/health", (IConfiguration configuration) => new
{
    name = configuration["Kiwibi:Name"],   // le nom affiché, propre à chaque installation
    version = typeof(Program).Assembly.GetName().Version?.ToString(3),
}).DisableHttpMetrics();
// Pour Docker et la surveillance : « Healthy » si la base et Mosquitto répondent, sinon une erreur 503.
app.MapHealthChecks("/api/health/ready").DisableHttpMetrics();
app.MapSignIn();
app.MapAppAccess();
app.MapUnsubscribe();
// Ouverte à tous : les pages d'entrée la montrent aussi. Servie depuis la mémoire, sans lire la base.
app.MapGet("/api/announcement", (AnnouncementBoard board) => board.Current is { } shown ? Results.Json(shown) : Results.NoContent());

// Ouverte à tous : les cartes du compte de démonstration, s'il y en a un.
app.MapGet("/api/showcase", async (IServiceProvider all, CancellationToken stop) =>
    all.GetService<DemoShowcase>() is { } showcase ? Results.Ok(await showcase.ReadAsync(stop)) : Results.NoContent());

var api = app.MapGroup("/api").RequireAuthorization().AddEndpointFilter<AccountFilter>();
api.MapProfile();
api.MapPlaces();
api.MapDevices();
api.MapPhotos();
api.MapLive();
api.MapAlerts();
api.MapSchedules();
api.MapFavorites();
api.MapScenarios();
api.MapScenes();
api.MapModes();
api.MapQuestions();
api.MapMaps();
api.MapRadio();
api.MapUsers();
api.MapAi();
api.MapApps();
api.MapAssistance();
api.MapTrash();
api.MapWebhooks();
api.MapDataKeys();
api.MapSensors();
api.MapMachines();
api.MapCompatible();
api.MapWalls();
api.MapPasses();
api.MapFleet();
api.MapHelp();
api.MapSearch();

app.MapSandbox();
app.MapPlatform();
app.MapVideoAccess();
app.MapData();

// La liaison se ferme quand le jeton expire ; la page revient avec un jeton neuf, si sa session est encore valable.
app.MapHub<LiveHub>(LiveHub.Path, options => options.CloseOnAuthenticationExpiration = true)
    .DisableHttpMetrics();   // elle dure des heures : elle fausserait la durée des demandes

// Une adresse « /api » ou « /.well-known » inconnue est une erreur ; toute autre est une page du front.
app.Map("/api/{**path}", () => Results.NotFound());
app.Map("/.well-known/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

app.Run();
