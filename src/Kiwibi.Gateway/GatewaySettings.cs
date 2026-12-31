using Kiwibi.Core.Messages;

namespace Kiwibi.Gateway;

/// <summary>Les réglages « Kiwibi ».</summary>
public sealed class GatewaySettings
{
    /// <summary>Où garder les réglages reçus de Kiwibi, d'un démarrage à l'autre.</summary>
    public string DataDirectory { get; set; } = "data";
    /// <summary>Le programme qui lit la vidéo.</summary>
    public string Ffmpeg { get; set; } = "ffmpeg";
    public CameraSettings[] Cameras { get; set; } = [];
}

/// <summary>Une caméra, et l'appareil Kiwibi qu'elle devient.</summary>
public sealed class CameraSettings
{
    public string Address { get; set; } = "";
    public int OnvifPort { get; set; } = 8000;
    public int RtspPort { get; set; } = 554;
    /// <summary>Le flux léger : celui de Reolink par défaut.</summary>
    public string VideoPath { get; set; } = "h264Preview_01_sub";
    /// <summary>Le flux en pleine définition, pour le direct en haute définition.</summary>
    public string FullVideoPath { get; set; } = "h264Preview_01_main";
    public string User { get; set; } = "admin";
    public string Password { get; set; } = "";
    /// <summary>Le code de connexion donné par Kiwibi. Il contient une clé.</summary>
    public string Code { get; set; } = "";

    /// <summary>L'adresse d'un de ses flux. Elle contient le mot de passe : jamais dans un journal, voir <see cref="Hide"/>.</summary>
    public string Rtsp(string path) => $"rtsp://{Uri.EscapeDataString(User)}:{Uri.EscapeDataString(Password)}@{Address}:{RtspPort}/{path}";

    /// <summary>Retire le mot de passe d'un texte de ffmpeg, qui cite l'adresse entière.</summary>
    public string Hide(string text) => text.Replace(Uri.EscapeDataString(Password), "***").Replace(Password, "***");

    /// <summary>Ce qui manque pour s'en servir, ou null. Ne cite jamais une valeur secrète.</summary>
    public string? Problem() =>
        Address.Length == 0 ? "l'adresse manque (Address)"
        : Password.Length == 0 ? "le mot de passe manque (Password)"
        : ConnectionCode.Parse(Code) is null ? "le code de connexion est absent ou incomplet (Code)"
        : null;
}
