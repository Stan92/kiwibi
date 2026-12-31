using System.ComponentModel;
using System.Text.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Walls;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Les écrans muraux : ce que montre la page « Écrans muraux ».</summary>
public sealed partial class ReadingTools
{
    [Description("Les écrans muraux du compte (tablettes fixées au mur) que la personne peut régler : nom, lieux montrés, widgets (« widgets » : combien de chaque sorte, clock heure, weather météo, troubles « À voir », device appareil, place lieu entier, value grande valeur, chart courbe, photo dernière photo, button bouton, scene ambiance à lancer), heures de nuit, tablette reliée ou non (« linked »), depuis quand, et quand elle a été vue pour la dernière fois (« lastSeen »). Réservé aux administrateurs. À utiliser pour « quels écrans muraux sont reliés ? », « la tablette de l'entrée marche-t-elle ? ».")]
    private async Task<object> ListWallScreensAsync(CancellationToken stop = default)
    {
        if (await walls.HandleAsync(new ListWalls(), stop) is not { } screens) return WallsRefused;
        var places = await db.Places.AsNoTracking().Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        Sources.Add(new AiSource(AiSourceKind.Walls, T("Écrans muraux").ToString()));
        return new
        {
            total = screens.Count, linked = screens.Count(s => s.Linked),
            screens = screens.Select(s => new
            {
                s.Name, places = s.PlaceIds.Select(p => places.GetValueOrDefault(p)).OfType<string>(),
                widgets = s.Widgets.GroupBy(w => w.Kind).ToDictionary(g => JsonNamingPolicy.CamelCase.ConvertName(g.Key.ToString()), g => g.Count()),
                night = s.NightFrom is null ? null : $"{s.NightFrom}-{s.NightTo}",
                s.Linked, linkedAt = Local(s.LinkedAt), lastSeen = Local(s.LastSeenAt),
            }),
        };
    }

    private static readonly object WallsRefused = new
    {
        error = "Les écrans muraux sont réservés aux administrateurs du compte : cette personne n'y a pas accès.",
    };
}
