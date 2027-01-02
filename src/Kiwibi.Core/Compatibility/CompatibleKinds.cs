namespace Kiwibi.Core.Compatibility;

/// <summary>Les sortes d'appareils du catalogue.</summary>
public static class CompatibleKinds
{
    public static readonly CompatibleKind Lamp = new(T("Ampoule ou lampe"), "bi-lightbulb", "camera", T("lumière éclairage"));
    public static readonly CompatibleKind Plug = new(T("Prise"), "bi-plug", "display", T("prise connectée courant"));
    public static readonly CompatibleKind Module = new(T("Interrupteur ou module"), "bi-toggle-on", "switch", T("relais micromodule"));
    public static readonly CompatibleKind Opening = new(T("Détecteur d'ouverture"), "bi-door-open", "humidity", T("porte fenêtre contact"));
    public static readonly CompatibleKind Presence = new(T("Détecteur de présence"), "bi-person-walking", "humidity", T("mouvement"));
    public static readonly CompatibleKind Climate = new(T("Capteur de température ou d'humidité"), "bi-thermometer-half", "temperature", T("thermomètre sonde"));
    public static readonly CompatibleKind Leak = new(T("Détecteur de fuite d'eau"), "bi-droplet", "humidity", T("inondation"));
    public static readonly CompatibleKind Smoke = new(T("Détecteur de fumée ou de gaz"), "bi-fire", "heat", T("incendie"));
    public static readonly CompatibleKind Meter = new(T("Compteur d'énergie"), "bi-lightning-charge", "camera", T("électricité consommation"));
    public static readonly CompatibleKind Sensor = new(T("Capteur"), "bi-broadcast", "temperature");
    public static readonly CompatibleKind Camera = new(T("Caméra"), "bi-camera-video", "switch", T("surveillance vidéo"));
    public static readonly CompatibleKind Bell = new(T("Sonnette ou caméra"), "bi-bell", "switch", T("surveillance vidéo"));
    public static readonly CompatibleKind Card = new(T("Carte à programmer"), "bi-cpu", "other", T("électronique programme"));
    public static readonly CompatibleKind Machine = new(T("Machine Modbus"), "bi-gear-wide-connected", "heat", T("industrie automate compteur RS485"));
    public static readonly CompatibleKind Button = new(T("Bouton ou télécommande"), "bi-dpad", "other");
    public static readonly CompatibleKind Blind = new(T("Volet ou store"), "bi-layout-three-columns", "other", T("rideau moteur"));
    public static readonly CompatibleKind Heating = new(T("Thermostat ou vanne de radiateur"), "bi-thermometer-sun", "heat", T("chauffage"));
    public static readonly CompatibleKind Lock = new(T("Serrure ou alarme"), "bi-lock", "other", T("sécurité"));
    public static readonly CompatibleKind Appliance = new(T("Électroménager"), "bi-house-gear", "other", T("lave-linge lave-vaisselle sèche-linge four réfrigérateur machine à laver"));
    public static readonly CompatibleKind Robot = new(T("Aspirateur robot"), "bi-disc", "other");
    public static readonly CompatibleKind Coffee = new(T("Machine à café"), "bi-cup-hot", "other", T("électroménager"));
    public static readonly CompatibleKind Other = new(T("Autre appareil"), "bi-box", "other");
}
