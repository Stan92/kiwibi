namespace Kiwibi.Intake;

/// <summary>
/// Ce que l'on garde de Zigbee2MQTT : sa liste d'appareils, sa présence, et ce que disent ses appareils. Il envoie aussi, d'office,
/// les réglages de l'installation, son journal (un message pour chaque message) et 245 Ko de définitions.
/// </summary>
public static class HomeTopics
{
    private const string Bridge = "/bridge/";

    public static bool IsKept(string topic, long length, int maxLength)
    {
        if (topic.StartsWith('$')) return false;
        var at = topic.IndexOf(Bridge, StringComparison.Ordinal);
        if (at > 0 && topic[(at + Bridge.Length)..] is "devices") return true;
        if (length > maxLength) return false;
        if (at > 0) return topic[(at + Bridge.Length)..] is "state";
        // Une commande ne vient que de Kiwibi : celle qu'une liaison dépose n'est pas un état.
        return !topic.EndsWith("/set") && !topic.EndsWith("/get") && !topic.Contains("/set/") && !topic.Contains("/get/");
    }
}
