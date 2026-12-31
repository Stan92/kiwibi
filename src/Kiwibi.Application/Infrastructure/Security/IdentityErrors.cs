using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Application.Infrastructure.Security;

/// <summary>Les erreurs d'inscription que l'utilisateur peut rencontrer, dans la langue de la demande.</summary>
public sealed class IdentityErrors : IdentityErrorDescriber
{
    private static Text Taken => T("Cette adresse e-mail est déjà utilisée.");
    private static Text BadEmail => T("Cette adresse e-mail n'est pas valide.");

    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), Taken);
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), Taken);
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), BadEmail);
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), BadEmail);
    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), T($"Le mot de passe doit avoir au moins {length} caractères."));
    public override IdentityError PasswordRequiresLower() =>
        Error(nameof(PasswordRequiresLower), T("Le mot de passe doit avoir au moins une minuscule."));
    public override IdentityError PasswordRequiresUpper() =>
        Error(nameof(PasswordRequiresUpper), T("Le mot de passe doit avoir au moins une majuscule."));
    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), T("Le mot de passe doit avoir au moins un chiffre."));
    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Error(nameof(PasswordRequiresNonAlphanumeric), T("Le mot de passe doit avoir au moins un caractère spécial."));

    private static IdentityError Error(string code, Text description) => new() { Code = code, Description = description.ToString() };
}
