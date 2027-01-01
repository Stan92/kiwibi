namespace Kiwibi.Core.Service;

/// <summary>Ce que la page d'état publique dit d'un service, du meilleur au pire. Gardé en base par son nom.</summary>
public enum StatusLevel { Good, Maintenance, Disturbed, Down }

/// <summary>Les services montrés aux clients, dans l'ordre de la page.</summary>
public enum PublicService { Site, Cards, Mails }

/// <summary>Une vérification : a-t-il répondu, et en combien de temps ?</summary>
public readonly record struct StatusCheck(bool Answers, TimeSpan Took);

/// <summary>Quand un service est dit lent, ou en panne. Réglable par les super administrateurs.</summary>
/// <param name="SlowSeconds">Au-delà, une réponse est lente.</param>
/// <param name="Failures">Autant de vérifications de suite sans réponse : il est en panne.</param>
public sealed record StatusRules(int SlowSeconds, int Failures)
{
    public static readonly StatusRules Default = new(5, 3);
    public const int MaxSlowSeconds = 9, MinFailures = 2, MaxFailures = 10;
    /// <summary>Sur combien des dernières vérifications se juge « perturbé ».</summary>
    private const int Looked = 3;

    public bool IsValid => SlowSeconds is >= 1 and <= MaxSlowSeconds && Failures is >= MinFailures and <= MaxFailures;

    /// <summary>
    /// Une seule mauvaise vérification ne dit rien : une mise à jour coupe un service quelques secondes. Deux sur les trois
    /// dernières, il est perturbé. Pendant une maintenance annoncée, c'est la maintenance.
    /// </summary>
    /// <param name="checks">Les dernières vérifications, la plus récente à la fin.</param>
    public StatusLevel Judge(IReadOnlyList<StatusCheck> checks, bool maintenance)
    {
        var down = checks.Count >= Failures && checks.TakeLast(Failures).All(c => !c.Answers);
        var disturbed = checks.TakeLast(Looked).Count(c => !c.Answers || c.Took > TimeSpan.FromSeconds(SlowSeconds)) > 1;
        return !down && !disturbed ? StatusLevel.Good : maintenance ? StatusLevel.Maintenance : down ? StatusLevel.Down : StatusLevel.Disturbed;
    }

    /// <summary>La part des vérifications réussies, en pourcentage. Jamais 100 s'il en a manqué une.</summary>
    public static double? Uptime(int checks, int failed) =>
        checks <= 0 ? null : failed <= 0 ? 100 : Math.Min(99.99, Math.Round(100.0 * (checks - failed) / checks, 2));
}
