using Kiwibi.Core.Notifications;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Application.Notifications;

/// <summary>
/// Le jeton du lien « Ne plus recevoir ces e-mails » : une personne et une liste (une catégorie, ou le bulletin), signés
/// par le serveur. Sans date limite, comme un lien de désabonnement doit l'être ; il ne donne aucun autre droit.
/// </summary>
public sealed class UnsubscribeTokens(IDataProtectionProvider protection)
{
    /// <summary>Le bulletin a son propre réglage : ce n'est pas une catégorie.</summary>
    public const string Bulletin = "bulletin";
    /// <summary>Les mesures envoyées chaque jour, semaine ou mois : le lien coupe les trois.</summary>
    public const string Readings = "readings";

    private readonly IDataProtector _protector = protection.CreateProtector("Kiwibi.Unsubscribe");

    /// <param name="list">Le code d'une catégorie (<see cref="Topics.Code"/>) ou <see cref="Bulletin"/>, ou <see cref="Readings"/>.</param>
    public string For(Guid user, string list) => _protector.Protect($"{user:N}|{list}");

    /// <summary>Rien si le jeton est faux, abîmé ou signé par un autre serveur.</summary>
    public (Guid User, string List)? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1000) return null;
        string text;
        try { text = _protector.Unprotect(token); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        catch (FormatException) { return null; }
        var parts = text.Split('|');
        return parts.Length == 2 && Guid.TryParseExact(parts[0], "N", out var user)
               && (parts[1] is Bulletin or Readings || Topics.Parse(parts[1]) is not null)
            ? (user, parts[1]) : null;
    }
}
