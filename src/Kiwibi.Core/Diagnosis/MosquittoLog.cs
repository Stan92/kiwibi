using System.Text.RegularExpressions;

namespace Kiwibi.Core.Diagnosis;

/// <summary>
/// Le journal de Mosquitto, publié sur <c>$SYS/broker/log/…</c> (<c>log_dest topic</c>). Kiwibi n'y lit qu'une chose :
/// les connexions refusées, pour dire au client qu'une carte essaie avec une mauvaise clé.
/// </summary>
public static partial class MosquittoLog
{
    /// <summary>Les lignes de niveau « notice » : celles des connexions.</summary>
    public const string Topic = "$SYS/broker/log/N";

    /// <summary>
    /// L'identifiant du client refusé, ou null si la ligne dit autre chose. L'adresse IP qui l'accompagne n'est jamais
    /// rendue. Mosquitto 2.1 : « 1798224291: Client abc [127.0.0.1:41116] disconnected: not authorised. » ; 2.0 :
    /// « Client abc disconnected, not authorised. ».
    /// </summary>
    public static string? RefusedClient(string line) =>
        Refused().Match(line) is { Success: true } found ? found.Groups["client"].Value : null;

    [GeneratedRegex(@"^(?:\d+: )?Client (?<client>\S+)(?: \[[^\]]*\])? disconnected[,:] not authorised\.\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Refused();
}
