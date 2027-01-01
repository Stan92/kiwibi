using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Kiwibi.Application.Infrastructure.Mailing;

namespace Kiwibi.Admin.UseCases;

/// <summary>Un service à surveiller : « hôte:port », ou une adresse http qui doit répondre par un succès.</summary>
public sealed record ServiceTarget(string Name, string Address, bool Essential);

public sealed record MachineState(long Free, long Total, long? MemoryUsed, long? MemoryTotal, DateTimeOffset? UpSince);

/// <summary>Ce que l'administration vérifie sans aucun droit sur la machine : elle se connecte, et lit ce que voit tout programme.</summary>
public interface IServiceProbes
{
    IReadOnlyList<ServiceTarget> Targets { get; }
    /// <summary>Les adresses dont le certificat se lit : (nom montré, hôte, port).</summary>
    IReadOnlyList<(string Name, string Host, int Port)> Certificates { get; }
    Task<bool> AnswersAsync(ServiceTarget target, CancellationToken stop);
    /// <summary>La fin du certificat ; null si rien n'a répondu.</summary>
    Task<DateTimeOffset?> CertificateEndAsync(string host, int port, CancellationToken stop);
    /// <summary>Null : aucun serveur d'envoi n'est réglé.</summary>
    Task<bool?> MailServerAnswersAsync(CancellationToken stop);
    MachineState Machine(DateTimeOffset now);
}

public sealed class ServiceProbes : IServiceProbes
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly HttpClient Http = new() { Timeout = Limit };
    private readonly IMailTransport? _mails;

    public ServiceProbes(IConfiguration settings, IServiceProvider services)
    {
        _mails = services.GetService<IMailTransport>();
        var targets = new List<ServiceTarget>();
        if (settings["Kiwibi:Admin:KiwibiInternalUrl"]?.TrimEnd('/') is { Length: > 0 } kiwibi) targets.Add(new("kiwibi", $"{kiwibi}/api/health/ready", true));
        targets.AddRange(settings.GetSection("Kiwibi:Service:Targets").GetChildren()
            .Where(t => t.Value is { Length: > 0 }).Select(t => new ServiceTarget(t.Key.ToLowerInvariant(), t.Value!, t.Key.Equals("mosquitto", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(t => t.Essential).ThenBy(t => t.Name, StringComparer.Ordinal));
        Targets = targets;

        var certificates = new[] { settings["Kiwibi:Admin:AppUrl"], settings["Kiwibi:PublicUrl"] }
            .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps ? url : null).OfType<Uri>()
            .Select(u => (Name: u.Host, u.Host, u.Port)).Distinct().ToList();
        if (Split(settings["Kiwibi:Service:CardCertificate"]) is var (host, port)) certificates.Add(("cards", host, port));
        Certificates = certificates;
    }

    public IReadOnlyList<ServiceTarget> Targets { get; }
    public IReadOnlyList<(string Name, string Host, int Port)> Certificates { get; }

    private static (string Host, int Port)? Split(string? address) =>
        address?.Split(':') is [{ Length: > 0 } host, var port] && int.TryParse(port, out var number) ? (host, number) : null;

    public async Task<bool> AnswersAsync(ServiceTarget target, CancellationToken stop)
    {
        using var limit = Limited(stop);
        try
        {
            if (target.Address.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                using var answer = await Http.GetAsync(target.Address, limit.Token);
                return answer.IsSuccessStatusCode;
            }
            if (Split(target.Address) is not var (host, port)) return false;
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException or HttpRequestException or OperationCanceledException && !stop.IsCancellationRequested) { return false; }
    }

    public async Task<DateTimeOffset?> CertificateEndAsync(string host, int port, CancellationToken stop)
    {
        using var limit = Limited(stop);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token);
            DateTimeOffset? end = null;
            // Il n'a pas à être reconnu : on ne lit que sa date, et rien n'est envoyé.
            await using var secure = new SslStream(client.GetStream(), false, (_, certificate, _, _) =>
            {
                if (certificate is X509Certificate2 read) end = new DateTimeOffset(read.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                return true;
            });
            try { await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, limit.Token); }
            catch (Exception e) when (e is AuthenticationException or IOException && end is not null) { }   // la date est déjà lue
            return end;
        }
        catch (Exception e) when (e is SocketException or AuthenticationException or IOException or OperationCanceledException && !stop.IsCancellationRequested) { return null; }
    }

    public async Task<bool?> MailServerAnswersAsync(CancellationToken stop) => _mails is null ? null : await _mails.AnswersAsync(stop);

    public MachineState Machine(DateTimeOffset now)
    {
        // Dans un conteneur aussi, la racine est sur le disque du serveur : c'est là que Docker range tout.
        var disk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(AppContext.BaseDirectory))!);
        var memory = ReadMemory();
        return new MachineState(disk.AvailableFreeSpace, disk.TotalSize, memory?.Used, memory?.Total, UpSince(now));
    }

    private static (long Used, long Total)? ReadMemory()
    {
        if (!File.Exists("/proc/meminfo")) return null;
        var lines = File.ReadAllLines("/proc/meminfo").Select(l => l.Split([':', ' '], StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length >= 2)
            .ToDictionary(p => p[0], p => long.TryParse(p[1], out var kilobytes) ? kilobytes * 1024 : 0);
        return lines.TryGetValue("MemTotal", out var total) && lines.TryGetValue("MemAvailable", out var free) ? (total - free, total) : null;
    }

    private static DateTimeOffset? UpSince(DateTimeOffset now) =>
        File.Exists("/proc/uptime") && double.TryParse(File.ReadAllText("/proc/uptime").Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture, out var seconds)
            ? now.AddSeconds(-seconds) : null;

    private static CancellationTokenSource Limited(CancellationToken stop)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Limit);
        return limit;
    }
}
