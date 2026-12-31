using Kiwibi.Core.Fleet;
using Kiwibi.Core.Languages;
using static Kiwibi.Core.Languages.Text;

namespace Kiwibi.Core.Diagnosis;

/// <summary>Pourquoi une carte n'est pas en ligne, de la cause la plus sûre à la moins sûre. Les codes partent tels quels vers l'écran et Kiwa.</summary>
public enum OfflineCause
{
    NotLinked, KeyRefused, NeverConnected, TurnedOff, NotBackAfterRestart, BatteryEmpty, PowerDrop, WeakWifi, Unknown,
    // Vues par la carte avant sa dernière connexion (SDK 0.10.0, CardErrors).
    WifiNotFound, WifiPassword, NoAddress, ServerNotFound, SecureLinkRefused, ServerUnreachable,
}

/// <summary>Les erreurs de connexion qu'une carte annonce à sa connexion suivante (<c>health.last_error</c>, SDK 0.10.0).</summary>
public static class CardErrors
{
    public static readonly IReadOnlyDictionary<string, OfflineCause> Causes = new Dictionary<string, OfflineCause>
    {
        ["wifi_not_found"] = OfflineCause.WifiNotFound,
        ["wifi_password"] = OfflineCause.WifiPassword,
        ["no_ip"] = OfflineCause.NoAddress,
        ["dns"] = OfflineCause.ServerNotFound,
        ["tls"] = OfflineCause.SecureLinkRefused,
        ["mqtt_refused"] = OfflineCause.KeyRefused,
        ["mqtt_unreachable"] = OfflineCause.ServerUnreachable,
    };

    public static bool IsKnown(string code) => Causes.ContainsKey(code);
}

/// <summary>Ce que Kiwibi sait d'une carte qui n'est pas en ligne.</summary>
/// <param name="Linked">Elle a une clé (elle n'a pas été déliée).</param>
/// <param name="Refused">Connexions refusées par Mosquitto depuis son dernier passage (ou depuis sa création).</param>
/// <param name="TurnedOffAt">Un ordre « Éteindre » parti juste avant sa dernière apparition.</param>
/// <param name="RestartAskedAt">Un ordre « Redémarrer » parti juste avant sa dernière apparition.</param>
/// <param name="Battery">Sa dernière mesure « battery », en %.</param>
/// <param name="LastRestartReason">La raison de son dernier démarrage annoncé (<see cref="Restarts"/>), s'il est récent.</param>
/// <param name="Wifi">Son dernier signal Wi-Fi, en dBm.</param>
/// <param name="CardError">La dernière erreur de connexion annoncée par la carte (<see cref="CardErrors"/>), à sa dernière connexion.</param>
public sealed record OfflineFacts(
    bool Linked, DateTimeOffset? LastSeenAt, int Refused, DateTimeOffset? LastRefusedAt, DateTimeOffset? TurnedOffAt,
    DateTimeOffset? RestartAskedAt, double? Battery, string? LastRestartReason, int? Wifi, string? CardError = null);

/// <param name="ForManagers">Le conseil demande une nouvelle clé : seuls les administrateurs et le super administrateur peuvent le suivre.</param>
public sealed record Advice(Text Text, bool ForManagers = false);

/// <summary>La cause la plus probable, les autres causes possibles, et quoi faire, dans l'ordre.</summary>
public sealed record OfflineDiagnosis(OfflineCause Cause, OfflineCause[] Others, Advice[] Steps);

public static class Offline
{
    /// <summary>Un redémarrage qui n'est pas revenu au bout de ce temps n'est plus « en cours ».</summary>
    public static readonly TimeSpan RestartTime = TimeSpan.FromMinutes(10);

    public static OfflineDiagnosis Diagnose(OfflineFacts facts, FleetThresholds limits, DateTimeOffset now)
    {
        var causes = new List<OfflineCause>();
        if (!facts.Linked) causes.Add(OfflineCause.NotLinked);
        if (facts.Linked && facts.Refused > 0) causes.Add(OfflineCause.KeyRefused);
        if (facts.LastSeenAt is null && facts.Refused == 0 && facts.Linked) causes.Add(OfflineCause.NeverConnected);
        if (facts.TurnedOffAt is not null) causes.Add(OfflineCause.TurnedOff);
        if (facts.RestartAskedAt is { } asked && now - asked > RestartTime) causes.Add(OfflineCause.NotBackAfterRestart);
        if (facts.Battery is { } battery && battery < limits.BatteryPercent) causes.Add(OfflineCause.BatteryEmpty);
        if (facts.LastRestartReason == "brownout") causes.Add(OfflineCause.PowerDrop);
        if (facts.Wifi is { } wifi && wifi < limits.WeakWifiDbm) causes.Add(OfflineCause.WeakWifi);
        // Vue avant la dernière connexion : le même problème est peut-être revenu, d'où sa place après les autres.
        if (facts.CardError is { } code && CardErrors.Causes.TryGetValue(code, out var seen) && !causes.Contains(seen)) causes.Add(seen);
        if (causes.Count == 0) causes.Add(OfflineCause.Unknown);
        return new OfflineDiagnosis(causes[0], [.. causes.Skip(1)], StepsFor(causes[0]));
    }

