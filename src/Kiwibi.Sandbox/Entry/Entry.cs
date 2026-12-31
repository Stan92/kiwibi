using System.Net.Mail;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Accounts;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Sandbox.Entry;

/// <summary>
/// Le lien d'entrée envoyé par e-mail : l'adresse et la langue, chiffrées et datées. Il vaut 30 minutes, et peut servir
/// plusieurs fois : c'est aussi le moyen de revenir dans son espace depuis un autre navigateur. Rien n'est gardé en base.
/// </summary>
public sealed class EntryLinks(IDataProtectionProvider protection)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private readonly ITimeLimitedDataProtector _protector = protection.CreateProtector("Kiwibi.Sandbox.Entry").ToTimeLimitedDataProtector();

    public string Create(string email, string language) => _protector.Protect($"{language}\n{email}", Lifetime);

    /// <summary>Null pour un lien abîmé ou trop vieux.</summary>
    public (string Email, string Language)? Read(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try
        {
            var parts = _protector.Unprotect(token).Split('\n', 2);
            return parts.Length == 2 ? (parts[1], parts[0]) : null;
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    /// <summary>En minuscules, sans espaces autour ; null si ce n'est pas une adresse.</summary>
    public static string? Clean(string? email)
    {
        var text = email?.Trim().ToLowerInvariant();
        return text is { Length: > 0 and <= 256 } && MailAddress.TryCreate(text, out var address) && address.Address == text && text.Contains('.')
            ? text : null;
    }
}

/// <summary>
/// Le visiteur, d'un navigateur à l'autre : l'identifiant de son espace, chiffré, dans un cookie qui disparaît avec lui.
/// Ni mot de passe ni compte à créer.
/// </summary>
public sealed class SpaceCookie(IDataProtectionProvider protection)
{
    public const string Name = "kiwibi_sandbox";

    private readonly IDataProtector _protector = protection.CreateProtector("Kiwibi.Sandbox.Space");

    public void Give(HttpContext http, Guid space, DateTimeOffset until) =>
        http.Response.Cookies.Append(Name, _protector.Protect(space.ToString()), Options(http, until));

    public void Take(HttpContext http) => http.Response.Cookies.Delete(Name, Options(http, null));

    public Guid? Read(HttpContext http)
    {
        if (http.Request.Cookies[Name] is not { Length: > 0 } value) return null;
        try { return Guid.TryParse(_protector.Unprotect(value), out var space) ? space : null; }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    private static CookieOptions Options(HttpContext http, DateTimeOffset? until) => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/api", Expires = until,
        Secure = http.Request.IsHttps,   // toujours vrai en ligne ; en développement, la page est en HTTP
    };
}

/// <summary>L'e-mail du lien d'entrée. Présent seulement si l'envoi d'e-mails est réglé.</summary>
public sealed class EntryMails(IMailer mailer, Uri site)
{
    public void Link(string email, string language, string token) =>
        mailer.Enqueue(new Mail(email, "", T("Votre espace d'essai Kiwibi"), new MailContent(
            T("Votre espace d'essai"),
            [
                T("Voici le lien de votre espace d'essai Kiwibi, avec quatre cartes virtuelles à faire vivre et à commander."),
                T($"Votre espace dure {SandboxSpace.Lifetime.TotalHours:0} heures. Il sera ensuite effacé automatiquement, avec tout ce qu'il contient. Vous pouvez aussi l'effacer vous-même à tout moment."),
            ],
            T($"Ce lien vaut {EntryLinks.Lifetime.TotalMinutes:0} minutes. Si vous n'avez rien demandé, ignorez cet e-mail : aucun espace n'est ouvert sans lui."),
            new MailButton(T("Ouvrir mon espace"), new Uri(site, $"enter#{token}").AbsoluteUri)), Language: language));
}
