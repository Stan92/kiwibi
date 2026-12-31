namespace Kiwibi.Application.Domain;

/// <summary>
/// Les connexions d'une carte refusées par Mosquitto pendant une heure (mauvaise clé, carte déliée ou suspendue) :
/// un compteur, pas une ligne par essai, car une carte réessaie toutes les quelques secondes. Jamais d'adresse IP.
/// Table découpée par mois, effacée par pg_partman après <c>Kiwibi:ConnectionRefusalRetentionMonths</c> (1).
/// </summary>
public sealed class ConnectionRefusal
{
    public string DeviceId { get; set; } = "";
    /// <summary>Le début de l'heure.</summary>
    public DateTimeOffset At { get; set; }
    public int Count { get; set; }
    public DateTimeOffset FirstAt { get; set; }
    public DateTimeOffset LastAt { get; set; }
}
