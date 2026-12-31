using Kiwibi.Core.Security;

namespace Kiwibi.Application.Infrastructure.Security;

/// <summary>Une application que Kiwibi connaît. Les autres sont refusées : n'importe qui peut se dire « Claude ».</summary>
public sealed class KnownApp
{
    /// <summary>Gardé en base : ne pas le changer.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>L'identifiant qu'elle présente : l'adresse de sa fiche publique.</summary>
    public string ClientId { get; set; } = "";
    public string[] ReturnAddresses { get; set; } = [];
}

/// <summary>Les applications d'IA extérieures qui peuvent lire Kiwibi.</summary>
public sealed class AppSettings
{
    /// <summary>L'adresse publique de Kiwibi. Null : rien ne peut être relié.</summary>
    public Uri? Site { get; set; }
    public KnownApp[] Clients { get; set; } = [];

    public string Issuer => Site!.AbsoluteUri.TrimEnd('/');
    /// <summary>Ce que la personne recopie dans son application, et le seul endroit où ses jetons servent.</summary>
    public string Address => $"{Issuer}/mcp";

    public KnownApp? Find(string? clientId, string? returnAddress) =>
        Clients.FirstOrDefault(c => c.ClientId == clientId && c.ReturnAddresses.Any(a => AppLinks.IsReturnAddress(a, returnAddress)));

    public string NameOf(string code) => Clients.FirstOrDefault(c => c.Code == code)?.Name ?? code;
}
