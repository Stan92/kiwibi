using System.Text.Json;
using Kiwibi.Core.Languages;

namespace Kiwibi.Core.Catalog;

/// <summary>
/// Les clés des textes qu'une carte traduit dans son contrat (« texts »), les mêmes que celles des noms du catalogue
/// (<see cref="CatalogNames"/>), avec en plus : « name » (son modèle), « kind:light » (une sorte d'éléments),
/// « about:signal:battery » et « about:order:volume » (ses descriptions). Les ordres d'une sorte d'éléments
/// s'écrivent « order:light.on », « parameter:light.color:value »… et ses états « state:door.contact », « state:door.contact:open ».
/// </summary>
public static class TextKeys
{
    public const string Name = "name";
    public const string AboutPrefix = "about:";
    public static string OfKind(string kind) => $"kind:{kind}";
    public static string OfState(string kind, string state) => $"state:{kind}.{state}";
    public static string OfStateChoice(string kind, string state, string choice) => $"{OfState(kind, state)}:{choice}";

    /// <summary>« battery » donne « about:signal:battery » ; « volume: » (un ordre, voir <see cref="DeviceContract.KeyOf"/>) donne « about:order:volume ».</summary>
    public static string OfAbout(string key) =>
        key.EndsWith(':') ? $"{AboutPrefix}order:{key[..^1]}" : $"{AboutPrefix}signal:{key}";

    /// <summary>
    /// Les traductions d'un contrat déjà lu : seulement pour les langues de Kiwibi autres que celle de la carte, et
    /// seulement les clés qui désignent un de ses textes. Le reste est laissé de côté sans refuser le contrat.
    /// </summary>
    public static Dictionary<string, Dictionary<string, string>>? Read(JsonElement root, DeviceContract contract)
    {
        if (!root.TryGetProperty("texts", out var texts) || texts.ValueKind != JsonValueKind.Object) return null;
        var allowed = Allowed(contract);
        var read = new Dictionary<string, Dictionary<string, string>>();
        foreach (var language in texts.EnumerateObject())
        {
            if (Language.Known(language.Name) is not { } code || code == contract.Written || language.Value.ValueKind != JsonValueKind.Object) continue;
            var names = new Dictionary<string, string>();
            foreach (var entry in language.Value.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String || !allowed.TryGetValue(entry.Name, out var max)) continue;
                var text = entry.Name.StartsWith(AboutPrefix) ? Descriptions.Clean(entry.Value.GetString()) : Clip(entry.Value.GetString()!, max);
                if (text is not null) names[entry.Name] = text;
            }
            if (names.Count > 0) read[code] = names;
        }
        return read.Count == 0 ? null : read;
    }

    /// <summary>Comme les textes du contrat : une ligne, sans caractère de commande, coupée si elle est trop longue.</summary>
    private static string? Clip(string value, int max)
    {
        var text = new string([.. value.Where(c => !char.IsControl(c))]).Trim();
        return text.Length == 0 ? null : text.Length > max ? text[..max] : text;
    }

    /// <summary>Les clés d'un contrat, avec la longueur permise de chaque texte.</summary>
    public static Dictionary<string, int> Allowed(DeviceContract contract)
    {
        var keys = new Dictionary<string, int> { [Name] = 60 };
        foreach (var signal in contract.Signals) keys[CatalogNames.OfSignal(signal.Code)] = 60;
        void Note(Order order, string code)
        {
            keys[CatalogNames.OfOrder(code)] = 60;
            if (order.Warning is not null) keys[CatalogNames.OfWarning(code)] = 200;
            if (order.Group is not null) keys[CatalogNames.OfGroup(order.Group)] = 40;
            foreach (var parameter in order.Parameters)
            {
                keys[CatalogNames.OfParameter(code, parameter.Code)] = 60;
                foreach (var choice in parameter.Choices) keys[CatalogNames.OfChoice(code, parameter.Code, choice.Code)] = 60;
            }
        }
        foreach (var order in contract.Orders) Note(order, order.Code);
        foreach (var kind in contract.Kinds ?? [])
        {
            keys[OfKind(kind.Kind)] = 60;
            if (kind.Group is not null) keys[CatalogNames.OfGroup(kind.Group)] = 40;
            foreach (var order in kind.Orders) Note(order, Elements.OrderCode(kind.Kind, order.Code));
            foreach (var state in kind.States ?? [])
            {
                keys[OfState(kind.Kind, state.Code)] = 60;
                foreach (var choice in state.Choices) keys[OfStateChoice(kind.Kind, state.Code, choice.Code)] = 60;
            }
        }
        foreach (var key in contract.About?.Keys ?? Enumerable.Empty<string>()) keys[OfAbout(key)] = Descriptions.MaxLength;
        return keys;
    }
}
