using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Core.Messages;

namespace Kiwibi.Core.Catalog;

/// <summary>
/// Une sorte d'objet qu'une carte porte derrière elle : les ampoules d'une passerelle Zigbee, par exemple. Ses ordres
/// ne valent que pour un élément de cette sorte ; dans le catalogue de la carte, ils s'appellent « light.on ».
/// </summary>
/// <param name="States">Ce que ses éléments annoncent sans qu'on puisse le régler, dans l'ordre d'affichage. Null : rien.</param>
/// <param name="Category">Pour son icône (<see cref="Categories"/>). Null : aucune, ou un code que Kiwibi ne connaît pas.</param>
public sealed record ElementKind(string Kind, string Name, string? Group, Order[] Orders,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementState[]? States = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null);

/// <summary>
/// Un état décrit par la carte : « Porte : Ouverte », « Pile : 85 % ». Kiwibi l'affiche sans rien savoir du capteur.
/// Sa valeur est dans <see cref="Element.State"/>, sous le même code.
/// </summary>
/// <param name="Alert">Pour un oui ou non : « on » est un problème à montrer, « off » ne se montre pas.</param>
public sealed record ElementState(string Code, string Name, ParameterKind Kind, string? Unit, ParameterChoice[] Choices, bool Alert);

/// <summary>Un objet derrière une carte, tel qu'elle l'annonce dans son message <c>elements</c>.</summary>
/// <param name="Id">Stable : c'est lui que Kiwibi renvoie. Le nom peut changer, et deux éléments peuvent porter le même.</param>
/// <param name="Name">Vide si l'élément n'a pas de nom : voir <see cref="Elements.Label"/>.</param>
/// <param name="Reachable">Null : la carte ne le sait pas encore.</param>
/// <param name="State">Les réglages en vigueur, par code d'ordre, et les états décrits par la sorte. Null : pas encore connus.</param>
/// <param name="Orders">Les ordres qu'il comprend, parmi ceux de sa sorte. Null : tous.</param>
public sealed record Element(
    string Id, string Kind, string Name, bool? Reachable = null, Dictionary<string, string>? State = null, string[]? Orders = null);

/// <summary>Les règles des éléments. Tout ce qui vient de la carte est vérifié ici.</summary>
public static class Elements
{
    public const int MaxElements = 64;
    public const int MaxKinds = 8;
    public const int MaxKindOrders = 16;
    public const int MaxKindStates = MaxStateValues;
    /// <summary>« door.contact » : la place qu'une règle a pour le garder. Plus long, un état ne se surveille pas.</summary>
    public const int MaxLastingLength = 40;
    private const int MaxIdLength = 40;
    private const int MaxNameLength = 60;
    private const int MaxStateValues = 16;
    private const int MaxStateLength = 100;

    /// <summary>Comme un code, mais il peut commencer par un chiffre : l'adresse d'une ampoule Zigbee convient telle quelle.</summary>
    public static bool IsId(string? value) =>
        value is { Length: >= 1 and <= MaxIdLength } && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    /// <summary>Dans les données d'un ordre d'élément, et dans le journal : l'identifiant de l'élément visé.</summary>
    public const string DataKey = "element";

    /// <summary>
    /// À la place d'un identifiant, dans une commande préparée d'avance : tous les éléments de cette sorte, ceux du moment
    /// du départ. Jamais envoyé à une carte ; aucun élément ne peut s'appeler ainsi (<see cref="IsId"/>).
    /// </summary>
    public const string All = "*";

    /// <summary>« Toutes les ampoules », ou « Volets : l'ensemble » pour une sorte que Kiwibi ne connaît pas.</summary>
    public static Text AllOf(string kind, string? group) => kind == "light" ? T("Toutes les ampoules")
        : string.IsNullOrEmpty(group) ? T("Tous les éléments") : T($"{group} : l'ensemble");

    /// <summary>« light.on » : l'ordre « on » d'un élément de la sorte « light ».</summary>
    public static string OrderCode(string kind, string code) => $"{kind}.{code}";

    /// <summary>La sorte et l'ordre, si ce code vise un élément.</summary>
    public static (string Kind, string Code)? Split(string? type) =>
        type?.Split('.') is [var kind, var code] ? (kind, code) : null;

    /// <summary>
    /// Ce qui se surveille dans la durée : ce qui n'a que quelques valeurs. Les états décrits (« Porte : Ouverte »), et les
    /// ordres d'un seul réglage, dont l'élément annonce la valeur sous le même code (« Allumée »).
    /// </summary>
    public static IEnumerable<ElementState> Lasting(ElementKind kind) => (kind.States ?? [])
        .Concat(kind.Orders.Where(o => o.Parameters.Length == 1 && o.Parameters[0].ChoicesFrom is null)
            .Select(o => new ElementState(o.Code, o.Name, o.Parameters[0].Kind, null, o.Parameters[0].Choices, false)))
        .Where(s => s.Kind is ParameterKind.Choice or ParameterKind.Switch && OrderCode(kind.Kind, s.Code).Length <= MaxLastingLength).DistinctBy(s => s.Code);

