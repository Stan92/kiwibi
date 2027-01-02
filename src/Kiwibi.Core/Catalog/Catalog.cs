using Kiwibi.Core.Messages;

namespace Kiwibi.Core.Catalog;

/// <summary>Ce qu'un appareil envoie. Une nouvelle sorte demande du code ; un nouveau signal, non.</summary>
public enum SignalKind
{
    /// <summary>Un nombre relevé régulièrement : une température, un niveau de gaz.</summary>
    Measure,
    /// <summary>Quelque chose qui arrive : un mouvement, une alarme.</summary>
    Event,
}

/// <summary>
/// Une grandeur ou un événement, quel que soit le capteur : un BME680 et un autre thermomètre envoient tous deux
/// « temperature ». L'unité fait partie du contrat, elle n'est pas dans les messages.
/// </summary>
/// <param name="Min">La plus petite valeur possible ; en dessous, le capteur se trompe. Null : pas de limite.</param>
/// <param name="Alert">Pour un événement : il mérite d'être montré comme un problème.</param>
public sealed record Signal(
    string Code, SignalKind Kind, string Name, string? Unit, int Decimals, double? Min, double? Max, bool Alert)
{
    public bool Accepts(double value) => !(value < Min) && !(value > Max);

    /// <summary>Erreur non nulle si cette définition n'a pas de sens.</summary>
    public Text? Check()
    {
        if (!DeviceMessages.IsName(Code)) return Definitions.BadCode;
        if (Kind == SignalKind.Event) return Unit is null && Min is null && Max is null ? null : T("Un événement n'a ni unité ni limites.");
        if (Unit?.Length > 12) return T("L'unité dépasse 12 caractères.");
        if (Decimals is < 0 or > 6) return T("Donnez de 0 à 6 décimales.");
        if (Min is { } min && !double.IsFinite(min) || Max is { } max && !double.IsFinite(max)) return T("Limite impossible.");
        return Min >= Max ? T("Le minimum doit être plus petit que le maximum.") : null;
    }
}

public enum ParameterKind
{
    Text, Number, Choice,
    /// <summary>« on » ou « off ».</summary>
    Switch,
    /// <summary>« 07:30 », à l'heure de l'appareil.</summary>
    Time,
    /// <summary>« 12345 » : du lundi (1) au vendredi (5). Vide : aucun jour.</summary>
    Days,
    /// <summary>Des traits : voir <see cref="Catalog.Drawing"/>.</summary>
    Drawing,
    /// <summary>Des stations de radio : voir <see cref="Catalog.Stations"/>.</summary>
    Stations,
    /// <summary>« ff8800 » : six chiffres hexadécimaux en minuscules, sans « # ».</summary>
    Color,
}

public sealed record ParameterChoice(string Code, string Name);

