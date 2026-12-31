using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Kiwibi.Application.Infrastructure.Security;

/// <summary>Les réglages « Kiwibi:Jwt ».</summary>
public sealed class JwtSettings
{
    public const string Issuer = "kiwibi";

    /// <summary>Secrète, propre à chaque installation. Qui la connaît peut se faire passer pour n'importe qui.</summary>
    public string SigningKey { get; set; } = "";
    public TimeSpan AccessLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Sans utilisation pendant cette durée, il faut se reconnecter.</summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(30);

    public SymmetricSecurityKey Key => SigningKey.Length >= 32
        ? new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
        : throw new InvalidOperationException("Réglage « Kiwibi:Jwt:SigningKey » absent ou trop court (32 caractères au moins) : voir README.md.");

    public TokenValidationParameters Validation => new()
    {
        ValidIssuer = Issuer, ValidAudience = Issuer, IssuerSigningKey = Key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256], ClockSkew = TimeSpan.FromSeconds(30),
    };
}
