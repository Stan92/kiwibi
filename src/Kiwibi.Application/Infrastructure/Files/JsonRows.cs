using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kiwibi.Application.Infrastructure.Files;

/// <param name="Name">Le nom de la liste dans le fichier, en anglais : il ne change pas avec la langue.</param>
public sealed record JsonList(string Name, IAsyncEnumerable<object> Rows);

/// <summary>Des lignes écrites l'une après l'autre en JSON, sans jamais tenir en mémoire.</summary>
public static class JsonRows
{
    public const string ContentType = "application/zip";
    private const int Batch = 32 * 1024;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        // « Température », et non « Temp\u00E9rature » : ce texte n'est jamais placé dans une page.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Une archive ZIP d'un seul fichier : ce qui le décrit, puis ses listes.</summary>
    public static async Task ZipAsync(Stream output, string name, object head, IReadOnlyList<JsonList> lists, CancellationToken stop)
    {
        var patient = new Deferred(output);
        await using (var zip = await ZipArchive.CreateAsync(patient, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, stop))
        await using (var entry = await zip.CreateEntry($"{name}.json", CompressionLevel.Optimal).OpenAsync(stop))
        await using (var json = new Utf8JsonWriter(entry, new JsonWriterOptions { Encoder = Options.Encoder }))
        {
            json.WriteStartObject();
            foreach (var fact in JsonSerializer.SerializeToElement(head, Options).EnumerateObject()) fact.WriteTo(json);
            foreach (var list in lists)
            {
                json.WritePropertyName(list.Name);
                await WriteAsync(json, list.Rows, stop);
            }
            json.WriteEndObject();
        }
        await patient.FlushAsync(stop);
    }

    private static async Task WriteAsync(Utf8JsonWriter json, IAsyncEnumerable<object> rows, CancellationToken stop)
    {
        json.WriteStartArray();
        await foreach (var row in rows.WithCancellation(stop))
        {
            JsonSerializer.Serialize(json, row, row.GetType(), Options);
            if (json.BytesPending > Batch) await json.FlushAsync(stop);
        }
        json.WriteEndArray();
    }
}
