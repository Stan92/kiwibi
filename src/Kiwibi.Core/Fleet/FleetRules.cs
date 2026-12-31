namespace Kiwibi.Core.Fleet;

/// <summary>
/// Les seuils de l'état du parc, les mêmes pour tous les comptes. Les super administrateurs de l'administration les règlent.
/// </summary>
/// <param name="CutsPerDay">Passages hors ligne en 24 heures à partir desquels une carte est « à surveiller ».</param>
/// <param name="CutsPerWeek">Passages hors ligne en 7 jours, même effet.</param>
/// <param name="OnlinePercent">Part de la semaine passée en ligne en dessous de laquelle une carte est « à surveiller ».</param>
/// <param name="AbsentHours">Heures hors ligne à partir desquelles une carte est « absente » : un problème.</param>
/// <param name="BatteryPercent">Batterie en dessous de laquelle c'est un problème.</param>
/// <param name="CrashesPerWeek">Redémarrages subis (plantage, chien de garde, tension trop basse) en 7 jours : « à surveiller ».</param>
/// <param name="WeakWifiDbm">Signal Wi-Fi en dessous duquel une carte est « à surveiller », en dBm.</param>
public sealed record FleetThresholds(
    int CutsPerDay, int CutsPerWeek, int OnlinePercent, int AbsentHours, int BatteryPercent, int CrashesPerWeek, int WeakWifiDbm)
{
    public static readonly FleetThresholds Default = new(5, 10, 90, 24, 20, 3, -75);

    /// <summary>Le signal Wi-Fi d'une carte va d'environ -100 dBm (presque rien) à -30 dBm (tout près de la box).</summary>
    public const int WeakestWifi = -100;
    public const int StrongestWifi = -30;

    /// <summary>Une semaine compte 168 heures : au-delà, une carte absente ne se verrait plus dans le calcul.</summary>
    public const int MaxHours = 168;
    public const int MaxCuts = 1000;

    /// <summary>Ce qui ne va pas dans ces seuils, ou rien.</summary>
    public string? Problem() =>
        CutsPerDay is < 1 or > MaxCuts || CutsPerWeek is < 1 or > MaxCuts ? "cuts"
        : OnlinePercent is < 1 or > 100 ? "online"
        : AbsentHours is < 1 or > MaxHours ? "absent"
        : BatteryPercent is < 1 or > 100 ? "battery"
        : CrashesPerWeek is < 1 or > MaxCuts ? "crashes"
        : WeakWifiDbm is < WeakestWifi or > StrongestWifi ? "wifi"
        : null;
}

/// <summary>Bon, à surveiller, ou problème : la pire des raisons l'emporte.</summary>
public enum FleetState { Good, Watch, Problem }

/// <summary>Pourquoi une carte n'est pas en bon état. Les codes partent tels quels vers l'écran et Kiwa.</summary>
public enum FleetReason { Cuts, OnlineTime, OldProgram, OldSdk, Absent, LowBattery, Crashes, WeakWifi }

/// <summary>Ce que Kiwibi sait d'une carte, lu dans le journal des 7 derniers jours.</summary>
/// <param name="OnlineShare">Part de la période passée en ligne, de 0 à 1, ou rien si on ne le sait pas encore.</param>
/// <param name="NewestVersion">La version la plus récente du même modèle vue dans Kiwibi.</param>
/// <param name="Battery">La dernière mesure « battery », en %.</param>
/// <param name="Crashes">Redémarrages subis en 7 jours (<see cref="Restarts.IsCrash"/>).</param>
/// <param name="Wifi">Le dernier signal Wi-Fi annoncé par la carte, en dBm (SDK 0.9.0 et suivants).</param>
public sealed record FleetFacts(
    bool Online, DateTimeOffset? LastSeenAt, int CutsDay, int CutsWeek, double? OnlineShare,
    string? Version, string? NewestVersion, string? Sdk, double? Battery, int Crashes = 0, int? Wifi = null);

public sealed record FleetVerdict(FleetState State, FleetReason[] Reasons);

public static class FleetHealth
{
    /// <summary>La dernière version publiée du SDK : à changer à chaque publication.</summary>
    public const string LatestSdk = "0.10.0";

    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>En dessous, la part en ligne ne veut rien dire : une carte toute neuve n'est pas jugée.</summary>
    public static readonly TimeSpan ShortestSpan = TimeSpan.FromDays(1);

    /// <summary>En dessous, comparer deux versions serait du bruit.</summary>
    public const int FewestToCompare = 5;

    /// <summary>
    /// Une version se coupe plus que la précédente du même modèle : au moins deux fois plus de coupures par carte,
    /// avec assez de cartes de chaque côté.
    /// </summary>
    public static bool CutsMore(double cutsPerCard, int cards, double previousCutsPerCard, int previousCards) =>
        cards >= FewestToCompare && previousCards >= FewestToCompare && cutsPerCard > 0 && cutsPerCard >= 2 * previousCutsPerCard;

