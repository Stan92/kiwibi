using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Messages;

namespace Kiwibi.Core.Catalog;

/// <summary>
/// Ce qu'une carte annonce d'elle-même : son modèle, et ce qui lui est propre parmi ses mesures, ses événements
/// et ses ordres. Ses codes ne valent que pour elle : deux cartes peuvent choisir le même sans se gêner.
/// </summary>
/// <param name="About">Une phrase d'explication par mesure, événement ou ordre : voir <see cref="KeyOf"/>. Null : aucune.</param>
/// <param name="Confidential">Ce que l'auteur de la carte conseille de ne confier à aucun service d'IA. Null : rien.</param>
/// <param name="Kinds">Les sortes d'éléments qu'elle porte : ses ampoules, par exemple. Null : aucune.</param>
/// <param name="Category">Son rôle principal (<see cref="Categories"/>). Null : aucun, ou un code que Kiwibi ne connaît pas.</param>
/// <param name="Language">La langue de ses textes (« fr », « en »…). Null : le français.</param>
/// <param name="Texts">
/// Ses textes dans d'autres langues que Kiwibi connaît : par langue, une clé par texte (voir <see cref="TextKeys"/>).
/// Ce qui n'y est pas traduit reste dans la langue de la carte. Null : aucune traduction.
/// </param>
public sealed record DeviceContract(string Model, string Name, string? Maker, Signal[] Signals, Order[] Orders,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? About = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Confidential = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementKind[]? Kinds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Language = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, Dictionary<string, string>>? Texts = null)
{

    /// <summary>« alarm: » est l'ordre, « alarm:text » son paramètre. Une mesure ou un événement garde son code, sans deux-points.</summary>
    public static string KeyOf(string order, string parameter = "") => $"{order}:{parameter}";

    /// <summary>L'empreinte de ses descriptions, dans toutes ses langues : elle change avec l'une d'elles. Null s'il n'y en a pas.</summary>
    [JsonIgnore]
    public string? AboutPrint => About is null ? null : Descriptions.Print(new Dictionary<string, string>(About.Concat(
        (Texts ?? []).SelectMany(l => l.Value.Where(t => t.Key.StartsWith(TextKeys.AboutPrefix)).Select(t => KeyValuePair.Create($"{l.Key}|{t.Key}", t.Value))))));

    /// <summary>La langue de ses textes : le français si elle ne le dit pas.</summary>
    [JsonIgnore]
    public string Written => Language ?? Languages.Language.French;

    /// <summary>
    /// Ce contrat avec ses noms dans cette langue, s'il les a ; les autres restent dans celle de la carte.
    /// Ses descriptions ne changent pas ici : voir <see cref="AboutIn"/>.
    /// </summary>
    public DeviceContract In(string? language)
    {
        if (language is null || language == Written || Texts?.GetValueOrDefault(language) is not { Count: > 0 } names) return this;
        Order Translate(Order order, string code) =>
            CatalogNames.Translate(order with { Code = code }, names) with { Code = order.Code };
        return this with
        {
            Name = names.GetValueOrDefault(TextKeys.Name) ?? Name,
            Signals = [.. Signals.Select(s => CatalogNames.Translate(s, names))],
            Orders = [.. Orders.Select(o => Translate(o, o.Code))],
            Kinds = Kinds is null ? null :
            [
                .. Kinds.Select(k => k with
                {
                    Name = names.GetValueOrDefault(TextKeys.OfKind(k.Kind)) ?? k.Name,
                    Group = k.Group is null ? null : names.GetValueOrDefault(CatalogNames.OfGroup(k.Group)) ?? k.Group,
                    Orders = [.. k.Orders.Select(o => Translate(o, Elements.OrderCode(k.Kind, o.Code)))],
                    States = k.States is null ? null :
                    [
                        .. k.States.Select(s => s with
                        {
                            Name = names.GetValueOrDefault(TextKeys.OfState(k.Kind, s.Code)) ?? s.Name,
                            Choices = [.. s.Choices.Select(c => c with { Name = names.GetValueOrDefault(TextKeys.OfStateChoice(k.Kind, s.Code, c.Code)) ?? c.Name })],
                        }),
                    ],
                }),
            ],
        };
    }

