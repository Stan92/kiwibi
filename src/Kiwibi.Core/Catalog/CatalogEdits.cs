namespace Kiwibi.Core.Catalog;

/// <summary>
/// Les règles d'une modification du catalogue faite à la main (par l'administration). Un code ne change jamais : les
/// cartes l'envoient, et les règles, programmations, favoris et scénarios des clients le citent.
/// </summary>
public static class CatalogEdits
{
    /// <summary>Ces sortes demandent du code dans Kiwibi et dans les cartes : elles ne s'ajoutent pas à la main.</summary>
    private static readonly ParameterKind[] Coded = [ParameterKind.Drawing, ParameterKind.Stations];

    /// <summary>Erreur non nulle si ce signal ne peut pas être enregistré, à la place de « before » (null : ajout).</summary>
    public static Text? Check(Signal signal, Signal? before)
    {
        if (string.IsNullOrWhiteSpace(signal.Name) || signal.Name.Length > 60) return T("Donnez un nom de 60 caractères au plus.");
        if (before is not null && before.Kind != signal.Kind) return T("Une mesure ne devient pas un événement, ni l'inverse : créez-en un autre.");
        return signal.Check();
    }

    /// <summary>
    /// Erreur non nulle si cet ordre ne peut pas être enregistré, à la place de « before » (null : ajout). Déjà utilisé,
    /// un ordre garde ses paramètres (code et sorte) et ses choix : on peut seulement en ajouter, facultatifs.
    /// </summary>
    public static Text? Check(Order order, Order? before, bool used)
    {
        if (string.IsNullOrWhiteSpace(order.Name) || order.Name.Length > 60) return T("Donnez un nom de 60 caractères au plus.");
        if (order.Internal || before?.Internal == true) return T("Cet ordre est envoyé par Kiwibi lui-même : il ne se modifie pas.");
        var known = before?.Parameters ?? [];
        if (order.Parameters.Any(p => Coded.Contains(p.Kind) && !known.Any(k => k.Code == p.Code && k.Kind == p.Kind)))
            return T("Un dessin ou une liste de stations demande du code dans Kiwibi et dans les cartes : ils ne s'ajoutent pas ici.");
        if (order.Check() is { } error) return error;
        if (before is null || !used) return null;

        foreach (var old in known)
        {
            var now = order.Parameters.FirstOrDefault(p => p.Code == old.Code);
            if (now is null || now.Kind != old.Kind)
                return T($"« {old.Name} » sert déjà : on ne le retire pas et sa sorte ne change pas.");
            if (old.Choices.Any(c => now.Choices.All(n => n.Code != c.Code)))
                return T($"« {old.Name} » sert déjà : on ne retire aucun de ses choix.");
        }
        return order.Parameters.FirstOrDefault(p => p.Required && known.All(k => k.Code != p.Code)) is { } added
            ? T($"« {added.Name} » : un paramètre ajouté à un ordre qui sert déjà doit être facultatif.") : null;
    }
}
