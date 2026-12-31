using Kiwibi.Core.Catalog;

namespace Kiwibi.Core.Walls;

/// <summary>Les règles d'un écran mural : un accès propre à une tablette, sans personne derrière.</summary>
public static class WallRules
{
    public const int MaxName = 80;
    public const int MaxPerAccount = 20;
    /// <summary>Le code à scanner ne vaut que ce temps, et une seule fois.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Les lettres et chiffres d'un code : sans 0, O, 1, I ni L, qui se confondent quand on les recopie. Huit signes
    /// (environ 40 bits) suffisent : le code ne vit que 15 minutes, une fois, et les essais sont limités par adresse.
    /// </summary>
    private const string LinkAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>Un code à scanner ou à taper sur la tablette : « ABCD-EFGH ».</summary>
    public static string NewLinkCode()
    {
        var signs = System.Security.Cryptography.RandomNumberGenerator.GetItems<char>(LinkAlphabet, 8);
        return $"{new string(signs, 0, 4)}-{new string(signs, 4, 4)}";
    }

    /// <summary>Le code tel qu'il a été tapé, ramené à sa forme écrite : majuscules, sans espace ni tiret.</summary>
    public static string NormalizeLinkCode(string code)
    {
        var signs = code.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray();
        return signs.Length == 8 ? $"{new string(signs, 0, 4)}-{new string(signs, 4, 4)}" : new string(signs);
    }
    /// <summary>La dernière vue d'un écran n'est réécrite qu'au plus une fois par ce temps.</summary>
    public static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(5);
    public static readonly TimeOnly NightFrom = new(22, 0);
    public static readonly TimeOnly NightTo = new(7, 0);

    /// <summary>Pas de nuit, ou une nuit qui commence et finit à des heures différentes.</summary>
    public static bool IsValidNight(TimeOnly? from, TimeOnly? to) => (from, to) switch
    {
        (null, null) => true,
        ({ } f, { } t) => f != t,
        _ => false,
    };

    /// <summary>
    /// Un ordre qui se donne d'un bouton de l'écran, devant lequel passe n'importe qui : jamais d'ordre interne,
    /// d'extinction (il faudrait rebrancher la carte), d'avertissement, de dessin, de texte (un message) ni de stations.
    /// </summary>
    public static bool Fits(Order order) =>
        order is { Internal: false, Warning: null } && order.Code != Order.Shutdown
        && order.Parameters.All(p => p.Kind is not (ParameterKind.Drawing or ParameterKind.Stations or ParameterKind.Text));

    /// <summary>Une nuit peut passer minuit (22 h à 7 h).</summary>
    public static bool IsNight(TimeOnly now, TimeOnly from, TimeOnly to) =>
        from < to ? now >= from && now < to : now >= from || now < to;
}
