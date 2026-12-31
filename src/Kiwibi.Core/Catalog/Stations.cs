using System.Text;
using System.Text.Json;

namespace Kiwibi.Core.Catalog;

/// <summary>
/// Des stations de radio : une par ligne, son nom et l'adresse de son flux séparés par une tabulation.
/// Les limites sont celles des cartes.
/// </summary>
public static class Stations
{
    public const int Max = 12;
    public const int MaxNameBytes = 40;
    public const int MaxUrlLength = 240;
    /// <summary>Une carte reçoit 4 Ko au plus par message, chiffrement compris.</summary>
    private const int MaxMessageBytes = 3500;

    public static bool IsValid(string value)
    {
        var lines = value.Split('\n');
        return lines.Length <= Max && lines.All(IsStation) && JsonEncodedText.Encode(value).EncodedUtf8Bytes.Length <= MaxMessageBytes;
    }

    private static bool IsStation(string line) =>
        line.Split('\t') is [var name, var url]
        && !string.IsNullOrWhiteSpace(name) && Encoding.UTF8.GetByteCount(name) <= MaxNameBytes && !name.Any(char.IsControl)
        && url.Length <= MaxUrlLength && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
        && Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme is "http" or "https";
}
