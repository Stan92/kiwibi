using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Application.Infrastructure.Security;

/// <summary>
/// La règle des mots de passe, la même pour les clients et pour les exploitants. Affichée pendant la saisie par
/// web/src/app/shared/new-password.ts : changer les deux ensemble.
/// </summary>
public static class PasswordRules
{
    public static PasswordOptions Create() => new()
    {
        RequiredLength = 10,
        RequireDigit = true, RequireLowercase = true, RequireUppercase = true, RequireNonAlphanumeric = true,
    };
}
