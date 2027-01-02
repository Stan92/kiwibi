using System.Collections;
using System.Globalization;
using System.Text.Json;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Walls;
using static Kiwibi.Core.Languages.Text;

namespace Kiwibi.Core.History;

/// <summary>Ce qui a changé. L'ordre est gardé en base : ajouter à la fin.</summary>
public enum ChangeSubject { Account, Place, Device, Member, Rule, Scenario, Schedule, Webhook, Wall, AiKey, Assistance, Room, Scene, Pass, Sensor, DataKey, OwnAi }

/// <summary>Ce qui lui est arrivé. L'ordre est gardé en base : ajouter à la fin.</summary>
public enum ChangeAction { Created, Updated, Trashed, Restored, Deleted }

/// <summary>Comment une valeur est gardée, puis dite.</summary>
public enum FieldKind
{
    /// <summary>Un texte écrit par une personne : un nom.</summary>
    Text,
    Number,
    /// <summary>Oui ou non.</summary>
    Flag,
    Minutes,
    /// <summary>« 22:00 », ou deux heures : « 22:00 – 07:00 ».</summary>
    Time,
    /// <summary>Latitude et longitude.</summary>
    Position,
    /// <summary>Une liste : seul son nombre d'éléments est gardé.</summary>
    Count,
    /// <summary>Un code parmi quelques-uns, dit par <see cref="HistoryField.Choices"/>.</summary>
    Choice,
    /// <summary>Un lieu, un appareil ou une pièce : son nom au moment du changement, qu'il soit renommé ou supprimé ensuite.</summary>
    Place,
    Device,
    Room,
    /// <summary>Un code du catalogue (mesure, ordre) ou une catégorie : dit dans la langue de qui lit.</summary>
    Signal,
    Order,
    Category,
    /// <summary>Les caméras que des widgets d'écran mural montrent en direct : leurs noms.</summary>
    LiveCameras,
    /// <summary>
    /// Jamais gardé (une clé, un jeton, une adresse qui peut en contenir, un horaire détaillé) : on dit seulement qu'il a
    /// été ajouté, retiré ou modifié.
    /// </summary>
    Hidden,
}

/// <summary>Un champ suivi : ses propriétés dans l'entité, son nom à l'écran, et comment dire sa valeur.</summary>
public sealed record HistoryField(string Code, Text Label, FieldKind Kind, string[] Properties, IReadOnlyDictionary<string, Text>? Choices = null)
{
    public HistoryField(string code, Text label, FieldKind kind, string property, IReadOnlyDictionary<string, Text>? choices = null)
        : this(code, label, kind, [property], choices) { }

    /// <summary>Une option que peu d'appareils ont : éteinte, il n'y a rien à dire quand il est créé ou supprimé.</summary>
    public bool OffByDefault { get; init; }
}

/// <summary>Un champ modifié : ses valeurs gardées, déjà réduites (voir <see cref="FieldKind"/>). Null : pas de valeur.</summary>
public sealed record FieldChange(string Field, string? Before, string? After);

/// <summary>
/// Les règles de l'historique des réglages : ce qui est noté de chaque sujet, ce qui ne l'est jamais, et comment le dire
/// à qui le lit, dans sa langue.
/// </summary>
public static class SettingHistory
{
    /// <summary>Ce que garde un champ caché : seulement qu'il a une valeur.</summary>
    public const string Present = "•";

    private static readonly Dictionary<string, Text> Kinds = new()
    {
        ["Offline"] = T("Hors ligne"),
        ["Measure"] = T("Mesure"),
        ["Event"] = T("Événement"),
        ["Online"] = T("Retour en ligne"),
        ["State"] = T("État qui dure"),
        ["Change"] = T("Mesure qui change vite"),
        ["Mode"] = T("Mode de la maison"),
        ["Battery"] = T("Batterie bientôt vide"),
    };

    private static readonly Dictionary<string, Text> Comparisons = new()
    {
        ["Above"] = T("au-dessus du seuil"),
        ["Below"] = T("au-dessous du seuil"),
    };

    private static readonly Dictionary<string, Text> Roles = new()
    {
        ["SuperAdministrator"] = T("Super administrateur"),
        ["Administrator"] = T("Administrateur"),
        ["User"] = T("Utilisateur"),
    };

