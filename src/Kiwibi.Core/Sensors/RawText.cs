using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kiwibi.Core.Sensors;

/// <summary>Sous quelle forme un capteur a écrit son message.</summary>
public enum RawForm { Json, Text, Binary }

/// <summary>Un message brut, prêt à être montré : JSON remis en lignes, texte tel quel, ou octets en hexadécimal.</summary>
public sealed record RawText(RawForm Form, string Text)
{
    private static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions Lines = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static RawText Of(byte[] payload)
    {
        string text;
        try { text = Strict.GetString(payload); }
        catch (DecoderFallbackException) { return Bytes(payload); }
        if (text.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n'))) return Bytes(payload);
        if (text.AsSpan().TrimStart() is not ['{' or '[', ..]) return new(RawForm.Text, text);
        try
        {
            using var json = JsonDocument.Parse(text);
            return new(RawForm.Json, JsonSerializer.Serialize(json, Lines));
        }
        catch (JsonException) { return new(RawForm.Text, text); }
    }

    private static RawText Bytes(byte[] payload) => new(RawForm.Binary, Convert.ToHexString(payload).Chunk(2).Aggregate(
        new StringBuilder(payload.Length * 3), (all, pair) => (all.Length > 0 ? all.Append(' ') : all).Append(pair), all => all.ToString()));
}
