namespace Kiwibi.Core.Accounts;

/// <summary>
/// Ce qu'est un compte, donné à sa création et jamais changé : un vrai client, le compte des démonstrations, ou un espace
/// du bac à sable, effacé à sa date de fin.
/// </summary>
public enum AccountKind
{
    Customer,
    Demo,
    Sandbox,
}

public static class AccountKinds
{
    /// <summary>Le code gardé en base et donné à l'administration : « customer », « demo », « sandbox ».</summary>
    public static string Code(this AccountKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>Un code inconnu, ou un numéro, se lit comme un client.</summary>
    public static AccountKind Parse(string code) =>
        code.Length > 0 && !char.IsAsciiDigit(code[0]) && Enum.TryParse<AccountKind>(code, ignoreCase: true, out var kind) && Enum.IsDefined(kind)
            ? kind : AccountKind.Customer;

    /// <summary>
    /// Le domaine des adresses données aux utilisateurs du bac à sable, sans réglage : réservé, il n'existe nulle part
    /// (RFC 2606). Une installation peut en régler un à elle (Kiwibi:Sandbox:MailDomain). Dans les deux cas, la même
    /// adresse réelle peut servir à un vrai compte et au bac à sable.
    /// </summary>
    public const string SandboxDomain = "sandbox.invalid";

    /// <summary>
    /// Faux pour une adresse d'un domaine « .invalid », ou du domaine du bac à sable réglé (sous-domaines compris) :
    /// aucun e-mail n'y part.
    /// </summary>
    public static bool CanReceiveMail(string address, string? sandboxDomain = null)
    {
        var at = address.LastIndexOf('@');
        var domain = at < 0 ? "" : address[(at + 1)..].TrimEnd('.');
        return domain.Length > 0 && !Within(domain, "invalid")
            && !(sandboxDomain?.Trim().TrimEnd('.') is { Length: > 0 } sandbox && Within(domain, sandbox));
    }

    private static bool Within(string domain, string parent) =>
        domain.Equals(parent, StringComparison.OrdinalIgnoreCase) || domain.EndsWith("." + parent, StringComparison.OrdinalIgnoreCase);
}
