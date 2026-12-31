using Kiwibi.Admin.Domain;
using Kiwibi.Application.Auth;
using Microsoft.AspNetCore.DataProtection;

namespace Kiwibi.Admin.Security;

/// <summary>Prouve pendant cinq minutes que le mot de passe était bon, en attendant le second code.</summary>
public sealed class OperatorTwoFactorTickets(IDataProtectionProvider protection)
    : UserTickets<Operator>(protection, "Kiwibi.Admin.TwoFactor", TimeSpan.FromMinutes(5));

/// <summary>Prouve pendant dix minutes que le mot de passe était bon : la double authentification reste à régler.</summary>
public sealed class OperatorSetupTickets(IDataProtectionProvider protection)
    : UserTickets<Operator>(protection, "Kiwibi.Admin.Setup", TimeSpan.FromMinutes(10));

/// <summary>Le lien pour choisir son mot de passe : premier accès, invitation, ou accès perdu.</summary>
public sealed class OperatorLinkTickets(IDataProtectionProvider protection)
    : UserTickets<Operator>(protection, "Kiwibi.Admin.Link", Lifetime)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
}