    /// <summary>Le nom d'un rôle de membre, dans la langue de la personne.</summary>
    public static Text RoleName(string role) => Roles.TryGetValue(role, out var name) ? name : Text.Of(role);

    private static readonly Dictionary<string, Text> States = new()
    {
        ["Active"] = T("Actif"),
        ["Paused"] = T("En pause"),
    };

    private static readonly HistoryField Name = new("name", T("Nom"), FieldKind.Text, "Name");
    private static readonly HistoryField Position = new("position", T("Position"), FieldKind.Position, ["Latitude", "Longitude"]);
    private static readonly HistoryField Enabled = new("enabled", T("Activée"), FieldKind.Flag, "Enabled");
    private static readonly HistoryField Threshold = new("threshold", T("Seuil"), FieldKind.Number, "Threshold");
    private static readonly HistoryField Minutes = new("minutes", T("Durée"), FieldKind.Minutes, "Minutes");
    private static readonly HistoryField Signal = new("signal", T("Mesure, événement ou état"), FieldKind.Signal, "Signal");
    // Un code de la carte : son nom n'est pas connu ici.
    private static readonly HistoryField State = new("state", T("État surveillé"), FieldKind.Hidden, "State");
    private static readonly HistoryField Element = new("element", T("Élément surveillé"), FieldKind.Hidden, "Element");
    private static readonly HistoryField Comparison = new("comparison", T("Sens"), FieldKind.Choice, "Comparison", Comparisons);
    private static readonly HistoryField Kind = new("kind", T("Surveille"), FieldKind.Choice, "Kind", Kinds);
    private static readonly HistoryField Target = new("device", T("Appareil"), FieldKind.Device, "DeviceId");
    private static readonly HistoryField Modes = new("modes", T("Seulement dans certains modes"), FieldKind.Count, "Modes");
    private static readonly HistoryField Places = new("places", T("Lieux"), FieldKind.Count, "PlaceIds");
    private static readonly HistoryField Devices = new("devices", T("Appareils"), FieldKind.Count, "DeviceIds");

