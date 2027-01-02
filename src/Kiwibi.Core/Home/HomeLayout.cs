using System.Text.Json.Serialization;

namespace Kiwibi.Core.Home;

/// <summary>Ce qu'un widget de l'accueil montre ; écrit en mots partout (« room »), en base comme dans l'API.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HomeKind>))]
public enum HomeKind
{
    /// <summary>Le mode de la maison d'un lieu.</summary>
    [JsonStringEnumMemberName("mode")]
    Mode,
    [JsonStringEnumMemberName("scene")]
    Scene,
    [JsonStringEnumMemberName("favorite")]
    Favorite,
    /// <summary>Une pièce, ou ce qui n'en a pas dans un lieu.</summary>
    [JsonStringEnumMemberName("room")]
    Room,
    [JsonStringEnumMemberName("weather")]
    Weather,
    /// <summary>Une mesure, en grand.</summary>
    [JsonStringEnumMemberName("value")]
    Value,
    /// <summary>Une mesure sur les dernières 24 heures.</summary>
    [JsonStringEnumMemberName("chart")]
    Chart,
    /// <summary>La dernière photo d'une caméra.</summary>
    [JsonStringEnumMemberName("photo")]
    Photo,
    /// <summary>La carte des lieux.</summary>
    [JsonStringEnumMemberName("map")]
    Map,
    /// <summary>Ce qui s'est passé aujourd'hui.</summary>
    [JsonStringEnumMemberName("today")]
    Today,
    /// <summary>« Matériel en défaut » : les pannes en cours.</summary>
    [JsonStringEnumMemberName("faults")]
    Faults,
}

/// <summary>Ce que l'on suit en entier : « tous, et les prochains ».</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HomeGroup>))]
public enum HomeGroup
{
    [JsonStringEnumMemberName("modes")]
    Modes,
    [JsonStringEnumMemberName("scenes")]
    Scenes,
    [JsonStringEnumMemberName("favorites")]
    Favorites,
    [JsonStringEnumMemberName("rooms")]
    Rooms,
}

/// <summary>Un widget, à sa place dans l'ordre choisi.</summary>
/// <param name="Size">Colonnes voulues : 1 (petit), 2 (large) ou 4 (toute la largeur). L'écran peut l'étirer.</param>
/// <param name="Id">L'ambiance, le favori ou la pièce. Null pour une pièce : ce qui n'en a pas dans ce lieu.</param>
public sealed record HomeWidget(HomeKind Kind, int Size = 1, Guid? Id = null, Guid? PlaceId = null, string? DeviceId = null, string? Metric = null);

/// <summary>L'accueil qu'une personne s'est composé. Sans lui, elle a l'accueil d'origine.</summary>
/// <param name="Follows">Les groupes suivis en entier : ce qui n'est pas dans la liste s'ajoute à la fin, tout seul.</param>
public sealed record HomeLayout(List<HomeWidget> Widgets, List<HomeGroup> Follows);

/// <summary>
/// Les règles de forme, sans base. Ce qui n'existe plus, ou que la personne ne voit pas, n'est pas une erreur : l'écran ne
/// le montre pas.
/// </summary>
public static class HomeLayouts
{
    public const int Max = 48;
    private const int MaxText = 100;

    /// <summary>Les tailles qui conviennent à une sorte.</summary>
    public static int[] Sizes(HomeKind kind) => kind switch
    {
        HomeKind.Mode or HomeKind.Map or HomeKind.Today => [2, 4],
        HomeKind.Chart => [1, 2, 4],
        _ => [1, 2],
    };

    /// <summary>Le widget ne garde que ce qui sert à sa sorte ; null s'il lui manque quelque chose.</summary>
    public static HomeWidget? Clean(HomeWidget? widget)
    {
        if (widget is null || !Enum.IsDefined(widget.Kind) || !Sizes(widget.Kind).Contains(widget.Size)) return null;
        var clean = widget.Kind switch
        {
            HomeKind.Mode or HomeKind.Weather => new HomeWidget(widget.Kind, widget.Size, PlaceId: widget.PlaceId),
            HomeKind.Scene or HomeKind.Favorite => new HomeWidget(widget.Kind, widget.Size, widget.Id),
            HomeKind.Room => new HomeWidget(widget.Kind, widget.Size, widget.Id, widget.PlaceId),
            HomeKind.Value or HomeKind.Chart => new HomeWidget(widget.Kind, widget.Size, DeviceId: Text(widget.DeviceId), Metric: Text(widget.Metric)),
            HomeKind.Photo => new HomeWidget(widget.Kind, widget.Size, DeviceId: Text(widget.DeviceId)),
            _ => new HomeWidget(widget.Kind, widget.Size),
        };
        var complete = clean.Kind switch
        {
            HomeKind.Mode or HomeKind.Weather or HomeKind.Room => clean.PlaceId is not null,
            HomeKind.Scene or HomeKind.Favorite => clean.Id is not null,
            HomeKind.Value or HomeKind.Chart => clean is { DeviceId: not null, Metric: not null },
            HomeKind.Photo => clean.DeviceId is not null,
            _ => true,
        };
        return complete ? clean : null;
    }

    /// <summary>L'accueil nettoyé, chaque widget une seule fois ; ou le premier problème : « incomplete », « too-many ».</summary>
    public static (HomeLayout? Layout, string? Problem) Check(IReadOnlyList<HomeWidget>? widgets, IReadOnlyList<HomeGroup>? follows)
    {
        // Trop long pour être honnête : inutile de tout lire.
        if (widgets?.Count > Max * 2) return (null, "too-many");
        var clean = new List<HomeWidget>();
        foreach (var widget in widgets ?? [])
        {
            if (Clean(widget) is not { } one) return (null, "incomplete");
            // La même chose en deux tailles : la première suffit.
            if (!clean.Exists(w => w with { Size = one.Size } == one)) clean.Add(one);
        }
        return clean.Count > Max ? (null, "too-many") : (new HomeLayout(clean, [.. (follows ?? []).Where(Enum.IsDefined).Distinct()]), null);
    }

    private static string? Text(string? value) => value?.Trim() is { Length: > 0 and <= MaxText } text ? text : null;
}
