namespace Kiwibi.Application.Domain;

public enum ReleaseState
{
    /// <summary>Trouvée par l'administration, pas encore relue : elle ne sert pas.</summary>
    Ready,
    Current,
    /// <summary>A servi : on peut y revenir.</summary>
    Former,
}

/// <summary>
/// Une liste d'appareils Zigbee compatibles, trouvée par l'administration. Kiwibi lit celle en service ; sans aucune, il
/// prend celle livrée avec lui.
/// </summary>
public sealed class CompatibleRelease
{
    public Guid Id { get; init; }
    /// <summary>La version de la bibliothèque d'où elle vient : « 26.149.0 ».</summary>
    public required string Version { get; init; }
    /// <summary>Ses lignes, compressées (<see cref="Compatibility.CompatibleFile"/>).</summary>
    public required byte[] Content { get; set; }
    public int Count { get; set; }
    public ReleaseState State { get; set; }
    public DateTimeOffset FoundAt { get; init; }
    public DateTimeOffset? ServedAt { get; set; }
    /// <summary>Le collaborateur qui l'a mise en service.</summary>
    public string? ServedBy { get; set; }
    /// <summary>Choisie par un retour en arrière : même plus ancienne que celle livrée avec Kiwibi, elle sert.</summary>
    public bool Pinned { get; set; }
}