    /// <summary>Les champs suivis de chaque sujet. Un sujet sans champ ne note que sa création et sa suppression.</summary>
    public static readonly IReadOnlyDictionary<ChangeSubject, HistoryField[]> Fields = new Dictionary<ChangeSubject, HistoryField[]>
    {
        [ChangeSubject.Account] =
        [
            Name,
            new("apps", T("Applications d'IA permises"), FieldKind.Flag, "AppsAllowed"),
            new("auto-send", T("Envoi automatique permis"), FieldKind.Flag, "AutoSendAllowed"),
        ],
        [ChangeSubject.Place] =
        [
            Name, Position, new("pause", T("Pause des automatismes"), FieldKind.Hidden, "PausedUntil"),
            // Ses réglages seulement : dans quel mode est la maison ne se lit pas ici.
            new("mode-enabled", T("Modes de la maison"), FieldKind.Flag, "Enabled") { OffByDefault = true },
            new("mode-night", T("Heures du mode « Nuit »"), FieldKind.Hidden, ["NightFrom", "NightTo"]),
            new("mode-scenes", T("Ambiances des modes"), FieldKind.Hidden, "Scenes"),
            new("mode-assistant", T("Mode montré à l'assistant"), FieldKind.Flag, "ForAssistant") { OffByDefault = true },
        ],
        [ChangeSubject.Device] =
        [
            Name,
            new("place", T("Lieu"), FieldKind.Place, "PlaceId"),
            new("room", T("Pièce"), FieldKind.Room, "RoomId"),
            new("category", T("Catégorie"), FieldKind.Category, "Category"),
            Position,
            new("assistant", T("Utilisable par l'assistant"), FieldKind.Flag, "ForAssistant"),
            new("key", T("Clé de la carte"), FieldKind.Hidden, "ProtectedSecret"),
            new("closed", T("Données fermées à l'IA"), FieldKind.Count, "Closed"),
            new("about-accepted", T("Descriptions montrées à l'assistant"), FieldKind.Hidden, "AboutAccepted"),
            new("abouts", T("Descriptions écrites dans Kiwibi"), FieldKind.Count, "Abouts"),
            new("live", T("Direct allumé"), FieldKind.Flag, "LiveAllowed") { OffByDefault = true },
            new("surveillance", T("Surveillance"), FieldKind.Hidden, "Surveillance"),
            // Une machine Modbus : voir Machine.Sheet.
            new("machine-controls", T("Commandes de la machine permises"), FieldKind.Flag, "Sheet") { OffByDefault = true },
            new("machine-sheet", T("Description de la machine"), FieldKind.Hidden, "Sheet"),
        ],
        [ChangeSubject.Member] =
        [
            new("role", T("Rôle"), FieldKind.Choice, "Role", Roles),
            new("place", T("Lieu permis"), FieldKind.Place, "PlaceId"),
        ],
        [ChangeSubject.Rule] =
        [
            Name, new("place", T("Lieu"), FieldKind.Place, "PlaceId"), new("room", T("Pièce"), FieldKind.Room, "RoomId"), Target, Kind, Signal, State, Element, Comparison, Threshold, Minutes,
            new("urgent", T("Urgente"), FieldKind.Flag, "Urgent"), Modes,
            new("silence", T("Heures et signes surveillés"), FieldKind.Hidden, "Silence"), new("away", T("Personne à la maison"), FieldKind.Hidden, "AwayUntil"), Enabled,
        ],
        [ChangeSubject.Scenario] =
        [
            Name, new("place", T("Lieu"), FieldKind.Place, "PlaceId"), Target, Kind, Signal, State, Element, Comparison, Threshold, Minutes,
            Modes,
            new("window", T("Jours et heures"), FieldKind.Hidden, ["Days", "From", "To", "Night"]),
            new("conditions", T("Conditions sur un appareil"), FieldKind.Count, "Conditions"),
            new("steps", T("Étapes"), FieldKind.Count, "Steps"),
            new("return", T("Seuil du retour"), FieldKind.Number, "ReturnThreshold"),
            new("return-step", T("Commande du retour"), FieldKind.Hidden, "ReturnStep"),
            Enabled,
        ],
        [ChangeSubject.Schedule] =
        [
            Target,
            new("order", T("Commande"), FieldKind.Order, "Type"),
            new("values", T("Valeurs"), FieldKind.Hidden, "Data"),
            new("scene", T("Ambiance"), FieldKind.Hidden, "SceneId"),
            new("days", T("Jours"), FieldKind.Hidden, ["Date", "Days"]),
            new("time", T("Heure"), FieldKind.Time, "Time"),
            new("sun", T("Soleil"), FieldKind.Hidden, ["Sun", "SunOffset"]),
            new("skip", T("Fois sautée"), FieldKind.Hidden, "SkipAt"),
            Enabled,
        ],
        [ChangeSubject.Webhook] =
        [
            Name,
            new("url", T("Adresse"), FieldKind.Hidden, "Url"),
            new("kinds", T("Ce qui est envoyé"), FieldKind.Count, "Kinds"),
            Places, Devices,
            new("events", T("Événements"), FieldKind.Count, "EventCodes"),
            new("signals", T("Mesures"), FieldKind.Count, "Signals"),
            new("measure-minutes", T("Intervalle des mesures"), FieldKind.Minutes, "MeasureMinutes"),
            new("secret", T("Secret de signature"), FieldKind.Hidden, "Secret"),
            new("token", T("Jeton"), FieldKind.Hidden, "Token"),
            new("state", T("État"), FieldKind.Choice, "State", States),
        ],
        // L'ordre des lieux et la fin ne changent pas après la création.
        [ChangeSubject.DataKey] = [Name, Places, new("ends", T("Fin"), FieldKind.Hidden, "EndsAt")],
        [ChangeSubject.Wall] =
        [
            Name, Places,
            new("commands", T("Boutons permis"), FieldKind.Flag, "Commands"),
            new("widgets", T("Widgets"), FieldKind.Count, "Widgets"),
            new("live", T("En direct sur l'écran"), FieldKind.LiveCameras, "Widgets"),
            new("night", T("Nuit"), FieldKind.Time, ["NightFrom", "NightTo"]),
        ],
        [ChangeSubject.Room] = [Name],
        [ChangeSubject.Scene] = [Name, new("scene-steps", T("Réglages"), FieldKind.Hidden, "Steps")],
        [ChangeSubject.Pass] =
        [
            Name, new("place", T("Lieu"), FieldKind.Place, "PlaceId"),
            new("things", T("Ce qui est confié"), FieldKind.Count, "Things"),
            new("ends", T("Fin"), FieldKind.Hidden, "EndsAt"),
            new("hours", T("Heures permises"), FieldKind.Time, ["HourFrom", "HourTo"]),
        ],
        [ChangeSubject.Sensor] =
        [
            Name, new("place", T("Lieu"), FieldKind.Place, "PlaceId"),
            new("password", T("Mot de passe"), FieldKind.Hidden, "PasswordHash"),
            new("address-key", T("Adresse avec clé"), FieldKind.Hidden, "KeyHash"),
            new("suspended", T("Suspendu"), FieldKind.Flag, "Suspended"),
            new("rule", T("Sens de ses valeurs"), FieldKind.Hidden, "QualifiedAt"),
            new("silent", T("Silence avant d'être signalé"), FieldKind.Minutes, "SilentMinutes"),
        ],
        [ChangeSubject.AiKey] = [],
        [ChangeSubject.OwnAi] =
        [
            new("address", T("Adresse"), FieldKind.Text, "Url"),
            new("model", T("Modèle"), FieldKind.Text, "Model"),
            new("key", T("Clé"), FieldKind.Hidden, "Key"),
        ],
        [ChangeSubject.Assistance] =
        [
            new("photos", T("Photos visibles"), FieldKind.Flag, "Photos"),
            new("changes", T("Modifications permises"), FieldKind.Flag, "Changes"),
            new("ends", T("Fin"), FieldKind.Hidden, "EndsAt"),
        ],
    };