    /// <summary>Ce que « door.contact » désigne parmi ces sortes, si cela se surveille dans la durée.</summary>
    public static ElementState? FindLasting(IEnumerable<ElementKind> kinds, string? signal) => Split(signal) is var (kind, code)
        ? kinds.Where(k => k.Kind == kind).SelectMany(Lasting).FirstOrDefault(s => s.Code == code) : null;

    /// <summary>Une valeur que cet état peut prendre.</summary>
    public static bool Takes(ElementState state, string? value) =>
        state.Kind == ParameterKind.Switch ? value is "on" or "off" : state.Choices.Any(c => c.Code == value);

    /// <summary>Cet élément est-il dans cet état ? Null : on ne le sait plus (injoignable, ou carte qui vient de redémarrer).</summary>
    public static bool? IsIn(Element element, string code, string value) =>
        element.Reachable == false || element.State?.GetValueOrDefault(code) is not { } current ? null : current == value;

    /// <summary>
    /// Ce qui a un sens sans personne devant l'écran : pas renommer un élément, ni le retirer de sa carte. Vrai pour un ordre
    /// de la carte elle-même.
    /// </summary>
    public static bool CanPlan(string type) => Split(type) is not (_, "name" or "remove");

    /// <summary>Un ordre que cet élément comprend.</summary>
    public static bool Allows(Element element, string code) => element.Orders is null || element.Orders.Contains(code);

    /// <summary>Ce qu'on montre d'un élément sans nom : sa sorte et la fin de son identifiant.</summary>
    public static string Label(Element element, string kindName) =>
        element.Name.Length > 0 ? element.Name : $"{kindName} {element.Id[^Math.Min(4, element.Id.Length)..]}";

    /// <summary>
    /// La liste complète des éléments. Une liste mal formée est refusée en entier : une liste où il en manque un
    /// voudrait dire qu'il a été retiré. Un réglage illisible est seulement laissé de côté. Vide : aucun élément.
    /// </summary>
    public static Parsed<Element[]> Read(ReadOnlyMemory<byte> payload)
    {
        if (payload.IsEmpty) return new([], null);
        if (payload.Length > DeviceMessages.MaxPayloadBytes) return new(null, "liste trop longue");
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return new(null, "une liste JSON est attendue");
            var elements = new List<Element>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (elements.Count == MaxElements) return new(null, $"{MaxElements} éléments au plus");
                if (item.ValueKind != JsonValueKind.Object) return new(null, "un élément est un objet JSON");
                if (Text(item, "id") is not { } id || !IsId(id)) return new(null, "identifiant d'élément invalide");
                if (Text(item, "kind") is not { } kind || !DeviceMessages.IsName(kind)) return new(null, $"« {id} » : sorte invalide");
                elements.Add(new Element(id, kind, Name(Text(item, "name")),
                    item.TryGetProperty("reachable", out var r) && r.ValueKind is JsonValueKind.True or JsonValueKind.False ? r.GetBoolean() : null,
                    item.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.Object ? State(s) : null,
                    item.TryGetProperty("orders", out var o) && o.ValueKind == JsonValueKind.Array ? Codes(o) : null));
            }
            return elements.DistinctBy(e => e.Id).Count() == elements.Count
                ? new([.. elements], null) : new(null, "deux éléments ont le même identifiant");
        }
        // InvalidOperationException : un texte contient une séquence Unicode impossible.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return new(null, "JSON illisible");
        }
    }

    /// <summary>Le même contenu : la carte republie sa liste à chaque connexion.</summary>
    public static bool Same(IReadOnlyList<Element> a, IReadOnlyList<Element> b) =>
        JsonSerializer.Serialize(a, DeviceMessages.Json) == JsonSerializer.Serialize(b, DeviceMessages.Json);

    private static Dictionary<string, string> State(JsonElement state) => state.EnumerateObject()
        .Where(p => DeviceMessages.IsName(p.Name) && p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length <= MaxStateLength)
        .DistinctBy(p => p.Name).Take(MaxStateValues).ToDictionary(p => p.Name, p => Clean(p.Value.GetString()!));

    private static string[] Codes(JsonElement list) => [.. list.EnumerateArray()
        .Where(c => c.ValueKind == JsonValueKind.String && DeviceMessages.IsName(c.GetString()!))
        .Select(c => c.GetString()!).Distinct().Take(MaxKindOrders)];

    /// <summary>Une ligne, sans caractère de commande ; trop long, il est coupé. La carte, elle, coupe à 40 octets.</summary>
    private static string Name(string? text)
    {
        var name = Clean(text ?? "").Trim();
        return name.Length > MaxNameLength ? name[..MaxNameLength] : name;
    }

    // PostgreSQL refuse le caractère nul dans un texte.
    private static string Clean(string text) => new([.. text.Where(c => !char.IsControl(c))]);

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
