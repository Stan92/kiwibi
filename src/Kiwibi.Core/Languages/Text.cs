using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kiwibi.Core.Languages;

/// <summary>
/// Un texte montré à une personne, écrit en français dans le code et traduit au moment de l'afficher. Toujours créé par
/// <see cref="T(string)"/> : c'est la marque que relit l'essai des traductions (tout texte marqué a sa traduction).
/// Les valeurs d'un texte écrit avec <c>$"…"</c> sont gardées à part, puis mises en forme dans la langue voulue.
/// </summary>
[JsonConverter(typeof(TextJsonConverter))]
public sealed class Text
{
    private Text(string format, object?[] values)
    {
        Format = format;
        Values = values;
    }

    /// <summary>Le texte français : la clé du dictionnaire. Avec des valeurs, « {0} » marque leur place.</summary>
    public string Format { get; }
    public IReadOnlyList<object?> Values { get; }

    public static Text T(string text) => new(text, []);

    /// <summary>Un texte déjà écrit dans la bonne langue (venu d'une bibliothèque, par exemple) : rendu tel quel.</summary>
    public static Text Ready(string text) => new(text.Replace("{", "{{").Replace("}", "}}"), [""]);

    /// <summary>Une valeur seule (un nombre, une date), écrite à la façon de chaque langue.</summary>
    public static Text Of(object? value) => new("{0}", [value]);

    /// <summary>Des textes mis bout à bout, chacun traduit à part.</summary>
    public static Text Join(string separator, params Text[] parts) =>
        new(string.Join(separator.Replace("{", "{{").Replace("}", "}}"), parts.Select((_, i) => $"{{{i}}}")), parts);

    public static Text T([InterpolatedStringHandlerArgument] ref TextHandler text) => new(text.Format, text.Values);

    /// <summary>Dans cette langue ; le français si elle est inconnue, ou si le texte n'a pas encore de traduction.</summary>
    public string In(string? language)
    {
        var known = Language.Known(language) ?? Language.French;
        var format = Translations.Find(known, Format) ?? Format;
        if (Values.Count == 0) return format;
        var culture = Language.Culture(known);
        return string.Format(culture, format, Values.Select(v => v is Text text ? text.In(known) : v).ToArray());
    }

    /// <summary>Dans la langue de la demande en cours.</summary>
    public override string ToString() => In(Language.Current);
}

/// <summary>Garde à part les valeurs d'un <c>$"…"</c> passé à <see cref="Text.T(ref TextHandler)"/>.</summary>
[InterpolatedStringHandler]
public ref struct TextHandler
{
    private readonly StringBuilder format;
    private readonly List<object?> values;

    public TextHandler(int literalLength, int formattedCount)
    {
        format = new StringBuilder(literalLength + formattedCount * 4);
        values = new List<object?>(formattedCount);
    }

    internal readonly string Format => format.ToString();
    internal readonly object?[] Values => [.. values];

    public readonly void AppendLiteral(string text) => format.Append(text.Replace("{", "{{").Replace("}", "}}"));

    public readonly void AppendFormatted<TValue>(TValue value)
    {
        format.Append('{').Append(values.Count).Append('}');
        values.Add(value);
    }

    public readonly void AppendFormatted<TValue>(TValue value, string? format)
    {
        this.format.Append('{').Append(values.Count);
        if (!string.IsNullOrEmpty(format)) this.format.Append(':').Append(format);
        this.format.Append('}');
        values.Add(value);
    }
}

/// <summary>Dans une réponse JSON, un texte est écrit dans la langue de la demande.</summary>
public sealed class TextJsonConverter : JsonConverter<Text>
{
    public override Text Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Text.T(reader.GetString() ?? "");

    public override void Write(Utf8JsonWriter writer, Text value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