    /// <summary>
    /// Les champs suivis qui diffèrent entre deux états d'une même entité, valeurs réduites et secrets cachés. Une
    /// propriété absente vaut null : à la création, tout ce qui a une valeur ; à la suppression, rien n'est gardé.
    /// <paramref name="name"/> donne le nom d'un lieu ou d'un appareil d'après son identifiant.
    /// </summary>
    public static FieldChange[] Compare(
        ChangeSubject subject, IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after,
        Func<FieldKind, string, string?>? name = null) =>
        [.. Fields[subject]
            .Select(f => (Field: f, Before: Raw(f, before, name), After: Raw(f, after, name)))
            .Where(c => c.Before != c.After)
            .Select(c => new FieldChange(c.Field.Code, Kept(c.Field, c.Before), Kept(c.Field, c.After)))];

    /// <summary>Le nom d'un sujet, pour le titre d'une ligne.</summary>
    public static Text Of(ChangeSubject subject) => subject switch
    {
        ChangeSubject.Account => T("Compte"),
        ChangeSubject.Place => T("Lieu"),
        ChangeSubject.Device => T("Appareil"),
        ChangeSubject.Member => T("Membre"),
        ChangeSubject.Rule => T("Règle d'alerte"),
        ChangeSubject.Scenario => T("Scénario"),
        ChangeSubject.Schedule => T("Programmation"),
        ChangeSubject.Room => T("Pièce"),
        ChangeSubject.Scene => T("Ambiance"),
        ChangeSubject.Webhook => T("Webhook"),
        ChangeSubject.DataKey => T("Accès en lecture"),
        ChangeSubject.Wall => T("Écran mural"),
        ChangeSubject.Pass => T("Accès de passage"),
        ChangeSubject.Sensor => T("Capteur à qualifier"),
        ChangeSubject.AiKey => T("Clé d'IA"),
        ChangeSubject.OwnAi => T("IA du compte"),
        ChangeSubject.Assistance => T("Accès d'assistance"),
        _ => throw new ArgumentOutOfRangeException(nameof(subject)),
    };

