using System.ComponentModel;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Fleet;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>L'état du parc : ce que montre la page « État du parc ».</summary>
public sealed partial class ReadingTools
{
    [Description("L'état des cartes sur les 7 derniers jours, les pires d'abord : « problem » (absente, batterie faible), « watch » (coupures répétées, peu de temps en ligne, programme ou SDK plus ancien qu'une version existante, plantages répétés, Wi-Fi faible), « good ». « reasons » dit pourquoi ; « thresholds » donne les seuils. « onlinePercent » est absent pour une carte vue depuis moins d'un jour. « crashesLast7Days » : redémarrages subis (plantage, programme bloqué, tension trop basse) ; « lastRestart » : raison du dernier démarrage (« power_on » mise sous tension, « software » voulu, « crash », « watchdog », « brownout », « sleep », « button ») ; « wifiDbm » : signal Wi-Fi (au-dessus de -67 bon, en dessous de -80 mauvais) ; « startedAt » : dernier démarrage ; « batteryEmptyInHours » : dans combien d'heures la batterie sera vide, d'après la dernière décharge complète de la même carte : une estimation, absente tant que Kiwibi n'en sait rien ou que la batterie ne se vide pas (ne jamais en conclure que la carte est branchée). Ces quatre champs sont vides pour une carte d'avant le SDK 0.9.0. À utiliser pour « quelles cartes vont mal ? », « laquelle se coupe le plus ? », « combien de temps tiendra la batterie ? ».")]
    private async Task<object> ListFleetHealthAsync(
        [Description("Identifiant d'un appareil. Absent : toutes les cartes.")] string? device = null,
        CancellationToken stop = default)
    {
        device = string.IsNullOrWhiteSpace(device) ? null : device;
        if (device is not null && await FindAsync(device, stop) is null) return Missing;
        var view = await fleet.ReadAsync(device, stop);
        var ids = view.Devices.Select(d => d.Id).ToArray();
        // La batterie d'une carte qui la garde confidentielle n'est ni donnée ni jugée devant l'IA.
        var views = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Contract, d.AboutAccepted, d.Closed, d.Abouts }).ToListAsync(stop);
        var hidden = views.Where(d => new AiView(d.Contract, d.AboutAccepted, d.Closed, d.Abouts).Hides("battery")).Select(d => d.Id).ToHashSet();
        var powered = view.Devices.Where(d => d.Online && d.Battery is not null && !hidden.Contains(d.Id)).Select(d => d.Id).ToArray();
        var ends = powered.Length == 0 ? [] : await batteries.ReadAsync(powered, clock.GetUtcNow(), stop);
        var places = await db.Places.AsNoTracking().Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        Sources.Add(new AiSource(AiSourceKind.Fleet, T("État du parc").ToString()));
        return new
        {
            view.Thresholds, view.LatestSdk,
            devices = view.Devices.Select(d =>
            {
                var closed = hidden.Contains(d.Id);
                var reasons = closed ? d.Reasons.Where(r => r != FleetReason.LowBattery).ToArray() : d.Reasons;
                var state = closed && d.State == FleetState.Problem && !reasons.Contains(FleetReason.Absent)
                    ? (reasons.Length > 0 ? FleetState.Watch : FleetState.Good) : d.State;
                return new
                {
                    d.Id, d.Name, place = places.GetValueOrDefault(d.PlaceId), state, reasons, d.Online, lastSeen = Local(d.LastSeenAt),
                    cutsLast24h = d.CutsDay, cutsLast7Days = d.CutsWeek,
                    onlinePercent = d.OnlineShare is { } share ? (int?)Math.Floor(share * 100) : null,
                    d.Version, d.NewestVersion, d.Sdk, battery = closed ? null : d.Battery,
                    batteryEmptyInHours = ends.GetValueOrDefault(d.Id)?.Left is { } left ? Math.Round(left.TotalHours, 1) : (double?)null,
                    crashesLast7Days = d.Crashes, lastRestart = d.LastRestart, wifiDbm = d.Wifi, startedAt = Local(d.StartedAt),
                };
            }),
        };
    }
}
