namespace Kiwibi.Core.Scenes;

/// <summary>Les limites d'une ambiance.</summary>
public static class SceneRules
{
    public const int MaxPerPlace = 12;
    /// <summary>Une ampoule allumée en prend trois : allumée, luminosité, blanc ou couleur.</summary>
    public const int MaxSteps = 40;
    /// <summary>Après ce temps, « Remettre comme avant » surprendrait plus qu'il n'aiderait.</summary>
    public static readonly TimeSpan BackFor = TimeSpan.FromMinutes(10);

    /// <summary>Les icônes, en mots : l'écran choisit le dessin.</summary>
    public static readonly IReadOnlyList<string> Icons = ["film", "sun", "moon", "meal", "leave", "party", "read", "work", "relax", "music"];
}
