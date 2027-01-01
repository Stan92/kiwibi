using Kiwibi.Core.Service;

namespace Kiwibi.Admin.Domain;

/// <summary>Un point qui a demandé une action, de son début à sa fin. Au plus un ouvert par sujet.</summary>
public sealed class ServiceIncident
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public HealthSubject Subject { get; set; }
    public DateTimeOffset Since { get; set; }
    /// <summary>Le dernier e-mail parti ; null si personne n'a encore été prévenu.</summary>
    public DateTimeOffset? ToldAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

/// <summary>
/// La dernière fois qu'un service (« redis ») ou un certificat (« tls:app.example.com ») a répondu : ce qui n'a jamais
/// répondu n'est pas installé ici, et ne manque à personne.
/// </summary>
public sealed class ServiceSeen
{
    public required string Name { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>La place libre un jour donné, pour savoir à quel rythme le disque se remplit.</summary>
public sealed class DiskDay
{
    public DateOnly Day { get; set; }
    public long Free { get; set; }
}

/// <summary>Un jour d'un service de la page d'état publique : ses vérifications, celles sans réponse, et son pire état.</summary>
public sealed class StatusDay
{
    public PublicService Service { get; set; }
    public DateOnly Day { get; set; }
    public int Checks { get; set; }
    public int Failed { get; set; }
    public StatusLevel Worst { get; set; }
}

/// <summary>Les seuils de la page d'état publique : une seule ligne, absente tant que personne ne les a changés.</summary>
public sealed class StatusSettings
{
    public int Id { get; set; } = 1;
    public int SlowSeconds { get; set; }
    public int Failures { get; set; }
    public StatusRules Rules => new(SlowSeconds, Failures);
}
