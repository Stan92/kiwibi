using System.Text.Json.Serialization;

namespace Kiwibi.Core.Walls;

/// <summary>Ce qu'un widget d'écran mural montre ; écrit en mots partout (« clock »), en base comme dans l'API.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WidgetKind>))]
public enum WidgetKind
{
    /// <summary>L'heure et la date.</summary>
    [JsonStringEnumMemberName("clock")]
    Clock,
    /// <summary>La météo du premier lieu placé de l'écran.</summary>
    [JsonStringEnumMemberName("weather")]
    Weather,
    /// <summary>« À voir » : appareils hors ligne, alertes en cours.</summary>
    [JsonStringEnumMemberName("troubles")]
    Troubles,
    /// <summary>Un appareil et ses dernières mesures.</summary>
    [JsonStringEnumMemberName("device")]
    Device,
    /// <summary>Tous les appareils d'un lieu, ceux à venir compris.</summary>
    [JsonStringEnumMemberName("place")]
    Place,
    /// <summary>Une mesure, en très grand.</summary>
    [JsonStringEnumMemberName("value")]
    Value,
    /// <summary>Une mesure sur les dernières 24 heures.</summary>
    [JsonStringEnumMemberName("chart")]
    Chart,
    /// <summary>La dernière photo d'une caméra.</summary>
    [JsonStringEnumMemberName("photo")]
    Photo,
    /// <summary>Une commande, ou une ampoule entière.</summary>
    [JsonStringEnumMemberName("button")]
    Button,
    /// <summary>Une ambiance, à lancer d'un toucher.</summary>
    [JsonStringEnumMemberName("scene")]
    Scene,
    /// <summary>Le mode de la maison d'un lieu, à changer d'un toucher.</summary>
    [JsonStringEnumMemberName("mode")]
    Mode,
    /// <summary>« Matériel en défaut » : les pannes en cours d'un lieu, ou de tous ceux de l'écran.</summary>
    [JsonStringEnumMemberName("faults")]
    Faults,
}

/// <summary>Un widget, dans l'ordre de l'écran.</summary>
/// <param name="Size">Colonnes occupées : 1 (petit), 2 (large) ou 4 (toute la largeur).</param>
/// <param name="Type">Pour un bouton : l'ordre, ou la sorte de l'ampoule.</param>
/// <param name="Element">Pour un bouton d'ampoule : son identifiant.</param>
/// <param name="Live">Pour une photo : toucher l'écran montre la caméra en direct.</param>
/// <param name="SceneId">Pour une ambiance : laquelle.</param>
public sealed record WallWidget(
    WidgetKind Kind, int Size = 1, string? DeviceId = null, Guid? PlaceId = null, string? Metric = null, string? Type = null,
    string? Element = null, bool Live = false, Guid? SceneId = null);

/// <summary>Les règles de forme d'un widget, sans base : ce qu'il désigne existe-t-il, est-ce permis ? Vu ailleurs.</summary>
public static class WallWidgets
{
    public const int Max = 24;
    public const int MaxPerKind = 12;
    public static readonly int[] Sizes = [1, 2, 4];
    /// <summary>La durée de la courbe.</summary>
    public const int ChartHours = 24;

    /// <summary>Ce qu'il faut à une sorte de widget.</summary>
    public static bool NeedsDevice(WidgetKind kind) => kind is WidgetKind.Device or WidgetKind.Value or WidgetKind.Chart or WidgetKind.Photo or WidgetKind.Button;
    /// <summary>Ce qui se touche pour commander : seulement sur un écran qui le permet.</summary>
    public static bool Commands(WidgetKind kind) => kind is WidgetKind.Button or WidgetKind.Scene or WidgetKind.Mode;
    public static bool NeedsPlace(WidgetKind kind) => kind is WidgetKind.Place or WidgetKind.Mode;
    public static bool NeedsMetric(WidgetKind kind) => kind is WidgetKind.Value or WidgetKind.Chart;

    /// <summary>Cette caméra peut être regardée en direct sur un écran qui a ces widgets.</summary>
    public static bool Shows(IEnumerable<WallWidget> widgets, string deviceId) =>
        widgets.Any(w => w is { Kind: WidgetKind.Photo, Live: true } && w.DeviceId == deviceId);

    /// <summary>Le widget ne garde que ce qui sert à sa sorte ; null s'il lui manque quelque chose.</summary>
    public static WallWidget? Clean(WallWidget widget)
    {
        if (!Enum.IsDefined(widget.Kind) || !Sizes.Contains(widget.Size)) return null;
        string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var device = NeedsDevice(widget.Kind) ? Text(widget.DeviceId) : null;
        var place = NeedsPlace(widget.Kind) || widget.Kind == WidgetKind.Faults ? widget.PlaceId : null;
        var metric = NeedsMetric(widget.Kind) ? Text(widget.Metric) : null;
        var type = widget.Kind == WidgetKind.Button ? Text(widget.Type) : null;
        var element = widget.Kind == WidgetKind.Button ? Text(widget.Element) : null;
        var scene = widget.Kind == WidgetKind.Scene ? widget.SceneId : null;
        if (NeedsDevice(widget.Kind) && device is null) return null;
        if (NeedsPlace(widget.Kind) && place is null) return null;
        if (NeedsMetric(widget.Kind) && metric is null) return null;
        if (widget.Kind == WidgetKind.Button && type is null) return null;
        if (widget.Kind == WidgetKind.Scene && scene is null) return null;
        return new WallWidget(widget.Kind, widget.Size, device, place, metric, type, element, widget.Kind == WidgetKind.Photo && widget.Live, scene);
    }

    /// <summary>
    /// Les widgets nettoyés, ou le premier problème : trop de widgets, l'un incomplet, trop de boutons, heure, météo ou
    /// « À voir » en double (une fois suffit).
    /// </summary>
    public static (List<WallWidget>? Widgets, string? Problem) Check(IReadOnlyList<WallWidget>? asked)
    {
        var widgets = new List<WallWidget>();
        foreach (var widget in asked ?? [])
        {
            if (Clean(widget) is not { } clean) return (null, "incomplete");
            widgets.Add(clean);
        }
        if (widgets.Count > Max) return (null, "too-many");
        if (widgets.GroupBy(w => w.Kind).Any(g => g.Count() > MaxPerKind)) return (null, "too-many-of-a-kind");
        if (widgets.Where(w => w.Kind is WidgetKind.Clock or WidgetKind.Weather or WidgetKind.Troubles).GroupBy(w => w.Kind).Any(g => g.Count() > 1))
            return (null, "twice");
        return (widgets, null);
    }
}
