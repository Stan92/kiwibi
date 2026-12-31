namespace Kiwibi.Core.Catalog;

/// <summary>
/// Les noms du catalogue dans une autre langue que le français, chacun sous une clé : « signal:temperature »,
/// « order:volume », « parameter:alarm_1:sound », « choice:alarm_1:sound:radio », « warning:reboot », et
/// « group:Radio » (un groupe est commun à plusieurs ordres : il se traduit une fois, d'après son nom français).
/// Un nom sans traduction reste en français.
/// </summary>
public static class CatalogNames
{
    public static string OfSignal(string code) => $"signal:{code}";
    public static string OfOrder(string code) => $"order:{code}";
    public static string OfWarning(string order) => $"warning:{order}";
    public static string OfParameter(string order, string parameter) => $"parameter:{order}:{parameter}";
    public static string OfChoice(string order, string parameter, string choice) => $"choice:{order}:{parameter}:{choice}";
    public static string OfGroup(string group) => $"group:{group}";

    /// <summary>Les clés propres à un ordre, pour les remplacer toutes d'un coup (pas celle de son groupe, commune).</summary>
    public static bool BelongsTo(string key, string order) =>
        key == OfOrder(order) || key == OfWarning(order) || key.StartsWith($"parameter:{order}:") || key.StartsWith($"choice:{order}:");

    /// <summary>Ce catalogue dans cette langue, avec les noms traduits qu'il a.</summary>
    public static Catalog Translate(Catalog catalog, IReadOnlyDictionary<string, string> names, string language) =>
        new([.. catalog.Signals.Select(s => Translate(s, names))], [.. catalog.Orders.Select(o => Translate(o, names))], language);

    public static Signal Translate(Signal signal, IReadOnlyDictionary<string, string> names) =>
        signal with { Name = names.GetValueOrDefault(OfSignal(signal.Code)) ?? signal.Name };

    public static Order Translate(Order order, IReadOnlyDictionary<string, string> names) => order with
    {
        Name = names.GetValueOrDefault(OfOrder(order.Code)) ?? order.Name,
        Warning = order.Warning is null ? null : names.GetValueOrDefault(OfWarning(order.Code)) ?? order.Warning,
        Group = order.Group is null ? null : names.GetValueOrDefault(OfGroup(order.Group)) ?? order.Group,
        Parameters =
        [
            .. order.Parameters.Select(p => p with
            {
                Name = names.GetValueOrDefault(OfParameter(order.Code, p.Code)) ?? p.Name,
                Choices = [.. p.Choices.Select(c => c with { Name = names.GetValueOrDefault(OfChoice(order.Code, p.Code, c.Code)) ?? c.Name })],
            }),
        ],
    };

    /// <summary>
    /// Ce qu'une saisie de l'administration donne à garder : le nom traduit de chaque partie de l'ordre qui en a un,
    /// et seulement de celles qui existent. Un nom vide ou trop long n'est pas gardé.
    /// </summary>
    public static Dictionary<string, string> Keys(Order order, OrderNames names)
    {
        var keys = new Dictionary<string, string>();
        void Keep(string key, string? text, int max)
        {
            if (text?.Trim() is { Length: > 0 } kept && kept.Length <= max) keys[key] = kept;
        }
        Keep(OfOrder(order.Code), names.Name, 60);
        if (order.Warning is not null) Keep(OfWarning(order.Code), names.Warning, 200);
        if (order.Group is not null) Keep(OfGroup(order.Group), names.Group, 40);
        foreach (var parameter in order.Parameters)
        {
            if (names.Parameters?.GetValueOrDefault(parameter.Code) is not { } given) continue;
            Keep(OfParameter(order.Code, parameter.Code), given.Name, 60);
            foreach (var choice in parameter.Choices)
                Keep(OfChoice(order.Code, parameter.Code, choice.Code), given.Choices?.GetValueOrDefault(choice.Code), 60);
        }
        return keys;
    }

    /// <summary>Ce qui est gardé pour cet ordre, sous la forme de la saisie.</summary>
    public static OrderNames Read(Order order, IReadOnlyDictionary<string, string> names) => new(
        names.GetValueOrDefault(OfOrder(order.Code)),
        order.Warning is null ? null : names.GetValueOrDefault(OfWarning(order.Code)),
        order.Group is null ? null : names.GetValueOrDefault(OfGroup(order.Group)),
        order.Parameters.ToDictionary(p => p.Code, p => new ParameterNames(
            names.GetValueOrDefault(OfParameter(order.Code, p.Code)),
            p.Choices.Where(c => names.ContainsKey(OfChoice(order.Code, p.Code, c.Code)))
                .ToDictionary(c => c.Code, c => names[OfChoice(order.Code, p.Code, c.Code)]))));
}

/// <summary>Les noms d'un ordre dans une autre langue, tels que l'administration les saisit. Null : pas traduit.</summary>
public sealed record OrderNames(string? Name, string? Warning, string? Group, Dictionary<string, ParameterNames>? Parameters);

public sealed record ParameterNames(string? Name, Dictionary<string, string>? Choices);