    /// <summary>La cause en quelques mots : sous « Hors ligne » dans la liste, en tête de l'encadré.</summary>
    public static Text Name(OfflineCause cause) => cause switch
    {
        OfflineCause.NotLinked => T("Carte non reliée"),
        OfflineCause.KeyRefused => T("Clé refusée"),
        OfflineCause.NeverConnected => T("Jamais connectée"),
        OfflineCause.TurnedOff => T("Éteinte depuis Kiwibi"),
        OfflineCause.NotBackAfterRestart => T("Pas revenue après un redémarrage"),
        OfflineCause.BatteryEmpty => T("Batterie sans doute vide"),
        OfflineCause.PowerDrop => T("Alimentation trop faible"),
        OfflineCause.WeakWifi => T("Wi-Fi faible"),
        OfflineCause.Unknown => T("Coupure sans cause connue"),
        OfflineCause.WifiNotFound => T("Réseau Wi-Fi introuvable"),
        OfflineCause.WifiPassword => T("Mot de passe Wi-Fi refusé"),
        OfflineCause.NoAddress => T("Pas d'adresse sur le réseau"),
        OfflineCause.ServerNotFound => T("Serveur introuvable"),
        OfflineCause.SecureLinkRefused => T("Liaison chiffrée refusée"),
        OfflineCause.ServerUnreachable => T("Serveur injoignable"),
        _ => throw new ArgumentOutOfRangeException(nameof(cause)),
    };

    /// <summary>Ce que la cause veut dire, en une phrase.</summary>
    public static Text Explain(OfflineCause cause) => cause switch
    {
        OfflineCause.NotLinked => T("La clé de cette carte a été retirée : elle ne peut plus se connecter."),
        OfflineCause.KeyRefused => T("La carte essaie de se connecter, mais avec une clé que Kiwibi ne connaît pas, souvent une ancienne clé."),
        OfflineCause.NeverConnected => T("Kiwibi n'a encore jamais reçu de message de cette carte, ni vu d'essai de connexion."),
        OfflineCause.TurnedOff => T("Un ordre « Éteindre » lui a été envoyé juste avant qu'elle disparaisse."),
        OfflineCause.NotBackAfterRestart => T("Un ordre « Redémarrer » lui a été envoyé, et elle n'est pas revenue."),
        OfflineCause.BatteryEmpty => T("Sa batterie était faible lors de sa dernière mesure."),
        OfflineCause.PowerDrop => T("Elle a redémarré récemment parce que sa tension était trop basse."),
        OfflineCause.WeakWifi => T("Son signal Wi-Fi était faible avant la coupure."),
        OfflineCause.Unknown => T("La carte ne s'est plus manifestée, sans rien annoncer avant."),
        OfflineCause.WifiNotFound => T("Avant sa dernière connexion, la carte ne trouvait pas son réseau Wi-Fi : c'est peut-être revenu."),
        OfflineCause.WifiPassword => T("Avant sa dernière connexion, la box refusait le mot de passe Wi-Fi de la carte : c'est peut-être revenu."),
        OfflineCause.NoAddress => T("Avant sa dernière connexion, la carte était reliée au Wi-Fi mais la box ne lui donnait pas d'adresse : c'est peut-être revenu."),
        OfflineCause.ServerNotFound => T("Avant sa dernière connexion, la carte ne trouvait pas l'adresse du serveur de Kiwibi : c'est peut-être revenu."),
        OfflineCause.SecureLinkRefused => T("Avant sa dernière connexion, la liaison chiffrée avec Kiwibi échouait : c'est peut-être revenu."),
        OfflineCause.ServerUnreachable => T("Avant sa dernière connexion, la carte ne parvenait pas à joindre le serveur de Kiwibi : c'est peut-être revenu."),
        _ => throw new ArgumentOutOfRangeException(nameof(cause)),
    };