    /// <summary>Ses descriptions dans cette langue ; celles qui n'y sont pas traduites restent dans celle de la carte.</summary>
    public Dictionary<string, string> AboutIn(string? language)
    {
        var names = language is null || language == Written ? null : Texts?.GetValueOrDefault(language);
        return (About ?? []).ToDictionary(a => a.Key, a => names?.GetValueOrDefault(TextKeys.OfAbout(a.Key)) ?? a.Value);
    }

    /// <summary>La version du format que ce programme connaît. Une plus récente est lue pour ce qu'on en comprend.</summary>
    public const int Format = 1;
    public const int MaxSignals = 64;
    public const int MaxOrders = 64;
    private const int MaxNameLength = 60;
    private const int DefaultLifetimeSeconds = 30;

    private static readonly JsonSerializerOptions Stored = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Stored);
    public static DeviceContract FromJson(string text) => JsonSerializer.Deserialize<DeviceContract>(text, Stored)!;

    /// <summary>
    /// Ce contrat tel qu'une carte l'envoie, l'inverse de <see cref="Read"/> : une carte de démonstration envoie ainsi
    /// le contrat gardé d'une vraie carte.
    /// </summary>
    public string ToWire()
    {
        JsonObject? Marks(string key, bool withAbout)
        {
            var marks = new JsonObject();
            if (withAbout && About?.GetValueOrDefault(key) is { } about) marks["about"] = about;
            if (Confidential?.Contains(key) == true) marks["confidential"] = true;
            return marks;
        }
        JsonObject Merge(JsonObject target, JsonObject? extra)
        {
            foreach (var (name, value) in extra ?? []) target[name] = value?.DeepClone();
            return target;
        }
        JsonArray ChoicesOf(ParameterChoice[] choices) =>
            new([.. choices.Select(c => (JsonNode)new JsonObject { ["code"] = c.Code, ["name"] = c.Name })]);
        JsonObject OrderOf(Order order, string key) => Merge(new JsonObject
        {
            ["code"] = order.Code, ["name"] = order.Name, ["lifetime"] = order.LifetimeSeconds, ["resend"] = order.CanResend,
            ["warning"] = order.Warning, ["group"] = order.Group, ["manual"] = order.Manual ? true : null, ["unassisted"] = order.Unassisted ? true : null,
            ["parameters"] = new JsonArray([.. order.Parameters.Select(p => (JsonNode)Merge(new JsonObject
            {
                ["code"] = p.Code, ["name"] = p.Name, ["kind"] = p.Kind.ToString().ToLowerInvariant(), ["required"] = p.Required,
                ["min"] = p.Min, ["max"] = p.Max, ["unit"] = p.Unit, ["from"] = p.ChoicesFrom,
                ["choices"] = ChoicesOf(p.Choices),
            }, Marks(KeyOf(key, p.Code), false)))]),
        }, Marks(KeyOf(key), true));
        JsonObject SignalOf(Signal signal) => Merge(signal.Kind == SignalKind.Measure
            ? new JsonObject { ["code"] = signal.Code, ["name"] = signal.Name, ["unit"] = signal.Unit, ["decimals"] = signal.Decimals }
            : new JsonObject { ["code"] = signal.Code, ["name"] = signal.Name, ["alert"] = signal.Alert }, Marks(signal.Code, true));

        var wire = new JsonObject
        {
            ["contract"] = Format, ["model"] = Model, ["name"] = Name, ["maker"] = Maker, ["category"] = Category, ["language"] = Language,
            ["measures"] = new JsonArray([.. Signals.Where(s => s.Kind == SignalKind.Measure).Select(s => (JsonNode)SignalOf(s))]),
            ["events"] = new JsonArray([.. Signals.Where(s => s.Kind == SignalKind.Event).Select(s => (JsonNode)SignalOf(s))]),
            ["orders"] = new JsonArray([.. Orders.Select(o => (JsonNode)OrderOf(o, o.Code))]),
            ["elements"] = new JsonArray([.. (Kinds ?? []).Select(k => (JsonNode)new JsonObject
            {
                ["kind"] = k.Kind, ["name"] = k.Name, ["group"] = k.Group, ["category"] = k.Category,
                ["orders"] = new JsonArray([.. k.Orders.Select(o => (JsonNode)OrderOf(o, Elements.OrderCode(k.Kind, o.Code)))]),
                ["states"] = new JsonArray([.. (k.States ?? []).Select(s => (JsonNode)new JsonObject
                {
                    ["code"] = s.Code, ["name"] = s.Name, ["kind"] = s.Kind.ToString().ToLowerInvariant(), ["unit"] = s.Unit, ["alert"] = s.Alert,
                    ["choices"] = ChoicesOf(s.Choices),
                })]),
            })]),
            ["texts"] = Texts is null ? null : JsonSerializer.SerializeToNode(Texts),
        };
        // Comme une carte : ni champ vide ni accent échappé, sinon un grand contrat dépasse la taille d'un message.
        return Prune(wire).ToJsonString(Compact);
    }

    private static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Retire les champs nuls et les listes vides, à toute profondeur.</summary>
    private static JsonNode Prune(JsonNode node)
    {
        if (node is JsonObject o)
            foreach (var (name, value) in o.ToList())
                if (value is null || value is JsonArray { Count: 0 }) o.Remove(name);
                else Prune(value);
        else if (node is JsonArray a)
            foreach (var item in a) if (item is not null) Prune(item);
        return node;
    }

    /// <summary>Le même contenu : une carte répète son contrat à chaque connexion.</summary>
    public bool Same(DeviceContract? other) => other is not null && ToJson() == other.ToJson();

    /// <summary>
    /// Tout est vérifié : ce texte vient d'un programme inconnu, et sera montré à l'écran. Un contrat incorrect est
    /// refusé en entier, avec la raison ; une sorte de paramètre inconnue devient un simple texte.
    /// </summary>
    public static Parsed<DeviceContract> Read(ReadOnlyMemory<byte> payload)
    {
        if (payload.Length > DeviceMessages.MaxPayloadBytes) return new(null, "contrat trop long");
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new(null, "un objet JSON est attendu");
            if (!root.TryGetProperty("contract", out var format) || !format.TryGetInt32(out var version) || version < 1)
                return new(null, "« contract » absent");
            if (Text(root, "model") is not { } model || !DeviceMessages.IsName(model)) return new(null, $"« model » : {Definitions.BadCode}");
            if (Text(root, "name") is not { Length: > 0 } name) return new(null, "« name » absent");

            var signals = new List<Signal>();
            foreach (var measure in Described(root, "measures"))
                signals.Add(new Signal(Text(measure, "code") ?? "", SignalKind.Measure, Text(measure, "name") ?? "", Text(measure, "unit", 12),
                    measure.TryGetProperty("decimals", out var d) && d.TryGetInt32(out var decimals) ? decimals : 1, null, null, false));
            foreach (var reported in Described(root, "events"))
                signals.Add(new Signal(Text(reported, "code") ?? "", SignalKind.Event, Text(reported, "name") ?? "", null, 0, null, null,
                    reported.TryGetProperty("alert", out var alert) && alert.ValueKind == JsonValueKind.True));
            var orders = Described(root, "orders").Select(ReadOrder).ToList();
            var kinds = Described(root, "elements").Select(k => new ElementKind(Text(k, "kind") ?? "", Text(k, "name") ?? "",
                Text(k, "group", 40), [.. Described(k, "orders").Select(ReadOrder)],
                Described(k, "states").Select(ReadState).ToArray() is { Length: > 0 } states ? states : null,
                Categories.Find(Text(k, "category"))?.Code)).ToList();
            var about = new Dictionary<string, string>();
            var confidential = new List<string>();
            foreach (var signal in Described(root, "measures").Concat(Described(root, "events")))
                Note(signal, Text(signal, "code") ?? "", about, confidential);
            foreach (var order in Described(root, "orders"))
            {
                var code = Text(order, "code") ?? "";
                Note(order, KeyOf(code), about, null);
                foreach (var parameter in Described(order, "parameters"))
                    Note(parameter, KeyOf(code, Text(parameter, "code") ?? ""), null, confidential);
            }
            foreach (var kind in Described(root, "elements"))
                foreach (var order in Described(kind, "orders"))
                {
                    var code = Elements.OrderCode(Text(kind, "kind") ?? "", Text(order, "code") ?? "");
                    Note(order, KeyOf(code), about, null);
                    foreach (var parameter in Described(order, "parameters"))
                        Note(parameter, KeyOf(code, Text(parameter, "code") ?? ""), null, confidential);
                }

            if (signals.Count > MaxSignals) return new(null, $"{MaxSignals} mesures et événements au plus");
            if (orders.Count > MaxOrders) return new(null, $"{MaxOrders} ordres au plus");
            if (signals.DistinctBy(s => s.Code).Count() != signals.Count) return new(null, "deux mesures ou événements ont le même code");
            if (orders.DistinctBy(o => o.Code).Count() != orders.Count) return new(null, "deux ordres ont le même code");
            foreach (var signal in signals)
                if ((signal.Name.Length == 0 ? "nom absent" : signal.Check()?.In(Languages.Language.French)) is { } error) return new(null, $"« {signal.Code} » : {error}");
            foreach (var order in orders)
                if ((order.Name.Length == 0 ? "nom absent" : order.Check()?.In(Languages.Language.French)) is { } error) return new(null, $"« {order.Code} » : {error}");
            if (CheckKinds(kinds) is { } wrong) return new(null, wrong);
            var read = new DeviceContract(model, name, Text(root, "maker"), [.. signals], [.. orders],
                about.Count == 0 ? null : about, confidential.Count == 0 ? null : [.. confidential.Distinct()],
                kinds.Count == 0 ? null : [.. kinds],
                // Une catégorie inconnue n'empêche rien : la carte peut être plus récente que ce serveur.
                Categories.Find(Text(root, "category"))?.Code, LanguageOf(root));
            return new(read with { Texts = TextKeys.Read(root, read) }, null);
        }
        // InvalidOperationException : un texte contient une séquence Unicode impossible.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return new(null, "JSON illisible");
        }
    }

    /// <summary>« fr », « en », « de »… : deux lettres minuscules. Absente ou autre : null, le français.</summary>
    private static string? LanguageOf(JsonElement root) =>
        Text(root, "language") is { Length: 2 } code && code.All(char.IsAsciiLetterLower) ? code : null;

    private static string? CheckKinds(List<ElementKind> kinds)
    {
        if (kinds.Count > Elements.MaxKinds) return $"{Elements.MaxKinds} sortes d'éléments au plus";
        if (kinds.DistinctBy(k => k.Kind).Count() != kinds.Count) return "deux sortes d'éléments ont le même code";
        foreach (var kind in kinds)
        {
            if (!DeviceMessages.IsName(kind.Kind)) return $"« {kind.Kind} » : {Definitions.BadCode}";
            if (kind.Name.Length == 0) return $"« {kind.Kind} » : nom absent";
            if (kind.Orders.Length > Elements.MaxKindOrders) return $"« {kind.Kind} » : {Elements.MaxKindOrders} ordres au plus";
            if (kind.Orders.DistinctBy(o => o.Code).Count() != kind.Orders.Length) return $"« {kind.Kind} » : deux ordres ont le même code";
            foreach (var order in kind.Orders)
                if ((order.Name.Length == 0 ? "nom absent" : order.Check()?.In(Languages.Language.French)) is { } error) return $"« {kind.Kind}.{order.Code} » : {error}";
            if (kind.States is not { } states) continue;
            if (states.Length > Elements.MaxKindStates) return $"« {kind.Kind} » : {Elements.MaxKindStates} états au plus";
            if (states.DistinctBy(s => s.Code).Count() != states.Length) return $"« {kind.Kind} » : deux états ont le même code";
            foreach (var state in states)
                // Les mêmes règles que pour la donnée d'un ordre : code, nom, choix.
                if ((state.Name.Length == 0 ? "nom absent" : new OrderParameter(state.Code, state.Name, state.Kind, false, null, null, state.Choices, state.Unit)
                        .Check()?.In(Languages.Language.French)) is { } error) return $"« {kind.Kind}.{state.Code} » : {error}";
        }
        return null;
    }

    /// <summary>Facultatifs, et sans effet sur la carte : une description qui ne convient pas est laissée de côté.</summary>
    private static void Note(JsonElement element, string key, Dictionary<string, string>? about, List<string>? confidential)
    {
        if (about is not null && element.TryGetProperty("about", out var text) && text.ValueKind == JsonValueKind.String
            && Descriptions.Clean(text.GetString()) is { } clean) about[key] = clean;
        if (element.TryGetProperty("confidential", out var marked) && marked.ValueKind == JsonValueKind.True) confidential?.Add(key);
    }

    private static ParameterChoice[] ReadChoices(JsonElement parent) =>
        [.. Described(parent, "choices").Select(c => new ParameterChoice(Text(c, "code") ?? "", Text(c, "name") ?? ""))];

    /// <summary>Un genre que les états n'ont pas, ou inconnu, s'affiche comme un texte.</summary>
    private static ElementState ReadState(JsonElement state) => new(
        Text(state, "code") ?? "", Text(state, "name") ?? "",
        KindOf(Text(state, "kind")) is var kind and (ParameterKind.Number or ParameterKind.Choice or ParameterKind.Switch) ? kind : ParameterKind.Text,
        Text(state, "unit", 12), ReadChoices(state), state.TryGetProperty("alert", out var alert) && alert.ValueKind == JsonValueKind.True);

    private static Order ReadOrder(JsonElement order)
    {
        var name = Text(order, "name") ?? "";
        var parameters = Described(order, "parameters").Select(p => new OrderParameter(
            Text(p, "code") ?? "", Text(p, "name") ?? name, KindOf(Text(p, "kind")),
            !p.TryGetProperty("required", out var required) || required.ValueKind != JsonValueKind.False,
            Number(p, "min"), Number(p, "max"),
            ReadChoices(p),
            Text(p, "unit", 12), Text(p, "from", 40))).ToArray();
        return new Order(Text(order, "code") ?? "", name,
            order.TryGetProperty("lifetime", out var l) && l.TryGetInt32(out var lifetime) ? lifetime : DefaultLifetimeSeconds,
            order.TryGetProperty("resend", out var resend) && resend.ValueKind == JsonValueKind.True,
            parameters, Text(order, "warning", 200), Text(order, "group", 40)) { Manual = Yes(order, "manual"), Unassisted = Yes(order, "unassisted") };
    }

    /// <summary>Les éléments décrits d'une liste. Un simple code renvoie au vocabulaire commun : rien à décrire.</summary>
    private static IEnumerable<JsonElement> Described(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object) : [];

    private static ParameterKind KindOf(string? word) =>
        Enum.TryParse<ParameterKind>(word, ignoreCase: true, out var kind) && Enum.IsDefined(kind) && !char.IsAsciiDigit(word![0])
            ? kind : ParameterKind.Text;

    private static bool Yes(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static double? Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number : null;

    /// <summary>Un texte d'une ligne, sans caractère de commande. Trop long, il est coupé.</summary>
    private static string? Text(JsonElement parent, string name, int max = MaxNameLength)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var text = new string([.. value.GetString()!.Where(c => !char.IsControl(c))]).Trim();
        return text.Length == 0 ? null : text.Length > max ? text[..max] : text;
    }
}
