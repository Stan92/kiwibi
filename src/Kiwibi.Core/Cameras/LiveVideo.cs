namespace Kiwibi.Core.Cameras;

/// <summary>Ce que Kiwibi et la passerelle se disent pour le direct d'une caméra.</summary>
public static class LiveVideo
{
    /// <summary>Les deux ordres. Le premier est aussi ce qu'une carte annonce quand elle sait donner le direct.</summary>
    public const string Start = "live_start", Stop = "live_stop";
    /// <summary>Les données de l'ordre : le nom du flux, le code pour l'envoyer, le port du serveur vidéo et la qualité.</summary>
    public const string Path = "path", Key = "key", Port = "port", Quality = "quality";
    /// <summary>Le flux léger de la caméra, ou sa pleine définition.</summary>
    public const string Light = "light", Full = "full";
    /// <summary>Le nom sous lequel la passerelle se présente au serveur vidéo.</summary>
    public const string Sender = "gateway";

    /// <summary>Sans nouvel ordre pendant ce temps, la passerelle arrête d'elle-même : l'ordre d'arrêt a pu se perdre.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(30);
    /// <summary>Tant que quelqu'un regarde, l'ordre est redonné bien avant.</summary>
    public static readonly TimeSpan Renewal = TimeSpan.FromMinutes(10);
}
