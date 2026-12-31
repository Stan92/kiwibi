using Kiwibi.Application.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace Kiwibi.Application.Auth;

/// <summary>
/// Un ticket signé, donné à un utilisateur. Il cesse de valoir dès que son mot de passe ou son adresse change :
/// un ticket qui sert à changer l'un des deux ne sert donc qu'une fois.
/// </summary>
public abstract class UserTickets<TUser>(IDataProtectionProvider protection, string purpose, TimeSpan lifetime)
    where TUser : IdentityUser<Guid>
{
    private readonly ITimeLimitedDataProtector _protector = protection.CreateProtector(purpose).ToTimeLimitedDataProtector();

    /// <param name="detail">Ce que le ticket autorise, s'il faut le préciser.</param>
    public string Create(TUser user, string detail = "") =>
        _protector.Protect($"{user.Id}|{user.SecurityStamp}|{detail}", lifetime);

    /// <summary>Un ticket qui ne vaut que jusqu'à cette heure.</summary>
    public string Create(TUser user, DateTimeOffset until) =>
        _protector.Protect($"{user.Id}|{user.SecurityStamp}|", until);

    /// <summary>Null si le ticket est faux, périmé, ou a déjà servi.</summary>
    public async Task<(TUser User, string Detail)?> FindAsync(UserManager<TUser> users, string? ticket)
    {
        if (string.IsNullOrEmpty(ticket)) return null;
        try
        {
            return _protector.Unprotect(ticket).Split('|', 3) is [var id, var stamp, var detail]
                   && await users.FindByIdAsync(id) is { } user && user.SecurityStamp == stamp
                ? (user, detail) : null;
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
}

/// <summary>Prouve pendant cinq minutes que le mot de passe était bon, en attendant le second code.</summary>
public sealed class TwoFactorTickets(IDataProtectionProvider protection)
    : UserTickets<AppUser>(protection, "Kiwibi.TwoFactor", Lifetime)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
}

/// <summary>Le lien donné à un nouvel utilisateur, pour choisir son mot de passe.</summary>
public sealed class InvitationTickets(IDataProtectionProvider protection)
    : UserTickets<AppUser>(protection, "Kiwibi.Invitation", Lifetime)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
}

/// <summary>Le lien envoyé à qui a oublié son mot de passe.</summary>
public sealed class PasswordTickets(IDataProtectionProvider protection)
    : UserTickets<AppUser>(protection, "Kiwibi.Password", TimeSpan.FromHours(1));

/// <summary>Le lien envoyé à une nouvelle adresse e-mail, qu'il contient.</summary>
public sealed class AddressTickets(IDataProtectionProvider protection)
    : UserTickets<AppUser>(protection, "Kiwibi.Address", TimeSpan.FromHours(1));

/// <summary>
/// Le lien qui confirme l'adresse d'une inscription. Une inscription non confirmée dans ce délai est effacée : un lien
/// renvoyé ne vaut donc que jusqu'à la fin du délai, pas une heure de plus.
/// </summary>
public sealed class SignUpTickets(IDataProtectionProvider protection)
    : UserTickets<AppUser>(protection, "Kiwibi.SignUp", Lifetime)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
}

/// <summary>
/// Donné avec le formulaire d'inscription, et exigé avec lui : un robot qui écrit directement à l'adresse
/// d'inscription n'en a pas, et celui qui le demande doit attendre quelques secondes, comme une personne qui remplit
/// le formulaire.
/// </summary>
public sealed class SignUpForms(IDataProtectionProvider protection, TimeProvider clock, IConfiguration configuration)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);
    private readonly ITimeLimitedDataProtector _protector = protection.CreateProtector("Kiwibi.SignUpForm").ToTimeLimitedDataProtector();
    private readonly TimeSpan _minimum = TimeSpan.FromSeconds(configuration.GetValue("Kiwibi:Security:SignUpMinimumSeconds", 3));

    public string Create() => _protector.Protect(clock.GetUtcNow().ToUnixTimeMilliseconds().ToString(), Lifetime);

    /// <summary>Faux si le ticket manque, est faux, trop vieux, ou si le formulaire a été rempli trop vite.</summary>
    public bool Check(string? form)
    {
        if (string.IsNullOrEmpty(form)) return false;
        try
        {
            return long.TryParse(_protector.Unprotect(form), out var given)
                   && clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(given) >= _minimum;
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
    }
}
