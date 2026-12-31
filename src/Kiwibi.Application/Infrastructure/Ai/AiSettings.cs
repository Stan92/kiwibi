using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;

namespace Kiwibi.Application.Infrastructure.Ai;

/// <summary>Le modèle d'un service. Les modèles changent souvent : leurs noms sont des réglages.</summary>
public sealed class AiRoute
{
    public AiProvider Provider { get; set; }
    public string Model { get; set; } = "";
}

public sealed class AiSettings
{
    /// <summary>Où joindre les services d'IA. À changer seulement pour passer par un relais, ou pour les essais.</summary>
    public string OpenAiUrl { get; set; } = "https://api.openai.com";
    public string AnthropicUrl { get; set; } = "https://api.anthropic.com";
    /// <summary>Pour chaque besoin, les modèles à employer, le préféré d'abord. Seuls ceux dont le compte a la clé servent.</summary>
    public Dictionary<AiNeed, AiRoute[]> Routes { get; set; } = [];
    /// <summary>Le plus d'appels qu'un compte peut faire en un mois. Zéro : pas de plafond.</summary>
    public int MonthlyCalls { get; set; } = 2000;
}
