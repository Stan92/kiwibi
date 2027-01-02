using System.ComponentModel;
using Kiwibi.Application.DataAccess;
using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Les accès en lecture : ce que montre la page « Intégrations », sans rien qui rappelle leurs clés.</summary>
public sealed partial class ReadingTools
{
    [Description("Les accès en lecture du compte (Excel, Power BI ou un programme y lit les mesures et les pannes avec sa propre clé) que la personne peut retirer : nom, lieux lus (« places » vide : tout le compte), qui l'a créé, quand il a servi pour la dernière fois (« lastRead » absent : jamais), dernier moment où il marche (« ends » absent : sans fin). Jamais sa clé, que Kiwibi ne connaît pas. Réservé aux administrateurs. À utiliser pour « qui peut lire mes mesures depuis Excel ? », « quels accès ne servent plus ? ».")]
    private async Task<object> ListDataAccessesAsync(CancellationToken stop = default)
    {
        if (await dataKeys.HandleAsync(new ListDataKeys(), stop) is not { } keys) return DataAccessesRefused;
        var places = await db.Places.AsNoTracking().Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var now = clock.GetUtcNow();
        Sources.Add(new AiSource(AiSourceKind.Integrations, T("Accès en lecture").ToString()));
        return new
        {
            total = keys.Count,
            accesses = keys.Select(k => new
            {
                k.Name, places = k.PlaceIds.Select(p => places.GetValueOrDefault(p)).OfType<string>(), createdBy = k.By, created = Local(k.CreatedAt),
                lastRead = Local(k.LastReadAt), ends = Local(k.EndsAt), ended = k.EndsAt <= now,
            }),
        };
    }

    private static readonly object DataAccessesRefused = new
    {
        error = "Les accès en lecture sont réservés aux administrateurs du compte : cette personne n'y a pas accès.",
    };
}