    public static Text Of(ChangeAction action) => action switch
    {
        ChangeAction.Created => T("Création"),
        ChangeAction.Updated => T("Modification"),
        ChangeAction.Trashed => T("Mise à la corbeille"),
        ChangeAction.Restored => T("Restauration"),
        ChangeAction.Deleted => T("Suppression"),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>
    /// « Seuil : 30 → 35 », « Clé de la carte : retrait ». <paramref name="name"/> dit un code du catalogue ou une
    /// catégorie dans la langue de qui lit ; sans lui, ou s'il ne le connaît pas, le code est montré tel quel.
    /// </summary>
    public static Text Describe(ChangeSubject subject, FieldChange change, Func<FieldKind, string, Text?>? name = null)
    {
        var field = Fields[subject].FirstOrDefault(f => f.Code == change.Field);
        if (field is null) return Ready(change.Field);
        if (field.Kind == FieldKind.Hidden)
            return (change.Before, change.After) switch
            {
                (null, _) => T($"{field.Label} : ajout"),
                (_, null) => T($"{field.Label} : retrait"),
                _ => T($"{field.Label} : changement"),
            };
        var before = Say(field, change.Before, name);
        var after = Say(field, change.After, name);
        return (before, after) switch
        {
            (null, { } a) => T($"{field.Label} : {a}"),
            ({ } b, null) => T($"{field.Label} : {b} → —"),
            _ => T($"{field.Label} : {before} → {after}"),
        };
    }

    /// <summary>La valeur telle qu'elle se compare : complète, même pour un champ caché (elle n'est jamais gardée).</summary>
    private static string? Raw(HistoryField field, IReadOnlyDictionary<string, object?> values, Func<FieldKind, string, string?>? name)
    {
        var parts = field.Properties.Select(p => Reduce(field, values.GetValueOrDefault(p), name)).ToArray();
        if (parts.All(p => p is null)) return field.OffByDefault ? "false" : null;
        return field.Kind switch
        {
            FieldKind.Position => string.Join(", ", parts.Select(p => p ?? "?")),
            FieldKind.Time => string.Join(" – ", parts.Select(p => p ?? "?")),
            _ => string.Join("|", parts),
        };
    }

    public static IEnumerable<string> LiveCameras(IEnumerable<WallWidget> widgets) =>
        widgets.Where(w => w is { Live: true, DeviceId: not null }).Select(w => w.DeviceId!).Distinct();

    private static string? Kept(HistoryField field, string? raw) => field.Kind == FieldKind.Hidden && raw is not null ? Present : raw;

    private static string? Reduce(HistoryField field, object? value, Func<FieldKind, string, string?>? name) => value switch
    {
        null => null,
        string s when s.Length == 0 => null,
        // Un complément laissé à sa valeur de départ : rien à dire non plus.
        false or 0 when field.Kind == FieldKind.Hidden => null,
        IDictionary { Count: 0 } when field.Kind == FieldKind.Hidden => null,
        _ when field.Kind is FieldKind.Place or FieldKind.Device or FieldKind.Room => name?.Invoke(field.Kind, Convert.ToString(value, CultureInfo.InvariantCulture)!)
            ?? Convert.ToString(value, CultureInfo.InvariantCulture),
        IEnumerable<WallWidget> widgets when field.Kind == FieldKind.LiveCameras =>
            string.Join(", ", LiveCameras(widgets).Select(id => name?.Invoke(FieldKind.Device, id) ?? id)) is { Length: > 0 } names ? names : null,
        // Une liste vide n'est pas une valeur : rien à dire à la création, « 2 → — » quand elle se vide.
        _ when field.Kind == FieldKind.Count => (value is ICollection c ? c.Count : value is IEnumerable e ? e.Cast<object?>().Count() : 1) is var n and > 0
            ? n.ToString(CultureInfo.InvariantCulture) : null,
        MachineSheet sheet when field.Kind == FieldKind.Flag => sheet.Commanded ? "true" : "false",
        // L'accord a son propre champ.
        MachineSheet sheet => JsonSerializer.Serialize(sheet with { Commanded = false }),
        string s => s,
        bool b => b ? "true" : "false",
        byte[] bytes => Convert.ToBase64String(bytes),
        TimeOnly t => t.ToString("HH:mm", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset at => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        Enum e => e.ToString(),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        // Une liste, un dictionnaire, une commande : comparés en entier, sous leur forme JSON.
        _ => JsonSerializer.Serialize(value),
    };

    private static Text? Say(HistoryField field, string? value, Func<FieldKind, string, Text?>? name)
    {
        if (value is null) return null;
        return field.Kind switch
        {
            FieldKind.Flag => value == "true" ? T("oui") : T("non"),
            FieldKind.Number or FieldKind.Count =>
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Text.Of(n) : Ready(value),
            FieldKind.Minutes => int.TryParse(value, CultureInfo.InvariantCulture, out var m) ? T($"{m} min") : Ready(value),
            FieldKind.Choice => field.Choices?.GetValueOrDefault(value) ?? Ready(value),
            FieldKind.Signal or FieldKind.Order or FieldKind.Category => name?.Invoke(field.Kind, value) ?? Ready(value),
            _ => Ready(value),
        };
    }
}
