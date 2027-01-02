namespace Kiwibi.Core.Compatibility;

/// <summary>Est-ce que cet appareil marche avec Kiwibi ? Jamais d'autre réponse que ces quatre-là.</summary>
public enum Answer
{
    /// <summary>Quelqu'un l'a fait marcher.</summary>
    Tried,
    /// <summary>Kiwibi connaît sa façon de parler, et rien d'autre n'est nécessaire.</summary>
    Should,
    /// <summary>Pareil, mais il faut un petit ordinateur entre les deux.</summary>
    Computer,
    No,
}

/// <summary>Par où un appareil entre dans Kiwibi.</summary>
public enum Entry { None, Card, Plug, Sensor, Zigbee, Machine, Camera }

/// <summary>Une sorte d'appareil, pour son nom et son icône. <paramref name="Color"/> est une clé des couleurs du front.</summary>
/// <param name="Words">D'autres mots qui y mènent.</param>
public sealed record CompatibleKind(Text Name, string Icon, string Color, Text? Words = null);

/// <summary>Un appareil du commerce.</summary>
/// <param name="Id">Le même d'une version à l'autre : il est dans l'adresse de sa fiche.</param>
/// <param name="About">Une phrase, presque toujours en anglais : celle de la bibliothèque d'où il vient.</param>
/// <param name="Does">Ce que l'on en aura dans Kiwibi, en mots simples.</param>
/// <param name="Why">Comment il parle à Kiwibi, ou pourquoi il ne peut pas.</param>
/// <param name="Instead">S'il ne marche pas : d'autres, qui marchent.</param>
public sealed record CompatibleDevice(
    string Id, string Brand, string Model, string? About, CompatibleKind Kind, Answer Answer, Entry Entry, Text[] Does, Text Why, string[] Instead)
{
    /// <summary>« XY-MD02 » commence déjà par sa marque, XY : elle n'est pas écrite deux fois.</summary>
    public string Name => Model.Length == 0 ? Brand : Model.StartsWith(Brand, StringComparison.OrdinalIgnoreCase) ? Model : $"{Brand} {Model}";
}
