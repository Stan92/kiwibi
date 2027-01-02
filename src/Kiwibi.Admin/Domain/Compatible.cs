namespace Kiwibi.Admin.Domain;

/// <summary>Comment s'est finie la dernière recherche d'une liste d'appareils compatibles.</summary>
public enum CheckOutcome
{
    Fine,
    /// <summary>La source ne répond pas, ou pas comme prévu.</summary>
    Unreachable,
    /// <summary>La bibliothèque ne se lit pas, ou dit des choses que Kiwibi ne connaît pas.</summary>
    Unreadable,
    /// <summary>Trop d'appareils y manquent.</summary>
    Shrunk,
}

/// <summary>La dernière recherche : une seule ligne.</summary>
public sealed class CompatibleCheck
{
    public int Id { get; set; } = 1;
    public DateTimeOffset At { get; set; }
    public CheckOutcome Outcome { get; set; }
    /// <summary>La version vue, même refusée.</summary>
    public string? Version { get; set; }
    /// <summary>Celle qu'un collaborateur a écartée : elle n'est plus proposée.</summary>
    public string? IgnoredVersion { get; set; }
    public int Gone { get; set; }
    public int Known { get; set; }
    /// <summary>Technique, pour le journal et l'écran.</summary>
    public string? Detail { get; set; }
}
