using System.Text.Json;
using Kiwibi.Core.Cameras;

namespace Kiwibi.Gateway.Cameras;

/// <summary>Les réglages reçus de Kiwibi pour une caméra, gardés dans un petit fichier : un redémarrage ne les perd pas.</summary>
public sealed class KeptSettings
{
    public const string Sending = "photo_sending", Interval = "photo_interval";
    public const int MinInterval = 5, MaxInterval = 600;

    private readonly string _file;
    private readonly Dictionary<string, string> _values = new() { [Sending] = SightingRule.Person, [Interval] = "10" };
    private readonly Lock _lock = new();

    public KeptSettings(string file)
    {
        _file = file;
        if (!File.Exists(file)) return;
        try
        {
            foreach (var (code, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [])
                if (IsGood(code, value)) _values[code] = value;
        }
        catch (JsonException) { /* fichier abîmé : les réglages de départ */ }
    }

    public string PhotoSending { get { lock (_lock) return _values[Sending]; } }
    public TimeSpan Between { get { lock (_lock) return TimeSpan.FromSeconds(int.Parse(_values[Interval])); } }
    public IReadOnlyDictionary<string, string> All { get { lock (_lock) return new Dictionary<string, string>(_values); } }

    /// <summary>Faux si ce réglage n'existe pas ou si sa valeur ne convient pas.</summary>
    public bool Change(string code, string? value)
    {
        if (value is null || !IsGood(code, value)) return false;
        lock (_lock)
        {
            _values[code] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
            // Écrit à côté, puis remplacé d'un coup : une coupure de courant ne laisse pas un fichier à moitié écrit.
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_values));
            File.Move(_file + ".new", _file, overwrite: true);
        }
        return true;
    }

    private static bool IsGood(string code, string value) => code switch
    {
        Sending => value is SightingRule.Person or SightingRule.Motion or SightingRule.None,
        Interval => int.TryParse(value, out var seconds) && seconds is >= MinInterval and <= MaxInterval,
        _ => false,
    };
}
