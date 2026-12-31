using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Web;

/// <summary>Ce qui freine un intrus avant même qu'il ait un compte : nombre d'essais par connexion, et consignes données au navigateur.</summary>
public static class Protection
{
    /// <summary>Pour les adresses ouvertes à tous : connexion, inscription, mot de passe oublié, invitation.</summary>
    public const string Entry = "entry";
    /// <summary>Pour les inscriptions : quelques-unes par heure et par connexion, contre les robots qui créent des comptes.</summary>
    public const string SignUp = "sign-up";
    /// <summary>Pour les questions à l'assistant : chacune coûte de l'argent au compte.</summary>
    public const string Assistant = "assistant";

    /// <summary>Pour les lectures d'une application reliée.</summary>
    public const string Apps = "apps";

    public static void AddKiwibiProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var perMinute = configuration.GetValue("Kiwibi:Security:EntryRequestsPerMinute", 20);
        var questions = configuration.GetValue("Kiwibi:Ai:QuestionsPerMinute", 10);
        var readings = configuration.GetValue("Kiwibi:Mcp:CallsPerMinute", 60);
        var signUps = configuration.GetValue("Kiwibi:Security:SignUpsPerHour", 5);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) => new ValueTask(Results
                .Problem((context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName switch
                {
                    Assistant or Apps => T("Trop de demandes à la suite. Réessayez dans une minute."),
                    SignUp => T("Trop d'inscriptions depuis votre connexion. Réessayez dans une heure."),
                    _ => T("Trop d'essais depuis votre connexion. Réessayez dans une minute."),
                }).ToString(), statusCode: StatusCodes.Status429TooManyRequests)
                .ExecuteAsync(context.HttpContext));
            // Le verrouillage d'un compte arrête celui qui s'acharne sur une adresse e-mail ; ceci arrête celui qui en essaie mille.
            options.AddPolicy(Entry, http => Source(http.Connection.RemoteIpAddress) is { } source
                ? RateLimitPartition.GetSlidingWindowLimiter(source, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6,
                })
                // Seulement quand le serveur est appelé sans réseau, par ses propres essais.
                : RateLimitPartition.GetNoLimiter(string.Empty));
            options.AddPolicy(SignUp, http => Source(http.Connection.RemoteIpAddress) is { } source
                ? RateLimitPartition.GetSlidingWindowLimiter(source, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = signUps, Window = TimeSpan.FromHours(1), SegmentsPerWindow = 6,
                })
                : RateLimitPartition.GetNoLimiter(string.Empty));
            // Par personne, où qu'elle soit connectée. Sans identité, la demande est refusée plus loin.
            options.AddPolicy(Assistant, http => PerPerson(http, questions));
            options.AddPolicy(Apps, http => PerPerson(http, readings));
        });
        // Pas les sous-domaines : ils ne sont pas tous à Kiwibi.
        services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
    }

    /// <summary>
    /// Par personne connue ; sinon par connexion : l'administration reconnaît ses exploitants plus loin, par leur
    /// cookie, après ce compte.
    /// </summary>
    private static RateLimitPartition<string> PerPerson(HttpContext http, int perMinute) => RateLimitPartition.GetSlidingWindowLimiter(
        http.User.FindFirst("sub")?.Value ?? Source(http.Connection.RemoteIpAddress) ?? string.Empty, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6,
        });

    /// <summary>
    /// D'où vient la demande. En IPv6, un abonné reçoit tout un bloc d'adresses (/64) : c'est le bloc qui compte, sinon
    /// il suffirait d'en changer à chaque essai.
    /// </summary>
    public static string? Source(IPAddress? address)
    {
        if (address is null) return null;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }

    /// <summary>L'adresse du visiteur, sous sa forme courte quand c'est de l'IPv4 présentée en IPv6.</summary>
    public static string? Address(IPAddress? address) =>
        address is null ? null : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();

    /// <summary>Qui fait la demande : son navigateur et son adresse.</summary>
    public static Visitor Visitor(this HttpContext http) =>
        new(http.Request.Headers.UserAgent.ToString(), Address(http.Connection.RemoteIpAddress));

    public static void UseKiwibiProtection(this WebApplication app)
    {
        app.UseHsts();   // sans effet en HTTP et sur « localhost »
        var policy = ContentPolicy(app.Configuration["Kiwibi:Map:TileUrl"]);
        app.Use((http, next) =>
        {
            var headers = http.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            // Aux autres sites, seul le nom du site est dit, jamais la page : le fond de carte d'OpenStreetMap refuse
            // (403) ceux qui ne disent pas d'où ils viennent.
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(self), geolocation=(self)";
            headers.ContentSecurityPolicy = policy;
            return next(http);
        });
    }

    /// <summary>
    /// Ce que la page a le droit de charger : rien d'ailleurs que d'ici, sauf le fond de carte. Un script glissé dans
    /// une page ne peut donc ni s'exécuter depuis un autre site, ni y envoyer ce qu'il lit.
    /// </summary>
    public static string ContentPolicy(string? tileUrl)
    {
        // Sous Linux, « /tuiles/… » se lit comme l'adresse d'un fichier : seule une adresse web désigne un autre site.
        var elsewhere = Uri.TryCreate(tileUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https";
        var tiles = elsewhere ? $" {url!.Scheme}://{url.Authority}" : "";
        return string.Join("; ",
            "default-src 'self'",
            "script-src 'self'",
            "style-src 'self' 'unsafe-inline'",   // Angular et Leaflet posent des styles sur les éléments
            $"img-src 'self' data: blob:{tiles}",   // photos et avatars privés arrivent en « blob: »
            "font-src 'self' data:",
            "connect-src 'self'",
            "media-src 'self'",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'",
            "frame-ancestors 'none'");
    }
}
