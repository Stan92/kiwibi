namespace Kiwibi.Core.Cameras;

/// <summary>Ce qu'une caméra du commerce signale. Les codes sont ceux du vocabulaire commun de Kiwibi.</summary>
public enum Sighting { Motion, Person }

/// <summary>Ce que l'on fait d'un signalement de la caméra.</summary>
/// <param name="Report">L'annoncer à Kiwibi.</param>
/// <param name="WithPhoto">Avec l'image du moment.</param>
public readonly record struct SightingAnswer(bool Report, bool WithPhoto);

/// <summary>
/// Choisit ce qui part vers Kiwibi, et empêche les rafales. Une personne n'attend jamais à cause d'un simple mouvement :
/// la caméra signale parfois l'un avant l'autre.
/// </summary>
public sealed class SightingRule
{
    /// <summary>Les choix du réglage « photos envoyées », les mêmes que ceux de la caméra XIAO.</summary>
    public const string Person = "person", Motion = "motion", None = "off";

    private DateTimeOffset? _person, _any;

    /// <param name="sending">Le réglage « photos envoyées ». Sans photo, une personne reste signalée.</param>
    /// <param name="between">Le temps minimal entre deux envois.</param>
    public SightingAnswer Answer(Sighting seen, string sending, TimeSpan between, DateTimeOffset now)
    {
        if (seen == Sighting.Motion && sending != Motion) return default;
        if ((seen == Sighting.Person ? _person : _any) is { } last && now - last < between) return default;
        _any = now;
        if (seen == Sighting.Person) _person = now;
        return new(true, sending != None);
    }
}
