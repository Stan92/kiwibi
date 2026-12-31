namespace Kiwibi.Core.Catalog;

/// <summary>Une sorte d'appareil : son rôle principal, pour son icône. <paramref name="Color"/> est une clé des couleurs du front.</summary>
public sealed record Category(string Code, Text Name, string Icon, string Color);

/// <summary>
/// La liste des catégories, tenue par Kiwibi comme le vocabulaire commun : une carte ne peut pas en inventer une.
/// Une seule par appareil, même s'il fait plusieurs choses : ses fonctions viennent de ses mesures et de ses ordres.
/// </summary>
public static class Categories
{
    public const string Sensor = "sensor";
    public const string Motion = "motion";
    public const string Camera = "camera";
    public const string Light = "light";
    public const string Display = "display";
    public const string Watch = "watch";
    public const string Gateway = "gateway";
    public const string Other = "other";

    public static readonly IReadOnlyList<Category> All =
    [
        new(Sensor, T("Capteur"), "bi-thermometer-half", "temperature"),
        new(Motion, T("Détecteur de présence"), "bi-person-walking", "humidity"),
        new("contact", T("Ouverture"), "bi-door-open", "humidity"),
        new(Camera, T("Caméra"), "bi-camera-video", "camera"),
        new(Light, T("Lumière"), "bi-lightbulb", "switch"),
        new("plug", T("Prise"), "bi-plug", "switch"),
        new("switch", T("Interrupteur"), "bi-toggle-on", "switch"),
        new("climate", T("Chauffage et climatisation"), "bi-fan", "temperature"),
        new("meter", T("Compteur"), "bi-lightning-charge", "camera"),
        new(Display, T("Écran"), "bi-chat-square-heart", "display"),
        new(Watch, T("Montre et horloge"), "bi-smartwatch", "watch"),
        new("radio", T("Radio"), "bi-broadcast", "display"),
        new("speaker", T("Enceinte et son"), "bi-speaker", "display"),
        new(Gateway, T("Passerelle"), "bi-diagram-3", "gateway"),
        new(Other, T("Autre"), "bi-cpu", "other"),
    ];

    private static readonly Dictionary<string, Category> ByCode = All.ToDictionary(c => c.Code);

    /// <summary>Null si Kiwibi ne la connaît pas.</summary>
    public static Category? Find(string? code) => code is null ? null : ByCode.GetValueOrDefault(code);

    /// <summary>Pour un capteur seulement, l'icône suit sa première mesure commune.</summary>
    private static readonly (string Metric, string Icon)[] SensorIcons =
        [("temperature", "bi-thermometer-half"), ("humidity", "bi-droplet"), ("light", "bi-brightness-high"), ("sound", "bi-soundwave")];

    private static readonly string[] PresenceEvents = ["motion", "person"];

    /// <summary>Les mesures communes qui font un capteur : ce qui entoure l'appareil, pas sa batterie ni sa puce.</summary>
    private static readonly string[] Surroundings = ["temperature", "humidity", "pressure", "light", "sound", "gas_level", "gas_resistance"];

    /// <summary>
    /// La catégorie d'un appareil : celle que la carte annonce, sinon celle qu'un administrateur a choisie, sinon devinée
    /// d'après ce qu'il envoie et ce qu'il sait faire. <paramref name="metrics"/> : ses mesures (« temperature.outside »
    /// compte comme « temperature ») ; <paramref name="events"/> : les événements qu'il annonce ; <paramref name="orders"/> :
    /// ses ordres.
    /// </summary>
    public static DeviceKind Of(string? announced, string? chosen, IEnumerable<string> metrics, IEnumerable<string> events,
        IEnumerable<string> orders)
    {
        var measured = metrics.Select(m => m.Split('.', 2)[0]).ToList();
        var category = Find(announced) ?? Find(chosen) ?? Guess(measured, events, orders);
        var icon = category.Code == Sensor
            ? SensorIcons.FirstOrDefault(s => measured.Contains(s.Metric)).Icon ?? category.Icon
            : category.Icon;
        return new(category.Code, icon, category.Color);
    }

    /// <summary>La même, d'après le contrat de la carte s'il y en a un : sa catégorie, et les événements qu'elle annonce.</summary>
    public static DeviceKind Of(DeviceContract? contract, string? chosen, IEnumerable<string> metrics, IEnumerable<string> orders) =>
        Of(contract?.Category, chosen, metrics,
            contract?.Signals.Where(s => s.Kind == SignalKind.Event).Select(s => s.Code) ?? [], orders);

    private static Category Guess(List<string> measured, IEnumerable<string> events, IEnumerable<string> orders)
    {
        var common = measured.Any(Surroundings.Contains);
        var commands = orders.ToHashSet();
        if (!common && events.Any(e => PresenceEvents.Contains(e.Split('.', 2)[0]))) return ByCode[Motion];
        if (commands.Contains("switch")) return ByCode[Light];
        if (commands.Contains("notify")) return ByCode[Display];
        return ByCode[common ? Sensor : Other];
    }
}

/// <summary>Ce que l'écran montre d'un appareil : sa catégorie, son icône et la couleur de sa vignette.</summary>
public sealed record DeviceKind(string Category, string Icon, string Color);
