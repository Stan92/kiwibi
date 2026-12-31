using Kiwibi.Core.Search;

namespace Kiwibi.Core.Places;

/// <summary>
/// Les icônes d'une pièce, en mots : l'écran choisit le dessin. Elle est proposée d'après le nom, en français comme en
/// anglais, et peut être changée.
/// </summary>
public static class RoomIcons
{
    public const string Other = "other";

    // Les mêmes mots sont dans l'écran (room-icon.ts), qui montre l'icône pendant la saisie.
    // Du plus précis au plus général : « Salle de bain » avant « Salle », « Living room » avant « Room ».
    private static readonly (string Icon, string[] Words)[] Guesses =
    [
        ("bathroom", ["salle de bain", "salle d'eau", "douche", "bathroom", "shower"]),
        ("toilet", ["toilette", "wc", "toilet", "restroom"]),
        ("kitchen", ["cuisine", "kitchen"]),
        ("dining", ["salle a manger", "dining"]),
        ("kids", ["enfant", "bebe", "jeux", "kid", "nursery", "baby", "playroom"]),
        ("living", ["salon", "sejour", "living", "lounge", "family room"]),
        ("bedroom", ["chambre", "bedroom", "dortoir"]),
        ("office", ["bureau", "atelier", "office", "study", "workshop"]),
        ("garage", ["garage", "parking", "carport"]),
        ("laundry", ["buanderie", "lingerie", "laundry"]),
        ("basement", ["cave", "sous-sol", "cellier", "basement", "cellar", "pantry"]),
        ("attic", ["grenier", "combles", "attic", "loft"]),
        ("garden", ["jardin", "serre", "potager", "garden", "greenhouse", "yard"]),
        ("terrace", ["terrasse", "balcon", "veranda", "terrace", "balcony", "patio", "porch"]),
        ("entrance", ["entree", "couloir", "hall", "palier", "escalier", "entrance", "entry", "hallway", "corridor", "stairs"]),
    ];

    public static readonly IReadOnlySet<string> All = Guesses.Select(g => g.Icon).Append(Other).ToHashSet();

    public static string For(string name)
    {
        // Le début d'un mot : « Bureaux » est un bureau, « Scave » n'est pas une cave.
        var text = " " + Spaced(SearchText.Fold(name));
        return Guesses.FirstOrDefault(g => g.Words.Any(w => text.Contains(" " + Spaced(w)))).Icon ?? Other;
    }

    /// <summary>« Chambre d'enfant » contient le mot « enfant ».</summary>
    private static string Spaced(string text) => text.Replace('-', ' ').Replace('\'', ' ').Replace('’', ' ');
}
