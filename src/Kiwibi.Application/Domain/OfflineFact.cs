using Kiwibi.Core.Diagnosis;

namespace Kiwibi.Application.Domain;

/// <summary>
/// Ce que Kiwibi sait d'une carte qui n'est pas en ligne : la vue <c>support."OfflineFacts"</c>, lue par Kiwibi (pour les
/// appareils du compte courant) et par l'administration. Une seule écriture de ces faits, en SQL, pour les deux.
/// </summary>
public sealed class OfflineFact
{
    public required string Id { get; set; }
    public Guid AccountId { get; set; }
    public bool Linked { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    /// <summary>Connexions refusées depuis la dernière apparition (ou depuis la création).</summary>
    public int Refused { get; set; }
    public DateTimeOffset? LastRefusedAt { get; set; }
    /// <summary>Un ordre « Éteindre » dans les 10 minutes qui précèdent la dernière apparition.</summary>
    public DateTimeOffset? TurnedOffAt { get; set; }
    /// <summary>Un ordre « Redémarrer », de même.</summary>
    public DateTimeOffset? RestartAskedAt { get; set; }
    public double? Battery { get; set; }
    /// <summary>La raison du dernier démarrage annoncé dans les 24 heures qui précèdent la dernière apparition.</summary>
    public string? LastRestartReason { get; set; }
    public int? Wifi { get; set; }
    /// <summary>La dernière erreur de connexion annoncée par la carte, à sa dernière connexion.</summary>
    public string? LastErrorCode { get; set; }
    public int? LastErrorCount { get; set; }
    public DateTimeOffset? LastErrorAt { get; set; }

    public OfflineFacts ToFacts() =>
        new(Linked, LastSeenAt, Refused, LastRefusedAt, TurnedOffAt, RestartAskedAt, Battery, LastRestartReason, Wifi, LastErrorCode);
}
