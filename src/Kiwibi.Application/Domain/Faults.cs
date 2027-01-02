using Kiwibi.Core.Faults;

namespace Kiwibi.Application.Domain;

/// <summary>Ce qu'une panne a de commun, qu'elle dure ou qu'elle soit finie.</summary>
public abstract class FaultBase : IAccountOwned
{
    public const string Percent = "percent", Metrics = "metrics", Command = "command", Error = "error";

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public FaultKind Kind { get; set; }
    /// <summary>L'objet derrière la carte ; null : l'appareil lui-même.</summary>
    public string? Element { get; set; }
    public DateTimeOffset Since { get; set; }
    public FaultCause Cause { get; set; }
    /// <summary>Le niveau de la batterie, les mesures qui manquent, la commande et son erreur.</summary>
    public Dictionary<string, string> Data { get; set; } = [];
    /// <summary>Partagé par les appareils d'un lieu tombés ensemble : une seule ligne.</summary>
    public Guid? GroupId { get; set; }
}

/// <summary>Une panne qui dure. À part du journal : celui-ci s'efface par mois, elle doit rester tant qu'elle dure.</summary>
public sealed class OpenFault : FaultBase
{
    public Fault End(DateTimeOffset at) => new()
    {
        Id = Id, AccountId = AccountId, DeviceId = DeviceId, Kind = Kind, Element = Element, Since = Since, Cause = Cause, Data = Data, GroupId = GroupId,
        EndedAt = at > Since ? at : Since,
    };
}

/// <summary>Une panne finie. Table découpée par mois, effacée par pg_partman après <c>Kiwibi:FaultRetentionMonths</c> (12).</summary>
public sealed class Fault : FaultBase
{
    /// <summary>Égal au début pour ce qui n'a pas de durée (un redémarrage, une commande).</summary>
    public DateTimeOffset EndedAt { get; set; }
}

/// <summary>Jusqu'où le journal des pannes d'un compte a été tenu.</summary>
public sealed class FaultCursor : IAccountOwned
{
    public Guid AccountId { get; set; }
    /// <summary>Le dernier événement lu.</summary>
    public Guid EventId { get; set; }
    /// <summary>La dernière recherche des mesures manquantes : elle lit une journée entière, une fois par heure.</summary>
    public DateTimeOffset SweptAt { get; set; }
}