    public static FleetVerdict Judge(FleetFacts facts, FleetThresholds limits, DateTimeOffset now)
    {
        var reasons = new List<FleetReason>();
        if (!facts.Online && facts.LastSeenAt is { } seen && now - seen >= TimeSpan.FromHours(limits.AbsentHours))
            reasons.Add(FleetReason.Absent);
        if (facts.Battery is { } battery && battery < limits.BatteryPercent) reasons.Add(FleetReason.LowBattery);
        if (facts.CutsDay >= limits.CutsPerDay || facts.CutsWeek >= limits.CutsPerWeek) reasons.Add(FleetReason.Cuts);
        if (facts.OnlineShare is { } share && share * 100 < limits.OnlinePercent) reasons.Add(FleetReason.OnlineTime);
        if (Versions.IsOlder(facts.Version, facts.NewestVersion)) reasons.Add(FleetReason.OldProgram);
        if (Versions.IsOlder(facts.Sdk, LatestSdk)) reasons.Add(FleetReason.OldSdk);
        if (facts.Crashes >= limits.CrashesPerWeek) reasons.Add(FleetReason.Crashes);
        if (facts.Wifi is { } wifi && wifi < limits.WeakWifiDbm) reasons.Add(FleetReason.WeakWifi);

        var state = reasons.Any(r => r is FleetReason.Absent or FleetReason.LowBattery) ? FleetState.Problem
            : reasons.Count > 0 ? FleetState.Watch
            : FleetState.Good;
        return new FleetVerdict(state, [.. reasons.Order()]);
    }

    /// <summary>
    /// La part de [<paramref name="from"/>, <paramref name="to"/>] passée en ligne, d'après les passages en ligne et hors ligne
    /// dans l'ordre. <paramref name="before"/> : l'état au début, s'il est connu ; sinon le compte ne commence qu'au premier passage.
    /// Rien sur moins d'un jour (<see cref="ShortestSpan"/>).
    /// </summary>
    public static double? OnlineShare(bool? before, IEnumerable<(DateTimeOffset At, bool Online)> changes, DateTimeOffset from, DateTimeOffset to)
    {
        if (to - from < ShortestSpan) return null;
        var state = before;
        var since = from;
        var counted = TimeSpan.Zero;
        var online = TimeSpan.Zero;
        foreach (var (at, isOnline) in changes.Where(c => c.At > from && c.At < to).OrderBy(c => c.At))
        {
            if (state is { } known)
            {
                counted += at - since;
                if (known) online += at - since;
            }
            state = isOnline;
            since = at;
        }
        if (state is not { } last) return null;
        counted += to - since;
        if (last) online += to - since;
        return counted >= ShortestSpan ? online / counted : null;
    }
}

/// <summary>L'événement que le SDK (0.9.0 et suivants) envoie à chaque démarrage, et ses raisons.</summary>
public static class Restarts
{
    public const string Event = "restarted";
    public const string Reason = "reason";

    /// <summary>Un démarrage que personne n'a voulu : plantage, programme bloqué, tension trop basse.</summary>
    public static bool IsCrash(string? reason) => reason is "crash" or "watchdog" or "brownout";

    /// <summary>
    /// Le démarrage, d'après le temps écoulé qu'annonce la carte. Le précédent est gardé s'il en diffère de moins d'une minute :
    /// le délai d'envoi fait varier le calcul de quelques secondes.
    /// </summary>
    public static DateTimeOffset StartedAt(DateTimeOffset receivedAt, long uptimeSeconds, DateTimeOffset? before)
    {
        var started = receivedAt.AddSeconds(-uptimeSeconds);
        return before is { } known && (started - known).Duration() < TimeSpan.FromMinutes(1) ? known : started;
    }
}

/// <summary>Les versions « 1.2.0 ». Une version d'une autre forme ne se compare pas : elle n'est jamais dite plus ancienne.</summary>
public static class Versions
{
    public static Version? Read(string? text)
    {
        if (text is null) return null;
        var parts = text.Trim().Split('.');
        if (parts.Length != 3) return null;
        var numbers = new int[3];
        for (var i = 0; i < 3; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, null, out numbers[i])) return null;
        return new Version(numbers[0], numbers[1], numbers[2]);
    }

    public static bool IsOlder(string? version, string? than) =>
        Read(version) is { } a && Read(than) is { } b && a < b;

    /// <summary>La plus récente de celles qui ont la bonne forme.</summary>
    public static string? Newest(IEnumerable<string?> versions) =>
        versions.Where(v => Read(v) is not null).MaxBy(Read)?.Trim();
}