    private static Advice[] StepsFor(OfflineCause cause) => cause switch
    {
        OfflineCause.NotLinked =>
        [
            new(T("Créez une nouvelle clé avec « Relier une carte »."), true),
            new(T("Saisissez le code de connexion dans la page web de la carte, ou scannez son QR code.")),
        ],
        OfflineCause.KeyRefused =>
        [
            new(T("Ouvrez la page web de la carte et saisissez à nouveau le code de connexion de cet appareil.")),
            new(T("Si le code a été perdu, créez une nouvelle clé avec « Changer la clé », dans « Autres actions »."), true),
            new(T("Vérifiez que la carte est bien reliée à cet appareil, et pas à un autre.")),
        ],
        OfflineCause.NeverConnected =>
        [
            new(T("Vérifiez que la carte est alimentée et qu'elle a démarré.")),
            new(T("Vérifiez qu'elle est reliée au Wi-Fi : un réseau en 2,4 GHz, avec le bon mot de passe.")),
            new(T("Ouvrez la page web de la carte et saisissez le code de connexion de cet appareil.")),
            new(T("Si rien ne change, redémarrez la carte et regardez le message d'erreur qu'elle affiche.")),
        ],
        OfflineCause.TurnedOff =>
        [
            new(T("Rallumez la carte : débranchez-la puis rebranchez-la, ou appuyez sur son bouton de marche.")),
        ],
        OfflineCause.NotBackAfterRestart =>
        [
            new(T("Débranchez la carte quelques secondes, puis rebranchez-la.")),
            new(T("Vérifiez que votre box fonctionne et que le Wi-Fi est revenu.")),
        ],
        OfflineCause.BatteryEmpty =>
        [
            new(T("Rechargez la batterie, ou branchez la carte sur le secteur.")),
        ],
        OfflineCause.PowerDrop =>
        [
            new(T("Essayez un autre câble USB, plus court, et un chargeur plus puissant.")),
            new(T("Évitez les multiprises USB et les ports d'ordinateur, qui donnent parfois trop peu de courant.")),
        ],
        OfflineCause.WeakWifi =>
        [
            new(T("Rapprochez la carte de la box, ou la box de la carte.")),
            new(T("Un répéteur Wi-Fi peut aider si la carte doit rester loin.")),
        ],
        OfflineCause.Unknown =>
        [
            new(T("Vérifiez que la carte est toujours alimentée.")),
            new(T("Vérifiez que votre box et le Wi-Fi fonctionnent.")),
            new(T("Débranchez la carte quelques secondes, puis rebranchez-la.")),
        ],
        OfflineCause.WifiNotFound =>
        [
            new(T("Vérifiez que la box est allumée et que son Wi-Fi est actif.")),
            new(T("Vérifiez le nom du réseau saisi dans la carte : la carte ne voit que les réseaux en 2,4 GHz.")),
            new(T("Rapprochez la carte de la box, ou la box de la carte.")),
        ],
        OfflineCause.WifiPassword =>
        [
            new(T("Le mot de passe Wi-Fi a-t-il changé ? Saisissez-le de nouveau dans la page web de la carte.")),
            new(T("Vérifiez les majuscules et les caractères spéciaux du mot de passe.")),
        ],
        OfflineCause.NoAddress =>
        [
            new(T("Redémarrez la box : elle donne une adresse à chaque appareil.")),
            new(T("Débranchez la carte quelques secondes, puis rebranchez-la.")),
        ],
        OfflineCause.ServerNotFound =>
        [
            new(T("Vérifiez que la box est bien reliée à Internet.")),
            new(T("Redémarrez la box, puis la carte.")),
        ],
        OfflineCause.SecureLinkRefused =>
        [
            new(T("Saisissez de nouveau le code de connexion de cet appareil dans la page web de la carte.")),
            new(T("Vérifiez que la carte peut se mettre à l'heure par Internet : la liaison chiffrée en a besoin.")),
            new(T("Si rien ne change, mettez à jour le programme de la carte.")),
        ],
        OfflineCause.ServerUnreachable =>
        [
            new(T("Vérifiez que la box est bien reliée à Internet.")),
            new(T("Un réseau d'invités, d'entreprise ou d'école bloque parfois la liaison : essayez un autre réseau Wi-Fi.")),
            new(T("Débranchez la carte quelques secondes, puis rebranchez-la.")),
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(cause)),
    };
}
