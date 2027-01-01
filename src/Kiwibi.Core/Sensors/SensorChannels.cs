namespace Kiwibi.Core.Sensors;

/// <summary>
/// Les canaux de PostgreSQL entre Kiwibi et la porte des capteurs (Kiwibi.Intake). Ici et non avec les autres : la porte,
/// ouverte sur Internet, ne connaît que Kiwibi.Core.
/// </summary>
public static class SensorChannels
{
    /// <summary>Kiwibi prévient la porte qu'un accès a changé (son identifiant ; vide : tous sont à revérifier).</summary>
    public const string Access = "kiwibi_sensor_access";
    /// <summary>L'adresse du message que la porte range elle-même quand la liaison d'une maison est tombée. Une liaison ne peut pas l'écrire.</summary>
    public const string Gone = "$gone";
    /// <summary>Kiwibi prévient la porte que des commandes attendent pour cette maison (l'identifiant de son accès).</summary>
    public const string Orders = "kiwibi_home_orders";
    /// <summary>La base prévient Kiwibi qu'un message est arrivé : « compte/lieu/capteur ».</summary>
    public const string Messages = "kiwibi_sensor_messages";
}