/// <summary>Une donnée à fournir avec un ordre. <c>Max</c> est une valeur pour un nombre, une longueur pour un texte.</summary>
/// <param name="ChoicesFrom">
/// Pour un texte : le réglage où la carte annonce les valeurs possibles, une par ligne. La page propose alors une liste.
/// </param>
public sealed record OrderParameter(
    string Code, string Name, ParameterKind Kind, bool Required, double? Min, double? Max, ParameterChoice[] Choices,
    string? Unit = null, string? ChoicesFrom = null)
{
    public const int MaxTextLength = 500;

    internal Text? Check()
    {
        if (!DeviceMessages.IsName(Code)) return Definitions.BadCode;
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60) return T("Donnez un nom à chaque paramètre.");
        if (Min >= Max) return T($"« {Name} » : le minimum doit être plus petit que le maximum.");
        if (Kind == ParameterKind.Text && Max is <= 0 or > MaxTextLength)
            return T($"« {Name} » : un texte a de 1 à {MaxTextLength} caractères.");
        if (Kind != ParameterKind.Choice) return null;
        return Choices.Length is < 1 or > 20 || Choices.Any(c => !IsChoice(c.Code) || string.IsNullOrWhiteSpace(c.Name))
               || Choices.DistinctBy(c => c.Code).Count() != Choices.Length
            ? T($"« {Name} » : donnez de 1 à 20 choix différents, chacun avec un code et un nom.") : null;
    }

    /// <summary>Plus souple qu'un nom : « 300 » secondes est un choix.</summary>
    private static bool IsChoice(string value) => value.Length > 0 && DeviceMessages.IsName($"c{value}");

    /// <summary>La valeur nettoyée, vide si elle manque, ou la raison du refus.</summary>
    internal (string Value, Text? Error) Read(string? given)
    {
        var value = given?.Trim().Replace("\0", "") ?? "";
        if (value.Length == 0) return (value, Required ? T($"Remplissez « {Name} ».") : null);
        return Kind switch
        {
            ParameterKind.Text when value.Length > (Max ?? MaxTextLength) => ("", T($"« {Name} » dépasse {Max ?? MaxTextLength} caractères.")),
            ParameterKind.Number => ReadNumber(value),
            ParameterKind.Choice when Choices.All(c => c.Code != value) => ("", T($"« {Name} » : choix inconnu.")),
            ParameterKind.Switch when value is not ("on" or "off") => ("", T($"« {Name} » vaut « on » ou « off ».")),
            ParameterKind.Time when !TimeOnly.TryParseExact(value, "HH:mm", out _) => ("", T($"« {Name} » s'écrit « 07:30 ».")),
            ParameterKind.Days when value.Any(c => c is < '1' or > '7') || value.Distinct().Count() != value.Length =>
                ("", T($"« {Name} » : jours inconnus.")),
            ParameterKind.Drawing when !Drawing.IsValid(value) =>
                ("", T($"« {Name} » est illisible, ou dépasse {Drawing.MaxStrokes} traits ou {Drawing.MaxPoints} points.")),
            ParameterKind.Color when value.Length != 6 || !value.All(char.IsAsciiHexDigitLower) =>
                ("", T($"« {Name} » s'écrit « ff8800 ».")),
            ParameterKind.Stations when !Stations.IsValid(value) =>
                ("", T($"« {Name} » est illisible ou trop longue : {Stations.Max} stations au plus.")),
            _ => (value, null),
        };
    }

    private (string, Text?) ReadNumber(string value)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (!double.TryParse(value, System.Globalization.NumberStyles.Float, invariant, out var number) || !double.IsFinite(number))
            return ("", T($"« {Name} » doit être un nombre."));
        return number < Min || number > Max ? ("", T($"« {Name} » est hors limites.")) : (number.ToString(invariant), null);
    }
}

/// <summary>Un ordre que Kiwibi sait envoyer. Son code est aussi celui de la capacité annoncée par la carte.</summary>
/// <param name="LifetimeSeconds">Une alerte peut attendre ; une lampe ne doit pas s'allumer une heure après.</param>
/// <param name="CanResend">
/// Un ordre resté sans réponse peut-il être renvoyé quand la carte revient ? Pas « reboot » : si seule la réponse
/// s'est perdue, la carte redémarrerait une seconde fois.
/// </param>
/// <param name="Warning">À confirmer avant l'envoi : ce qui va se passer. Null si l'ordre est sans conséquence.</param>
/// <param name="Group">« Radio » : les ordres d'un même groupe sont montrés ensemble. Null : rangé avec les autres.</param>
/// <remarks>
/// Un réglage est un ordre dont la carte annonce la valeur dans son état : « brightness » s'il n'a qu'un paramètre,
/// « alarm_time » (ordre, puis paramètre) s'il en a plusieurs.
/// </remarks>
/// <param name="Internal">Envoyé par Kiwibi lui-même, au cours d'un autre geste : jamais proposé parmi les commandes.</param>
public sealed record Order(
    string Code, string Name, int LifetimeSeconds, bool CanResend, OrderParameter[] Parameters, string? Warning = null,
    string? Group = null, bool Internal = false)
{
    /// <summary>L'ordre que Kiwibi envoie de lui-même avant de couper une carte : elle oublie son code de connexion.</summary>
    public const string Unlink = "unlink";

    /// <summary>Après lui, il faut rebrancher la carte à la main.</summary>
    public const string Shutdown = "shutdown";

    public const string Reboot = "reboot";

    /// <summary>Seulement de la main d'une personne : ni automatisme, ni durée, ni ambiance.</summary>
    public bool Manual { get; init; }

    /// <summary>L'assistant ne la propose pas.</summary>
    public bool Unassisted { get; init; }

    public TimeSpan Lifetime => TimeSpan.FromSeconds(LifetimeSeconds);

    /// <summary>Le nom d'un de ses paramètres dans l'état annoncé par la carte.</summary>
    public string StateKey(OrderParameter parameter) => Parameters.Length == 1 ? Code : $"{Code}_{parameter.Code}";

    /// <summary>Les valeurs en vigueur, d'après l'état annoncé par la carte. Vide : ce n'est pas un réglage.</summary>
    public Dictionary<string, string> Current(IReadOnlyDictionary<string, string> state) =>
        Parameters.Where(p => state.ContainsKey(StateKey(p))).ToDictionary(p => p.Code, p => state[StateKey(p)]);

    /// <summary>Le même ordre, avec les choix que la carte annonce elle-même : ses stations de radio, par exemple.</summary>
    public Order WithChoices(IReadOnlyDictionary<string, string> state) => this with
    {
        Parameters = [.. Parameters.Select(p => p.ChoicesFrom is { } from && state.GetValueOrDefault(from) is { Length: > 0 } list
            ? p with
            {
                Kind = ParameterKind.Choice,
                // Une par ligne ; ce qui suit une tabulation n'est pas son nom.
                Choices = [.. list.Split('\n').Select(line => line.Split('\t', 2)[0].Trim()).Where(n => n.Length > 0).Distinct().Select(n => new ParameterChoice(n, n))],
            } : p)],
    };

    public Text? Check()
    {
        if (!DeviceMessages.IsName(Code)) return Definitions.BadCode;
        if (LifetimeSeconds is < 5 or > 86_400) return T("La durée de validité va de 5 secondes à 24 heures.");
        if (Warning?.Length > 200) return T("L'avertissement dépasse 200 caractères.");
        if (Group?.Length > 40) return T("Le nom du groupe dépasse 40 caractères.");
        if (Parameters.Length > 10) return T("Un ordre a 10 paramètres au plus.");
        if (Parameters.DistinctBy(p => p.Code).Count() != Parameters.Length) return T("Deux paramètres ont le même code.");
        return Parameters.Select(p => p.Check()).FirstOrDefault(e => e is not null);
    }

    /// <summary>Vérifie les données d'un ordre et ne garde que celles qui sont prévues.</summary>
    public (Dictionary<string, string> Data, Text? Error) Read(IReadOnlyDictionary<string, string>? given)
    {
        var data = new Dictionary<string, string>();
        foreach (var parameter in Parameters)
        {
            var (value, error) = parameter.Read(given?.GetValueOrDefault(parameter.Code));
            if (error is not null) return ([], error);
            if (value.Length > 0) data[parameter.Code] = value;
        }
        return (data, null);
    }
}

