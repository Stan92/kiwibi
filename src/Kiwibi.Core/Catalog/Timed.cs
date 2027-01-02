namespace Kiwibi.Core.Catalog;

/// <summary>
/// Une commande à durée limitée : « allume la lampe pendant une heure ». Kiwibi remet ensuite lui-même la valeur
/// d'avant, sauf si quelqu'un a changé le réglage entre-temps.
/// </summary>
public static class Timed
{
    public const int MinMinutes = 1, MaxMinutes = 24 * 60;

    /// <summary>Un réglage dont la carte annonce la valeur : sans elle, Kiwibi ne saurait pas quoi remettre.</summary>
    public static bool Fits(Order order) => !order.Manual && order.Parameters.Length > 0
        && order.Parameters.All(p => p.Kind is ParameterKind.Switch or ParameterKind.Number or ParameterKind.Choice or ParameterKind.Color);

    public static Text? Check(int minutes) =>
        minutes is < MinMinutes or > MaxMinutes ? T("Choisissez une durée d'une minute à 24 heures.") : null;

    /// <summary>Les valeurs à remettre à la fin, ou null si la carte ne les annonce pas toutes.</summary>
    public static Dictionary<string, string>? Before(Order order, IReadOnlyDictionary<string, string> current) =>
        order.Read(current) is (var read, null) && order.Parameters.All(p => read.ContainsKey(p.Code)) ? read : null;

    /// <summary>Le réglage a les valeurs données : rien ne changerait, ou personne n'y a touché depuis.</summary>
    public static bool Same(Order order, IReadOnlyDictionary<string, string> current, IReadOnlyDictionary<string, string> values) =>
        Before(order, current) is { } now && order.Parameters.All(p => values.GetValueOrDefault(p.Code) == now[p.Code]);
}
