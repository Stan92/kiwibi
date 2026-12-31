using System.ComponentModel;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Ce qui sort de l'habitude en ce moment : la carte « Inhabituel » de l'accueil.</summary>
public sealed partial class ReadingTools
{
    [Description("Les températures et humidités hors de leurs valeurs habituelles en ce moment, le plus loin de l'habitude d'abord. « usual » : entre quelles valeurs la mesure se tient d'ordinaire à cette heure, d'après les 4 dernières semaines. Ce n'est pas forcément un problème, et Kiwibi ne sait pas pourquoi : ne donne jamais une cause. Une mesure n'est suivie qu'après 14 jours ; une mesure déjà citée par une alerte en cours n'y est pas (voir list_alerts). « confidential » : combien ne sont pas données aux IA. À utiliser pour « qu'est-ce qui est inhabituel ? », « tout est-il comme d'habitude ? ».")]
    private async Task<object> ListUnusualAsync(CancellationToken stop = default)
    {
        var found = await unusual.HandleAsync(new ListUnusual(), stop);
        var ids = found.Select(u => u.DeviceId).ToList();
        var devices = await Devices.Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Contract, d.AboutAccepted, d.Closed, d.Abouts }).ToDictionaryAsync(d => d.Id, stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var seen = found.Where(u => devices.ContainsKey(u.DeviceId)).ToList();
        var open = seen.Where(u => devices[u.DeviceId] is var d && !new AiView(d.Contract, d.AboutAccepted, d.Closed, d.Abouts).Hides(u.Metric)).ToList();
        foreach (var one in open.DistinctBy(u => u.DeviceId)) Sources.Add(new AiSource(AiSourceKind.Device, one.DeviceName, one.DeviceId));
        return new
        {
            total = open.Count, confidential = seen.Count - open.Count is > 0 and var hidden ? hidden : (int?)null,
            unusual = open.Select(u =>
            {
                var signal = catalog.For(devices[u.DeviceId].Contract).Find(u.Metric, SignalKind.Measure);
                return new
                {
                    device = u.DeviceName, u.DeviceId, measure = signal?.Name ?? u.Metric, code = u.Metric, signal?.Unit,
                    side = u.Side == Comparison.Above ? "above" : "below", value = Round(u.Value, signal),
                    usual = new { low = Round(u.Low, signal), high = Round(u.High, signal) }, since = Local(u.Since),
                };
            }),
        };
    }
}