public static class Definitions
{
    internal static readonly Text BadCode =
        T("Le code est en minuscules sans accent, chiffres et « _ », commence par une lettre, et fait 40 caractères au plus.");
}

/// <summary>Tout ce que Kiwibi sait recevoir et envoyer, à un moment donné.</summary>
/// <param name="Language">La langue de ses noms : celle dans laquelle il montre aussi les textes des cartes (<see cref="For"/>).</param>
public sealed record Catalog(IReadOnlyList<Signal> Signals, IReadOnlyList<Order> Orders, string Language = Languages.Language.French)
{
    private readonly Dictionary<string, Signal> _signals = Signals.ToDictionary(s => s.Code);
    private readonly Dictionary<string, Order> _orders = Orders.ToDictionary(o => o.Code);

    /// <summary>« temperature.outside » est une « temperature » : ce qui suit le point distingue deux capteurs d'une même carte.</summary>
    public Signal? Find(string name, SignalKind kind) =>
        _signals.GetValueOrDefault(name.Split('.', 2)[0]) is { } signal && signal.Kind == kind ? signal : null;

    public Order? FindOrder(string? code) => code is null ? null : _orders.GetValueOrDefault(code);

    /// <summary>
    /// Ce catalogue, vu d'une carte qui s'est décrite. Ses ordres sont les siens ; elle ne peut pas redéfinir un ordre
    /// que Kiwibi envoie de lui-même. Une mesure ou un événement du vocabulaire commun garde son sens partout :
    /// la carte n'ajoute que ceux qui n'y sont pas. Les ordres de ses éléments s'y ajoutent sous le nom « light.on ».
    /// Ses textes sont pris dans la langue de ce catalogue, si elle les a traduits.
    /// </summary>
    public Catalog For(DeviceContract? contract)
    {
        if (contract is null) return this;
        contract = contract.In(Language);
        var own = contract.Orders.Where(o => _orders.GetValueOrDefault(o.Code) is not { Internal: true }).ToList();
        own.AddRange((contract.Kinds ?? []).SelectMany(k => k.Orders.Select(o =>
            o with { Code = Elements.OrderCode(k.Kind, o.Code), Group = k.Group ?? k.Name })));
        return new(
            [.. Signals, .. contract.Signals.Where(s => !_signals.ContainsKey(s.Code))],
            [.. own, .. Orders.Where(o => own.All(c => c.Code != o.Code))], Language);
    }
}
