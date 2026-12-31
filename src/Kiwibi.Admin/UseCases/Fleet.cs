using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="CutsPerCardPerDay">Passages hors ligne par carte et par jour, sur 7 jours.</param>
/// <param name="CutsMore">Se coupe au moins deux fois plus que <paramref name="Previous"/>, avec assez de cartes de chaque côté.</param>
/// <param name="Previous">La version précédente du même modèle et du même SDK, s'il y en a une.</param>
/// <param name="Crashes">Redémarrages subis sur 7 jours, toutes cartes de la ligne ensemble (SDK 0.9.0 et suivants).</param>
public sealed record FleetRow(
    string? Model, string? Version, string? Sdk, int Devices, int Accounts, int Online, double CutsPerCardPerDay, bool CutsMore, string? Previous,
    int Crashes);

public sealed record FleetHealthView(FleetThresholds Thresholds, FleetRow[] Rows);

public sealed record GetFleetHealth;

public sealed class GetFleetHealthHandler(AdminDbContext db) : IQueryHandler<GetFleetHealth, FleetHealthView>
{
    public async Task<FleetHealthView> HandleAsync(GetFleetHealth query, CancellationToken stop)
    {
        var rows = await db.Fleet.ToListAsync(stop);
        var limits = await db.FleetLimits.AsNoTracking().SingleOrDefaultAsync(f => f.Id == Kiwibi.Application.Domain.FleetLimits.Single, stop);
        return new FleetHealthView(limits?.ToThresholds() ?? FleetThresholds.Default, Compare(rows));
    }

    /// <summary>Par modèle et SDK, chaque version face à la précédente : les plus récentes d'abord.</summary>
    public static FleetRow[] Compare(IEnumerable<SupportFleetRow> rows) =>
    [
        .. rows.GroupBy(r => (r.Model, r.Sdk))
            .OrderBy(g => g.Key.Model ?? "\uffff").ThenByDescending(g => Versions.Read(g.Key.Sdk))
            .SelectMany(g =>
            {
                var ordered = g.OrderBy(r => Versions.Read(r.Version)).ThenBy(r => r.Version).ToList();
                return ordered.Select((r, i) =>
                {
                    var before = i > 0 && Versions.Read(r.Version) is not null ? ordered[i - 1] : null;
                    var cuts = PerCardPerDay(r);
                    var more = before is not null && FleetHealth.CutsMore(cuts, r.Devices, PerCardPerDay(before), before.Devices);
                    return new FleetRow(r.Model, r.Version, r.Sdk, r.Devices, r.Accounts, r.Online, Math.Round(cuts, 2), more, before?.Version,
                        r.Crashes);
                }).Reverse();
            }),
    ];

    private static double PerCardPerDay(SupportFleetRow row) => row.Devices == 0 ? 0 : row.Cuts / (double)row.Devices / FleetHealth.Week.TotalDays;
}

public sealed record SetFleetThresholds(FleetThresholds Thresholds, Visitor Visitor);

/// <summary>Les mêmes seuils pour tous les comptes ; Kiwibi les relit dès le signal.</summary>
public sealed class SetFleetThresholdsHandler(AdminDbContext db, CurrentOperator current, Journal journal)
    : ICommandHandler<SetFleetThresholds, Done>
{
    public async Task<Result<Done>> HandleAsync(SetFleetThresholds command, CancellationToken stop)
    {
        var wanted = command.Thresholds;
        if (wanted.Problem() is { } wrong)
            return Error.Invalid(wrong switch
            {
                "cuts" => T($"Les coupures vont de 1 à {FleetThresholds.MaxCuts}."),
                "absent" => T($"L'absence va de 1 à {FleetThresholds.MaxHours} heures."),
                "crashes" => T($"Les plantages vont de 1 à {FleetThresholds.MaxCuts}."),
                "wifi" => T($"Le signal Wi-Fi va de {FleetThresholds.WeakestWifi} à {FleetThresholds.StrongestWifi} dBm."),
                _ => T("Les pourcentages vont de 1 à 100."),
            });
        var row = await db.FleetLimits.SingleAsync(f => f.Id == Kiwibi.Application.Domain.FleetLimits.Single, stop);
        var before = row.ToThresholds();
        if (before == wanted) return new Done();
        (row.CutsPerDay, row.CutsPerWeek, row.OnlinePercent, row.AbsentHours, row.BatteryPercent, row.CrashesPerWeek, row.WeakWifiDbm) =
            (wanted.CutsPerDay, wanted.CutsPerWeek, wanted.OnlinePercent, wanted.AbsentHours, wanted.BatteryPercent, wanted.CrashesPerWeek,
                wanted.WeakWifiDbm);
        journal.Note(current, ActionKinds.FleetThresholdsChanged, command.Visitor, detail: $"{Text(before)} → {Text(wanted)}");
        await db.SaveChangesAsync(stop);
        await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Fleet, [""], stop);
        return new Done();
    }

    private static string Text(FleetThresholds t) =>
        $"{t.CutsPerDay}/24 h, {t.CutsPerWeek}/7 j, {t.OnlinePercent} %, {t.AbsentHours} h, {t.BatteryPercent} %, {t.CrashesPerWeek} plantages/7 j, {t.WeakWifiDbm} dBm";
}
